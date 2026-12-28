//! The assistant workspace: drafts, tasks, limits, permissions and a content-free history.
//!
//! One SQLite file, separate from the audit store. Every assistant call is one transaction: check
//! the switch, the permission and the limit, do the work, write the history row. The name and the
//! profile of an assistant come from its registration, never from a tool argument.
mod live;
mod turn;
use crate::store::{connect, connect_with, definitions, reserve};
use rusqlite::{params, Connection, Transaction, TransactionBehavior};
use sha2::{Digest, Sha256};
use std::cell::Cell;
use std::path::{Path, PathBuf};
use std::time::{Duration, Instant};

pub use live::{CATALOGUE, PROGRAMS};

const APP_ID: i64 = 0x52494441; // RIDA
const SCHEMA: i64 = 3;
const SQL_V2: &str = include_str!("sql/assistant.sql");
const SQL_V3: &str = include_str!("sql/assistant_3.sql");
const SQL: &str = concat!(
    include_str!("sql/assistant.sql"),
    include_str!("sql/assistant_3.sql")
);
const SQL_V1: &str = include_str!("sql/assistant_v1.sql");
const FILE: &str = "assistant.db";
const DAY: i64 = 86_400;
const KEEP_DAYS: i64 = 90;
const KEEP_ROWS: i64 = 10_000;
pub const MAX_TEXT: usize = 16_384;
pub const MAX_TITLE: usize = 200;
const MAX_DRAFTS: i64 = 200;
const MAX_TASKS: i64 = 100;
const MAX_WAITING: i64 = 20;
/// How long a request waits for the owner, how long an approval lasts, and how long a connector has
/// to report. In seconds.
const WAITING: i64 = 7 * DAY;
const APPROVED: i64 = 600;
const SENDING: i64 = 300;
/// Where an approved text can go. `practice` writes nowhere. The others are refused while
/// `REAL_ACCOUNTS` is false.
pub const DESTINATIONS: [&str; 4] = ["practice", "linkedin", "instagram", "calendar"];
/// The most characters a destination takes.
fn longest(destination: &str) -> usize {
    match destination {
        "linkedin" => 3000,
        "instagram" => 2200,
        "calendar" => 8000,
        _ => MAX_TEXT,
    }
}
/// The owner's later decision. No option, variable or file changes it.
pub const REAL_ACCOUNTS: bool = false;
/// What is counted each day, with the first limit.
pub const LIMITS: [(&str, i64); 8] = [
    ("calls", 1000),
    ("drafts", 100),
    ("pages", 100),
    ("requests", 20),
    ("research", 100),
    ("mail", 100),
    ("calendar", 100),
    ("files", 100),
];
/// What the owner can pick for a profile, and how many.
/// `tree` is a folder with everything below it, `folder` only what lies directly in it.
const CHOICES: [&str; 3] = ["site", "folder", "tree"];
const MAX_CHOICES: i64 = 100;
type Tool = (&'static str, &'static str, Group, Option<&'static str>);
/// The tools of the separate programs: the word they ask with, the word in the history, the
/// permission, and what a call uses up.
const TOOLS: [Tool; 11] = [
    (
        "calendar.list",
        "calendar.list",
        Group::Calendar,
        Some("calendar"),
    ),
    ("files.search", "files.search", Group::Files, Some("files")),
    ("files.read", "files.read", Group::Files, Some("files")),
    ("mail.search", "mail.search", Group::Mail, Some("mail")),
    ("mail.read", "mail.read", Group::Mail, Some("mail")),
    ("mail.draft", "mail.draft", Group::Mail, Some("mail")),
    ("list", "page.list", Group::Pages, None),
    ("check", "page.check", Group::Pages, Some("pages")),
    ("screenshot", "page.screenshot", Group::Pages, Some("pages")),
    ("research.sites", "research.sites", Group::Research, None),
    (
        "research.read",
        "research.read",
        Group::Research,
        Some("research"),
    ),
];
/// Every way in which such a call can end.
const RESULTS: [&str; 25] = [
    "ok",
    "failed",
    "bad_request",
    "unsupported",
    "timeout",
    "cancelled",
    "memory",
    "busy",
    "browser_failed",
    "no_browser",
    "too_large",
    "not_found",
    "left_page",
    "real_off",
    "address",
    "not_listed",
    "private_address",
    "redirects",
    "not_text",
    "http_error",
    "network",
    "bad_answer",
    "signed_out",
    "doubtful",
    "invalid",
];
pub const PROFILES: [&str; 4] = ["personal", "development", "research", "company"];
pub const KINDS: [&str; 4] = ["note", "email", "post", "document"];
pub const REPEATS: [&str; 4] = ["once", "daily", "weekdays", "weekly"];

/// Why something was refused. Only the fixed word leaves this module.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Refusal {
    Off,
    NotAllowed,
    Limit,
    Invalid,
    NotFound,
    Changed,
    Full,
    Already,
    RealOff,
    ReadOnly,
    Ended,
    Busy,
    Older,
    Unavailable,
}
impl Refusal {
    pub fn code(self) -> &'static str {
        match self {
            Self::Off => "switched_off",
            Self::NotAllowed => "not_allowed",
            Self::Limit => "daily_limit",
            Self::Invalid => "invalid",
            Self::NotFound => "not_found",
            Self::Changed => "changed",
            Self::Full => "full",
            Self::Already => "already_requested",
            Self::RealOff => "real_off",
            Self::ReadOnly => "read_only",
            Self::Ended => "disconnected",
            Self::Busy => "connected",
            Self::Older => "older",
            Self::Unavailable => "unavailable",
        }
    }
    pub fn message(self) -> &'static str {
        match self {
            Self::Off => "The owner has switched this assistant off.",
            Self::NotAllowed => "The owner has not allowed this tool here.",
            Self::Limit => "The daily limit set by the owner is reached.",
            Self::Invalid => "The value is not accepted.",
            Self::NotFound => "There is nothing with that ID here.",
            Self::Changed => "It has changed since it was read. Read it again first.",
            Self::Full => "No more can be held. Something must be deleted first.",
            Self::Already => "This revision has an open request for that destination.",
            Self::RealOff => "Real accounts are off in this version of Ridge.",
            Self::ReadOnly => "The owner lets this assistant read only.",
            Self::Ended => "The owner has ended this session.",
            Self::Busy => "An assistant is still connected. Disconnect it first.",
            Self::Older => "An earlier Ridge set this up. Upgrade it first.",
            Self::Unavailable => "The workspace cannot be used.",
        }
    }
}
impl std::fmt::Display for Refusal {
    fn fmt(&self, f: &mut std::fmt::Formatter) -> std::fmt::Result {
        f.write_str(self.message())
    }
}
impl std::error::Error for Refusal {}
/// Details of a database error can hold paths or values, so they are dropped.
impl From<rusqlite::Error> for Refusal {
    fn from(error: rusqlite::Error) -> Self {
        // In test builds the bare number is shown, so that a rare failure can be explained.
        #[cfg(debug_assertions)]
        if let Some(e) = error.sqlite_error() {
            eprintln!("storage error {}", e.extended_code);
        }
        let _ = error;
        Self::Unavailable
    }
}
pub type Outcome<T> = Result<T, Refusal>;

/// What the owner allows as one unit.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Group {
    Drafts,
    Tasks,
    Pages,
    Requests,
    Research,
    Mail,
    Calendar,
    Files,
}
impl Group {
    pub const ALL: [Self; 8] = [
        Self::Drafts,
        Self::Tasks,
        Self::Pages,
        Self::Requests,
        Self::Research,
        Self::Mail,
        Self::Calendar,
        Self::Files,
    ];
    pub fn parse(word: &str) -> Outcome<Self> {
        Self::ALL
            .into_iter()
            .find(|g| g.word() == word)
            .ok_or(Refusal::Invalid)
    }
    pub fn word(self) -> &'static str {
        match self {
            Self::Drafts => "drafts",
            Self::Tasks => "tasks",
            Self::Pages => "pages",
            Self::Requests => "requests",
            Self::Research => "research",
            Self::Mail => "mail",
            Self::Calendar => "calendar",
            Self::Files => "files",
        }
    }
    /// A title and a sentence for the owner.
    pub fn about(self) -> (&'static str, &'static str) {
        match self {
            Self::Drafts => ("Drafts", "Keep, read, change and delete its own drafts"),
            Self::Tasks => ("Tasks", "See the tasks you set, and mark them done"),
            Self::Pages => (
                "Local pages",
                "Open pages from one folder you chose, without internet",
            ),
            Self::Requests => (
                "Requests",
                "Ask you to approve one exact text. It approves nothing itself",
            ),
            Self::Research => (
                "Websites",
                "Read websites you listed. Real websites are off",
            ),
            Self::Mail => (
                "Mail",
                "Search and read mail and prepare drafts. Real accounts are off",
            ),
            Self::Calendar => ("Calendar", "See events. Real accounts are off"),
            Self::Files => (
                "Files",
                "Read text files in folders you picked. Real accounts are off",
            ),
        }
    }
    /// Before the owner has decided anything.
    fn at_first(self) -> bool {
        matches!(self, Self::Drafts | Self::Tasks)
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Draft {
    pub id: i64,
    pub name: String,
    pub profile: String,
    pub kind: String,
    pub title: String,
    pub text: String,
    pub revision: i64,
    /// Seconds since 1970.
    pub updated: i64,
}
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Task {
    pub id: i64,
    pub name: String,
    pub profile: String,
    pub title: String,
    pub instruction: String,
    pub repeats: String,
    /// Local time, `YYYY-MM-DD HH:MM`. None once a single task is finished.
    pub due: Option<String>,
}
/// One draft revision that the owner is asked to let out, to one destination.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Request {
    pub id: i64,
    pub name: String,
    pub profile: String,
    pub draft: i64,
    pub revision: i64,
    pub destination: String,
    /// What else the destination needs, as JSON. Emptied with the text.
    pub details: String,
    pub kind: String,
    /// Empty once the request has ended, like `text`.
    pub title: String,
    pub text: String,
    nonce: Vec<u8>,
    pub digest: Vec<u8>,
    pub state: String,
    pub since: i64,
}
impl Request {
    /// What the sending program gets, in one line.
    pub fn for_sender(&self) -> Outcome<serde_json::Value> {
        let details: serde_json::Value =
            serde_json::from_str(&self.details).map_err(|_| Refusal::Unavailable)?;
        Ok(
            serde_json::json!({"id":self.id,"destination":self.destination,"title":self.title,
            "text":self.text,"details":details,"digest":hex(&self.digest)}),
        )
    }
    /// A domain word, then each field with its length before it, in a fixed order.
    fn sum(&self) -> Vec<u8> {
        let mut h = Sha256::new();
        h.update(b"ridge.request.v1\0");
        let (draft, revision) = (self.draft.to_be_bytes(), self.revision.to_be_bytes());
        for part in [
            &self.nonce[..],
            self.name.as_bytes(),
            self.profile.as_bytes(),
            &draft,
            &revision,
            self.destination.as_bytes(),
            self.details.as_bytes(),
            self.kind.as_bytes(),
            self.title.as_bytes(),
            self.text.as_bytes(),
        ] {
            h.update((part.len() as u64).to_be_bytes());
            h.update(part);
        }
        h.finalize().to_vec()
    }
}
#[derive(Clone, Debug)]
pub struct Client {
    pub name: String,
    pub profile: String,
    pub off: bool,
    pub allowed: Vec<Group>,
    /// For each of `LIMITS`, in that order: the word, used today, and the limit.
    pub today: Vec<(&'static str, i64, i64)>,
}
impl Client {
    /// Used today, and the limit.
    pub fn count(&self, what: &str) -> Outcome<(i64, i64)> {
        let found = self.today.iter().find(|t| t.0 == what);
        found.map(|t| (t.1, t.2)).ok_or(Refusal::Invalid)
    }
}
#[derive(Clone, Debug)]
pub struct Row {
    /// Local time.
    pub time: String,
    /// The same moment in seconds since 1970.
    pub unix: i64,
    pub who: String,
    pub name: String,
    pub profile: String,
    pub action: String,
    pub outcome: String,
    pub item: Option<i64>,
}
#[derive(Default)]
pub struct Edit<'a> {
    pub kind: Option<&'a str>,
    pub title: Option<&'a str>,
    pub text: Option<&'a str>,
}

/// Seconds since 1970. Given by the caller so that tests need no switch in the program.
pub type Clock = fn() -> i64;
pub fn now() -> i64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map_or(0, |d| d.as_secs() as i64)
}

/// Characters that let text show as something else: embeddings, overrides and isolates.
fn turns(c: char) -> bool {
    matches!(c, '\u{202a}'..='\u{202e}' | '\u{2066}'..='\u{2069}')
}
fn body(text: &str) -> Outcome<String> {
    let text = text.replace("\r\n", "\n");
    let bad = |c: char| turns(c) || c.is_control() && c != '\n' && c != '\t';
    if text.len() > MAX_TEXT || text.trim().is_empty() || text.chars().any(bad) {
        return Err(Refusal::Invalid);
    }
    Ok(text)
}
fn title(text: &str) -> Outcome<&str> {
    if text.len() > MAX_TITLE || text.chars().any(|c| c.is_control() || turns(c)) {
        return Err(Refusal::Invalid);
    }
    Ok(text.trim())
}
fn one_of(word: &str, words: &[&str]) -> Outcome<()> {
    if words.contains(&word) {
        Ok(())
    } else {
        Err(Refusal::Invalid)
    }
}
pub fn check_client(name: &str, profile: &str) -> Outcome<()> {
    let plain = |c: char| c.is_ascii_lowercase() || c.is_ascii_digit() || c == '-';
    if name.is_empty() || name.len() > 40 || !name.chars().all(plain) || name == "all" {
        return Err(Refusal::Invalid);
    }
    one_of(profile, &PROFILES)
}
/// Characters that show as nothing, or that move or join what is around them.
fn hidden(c: char) -> bool {
    c.is_control()
        || turns(c)
        || matches!(c, '\u{a0}' | '\u{ad}' | '\u{34f}' | '\u{61c}' | '\u{115f}' | '\u{1160}'
            | '\u{17b4}' | '\u{17b5}' | '\u{180b}'..='\u{180f}' | '\u{2000}'..='\u{200f}'
            | '\u{2028}'..='\u{202f}' | '\u{205f}'..='\u{206f}' | '\u{2800}' | '\u{3000}'
            | '\u{3164}' | '\u{fe00}'..='\u{fe0f}' | '\u{feff}' | '\u{ffa0}'
            | '\u{fff0}'..='\u{fffb}' | '\u{1d173}'..='\u{1d17a}' | '\u{e0000}'..='\u{e0fff}')
}
/// For a decision: every line is marked as the assistant's, and hidden characters show as codes.
pub fn for_review(text: &str) -> String {
    let mut out = String::new();
    for line in text.split('\n') {
        out.push_str("| ");
        for c in line.chars() {
            if c == '\t' {
                out.push_str("    ");
            } else if hidden(c) {
                out.push_str(&format!("<U+{:04X}>", c as u32));
            } else {
                out.push(c);
            }
        }
        out.push('\n');
    }
    out
}
/// The ID of a folder in Google Drive, as its web address shows it.
fn folder_id(text: &str) -> bool {
    let sign = |b: u8| b.is_ascii_alphanumeric() || b == b'_' || b == b'-';
    (5..=128).contains(&text.len()) && text.bytes().all(sign)
}
/// A full host name in small letters: no address, no port, no single word.
fn host(text: &str) -> bool {
    let part = |p: &str| {
        let sign = |c: char| c.is_ascii_lowercase() || c.is_ascii_digit() || c == '-';
        !p.is_empty()
            && p.len() <= 63
            && p.chars().all(sign)
            && !p.starts_with('-')
            && !p.ends_with('-')
    };
    let last = text.rsplit('.').next().unwrap_or("");
    let named = last.len() >= 2 && last.chars().all(|c| c.is_ascii_lowercase());
    text.len() <= 253
        && text.contains('.')
        && text.split('.').all(part)
        && (named || last.starts_with("xn--"))
}
/// Text made safe for a terminal. Line breaks stay when `lines` is set.
pub fn printable(text: &str, lines: bool) -> String {
    text.chars()
        .map(|c| match c {
            '\n' if lines => c,
            '\t' => ' ',
            c if c.is_control() || turns(c) => '\u{fffd}',
            c => c,
        })
        .collect()
}

pub struct Workspace {
    folder: PathBuf,
    db: Connection,
    clock: Clock,
    real: bool,
}

/// The longest wait for other programs when the file is opened. The assistants' programs do not wait
/// long for a server that starts.
const PATIENCE: Duration = Duration::from_secs(10);
/// The longest wait for other programs in one whole call. The clients wait 45 seconds (register.ts,
/// ridge_browser_mcp.ts and connect/), so none gives up on a call that is then done. It has to be
/// this long: when a disk stalls, one write can take three seconds, and six may be in the queue.
const CALL: Duration = Duration::from_secs(30);
thread_local! {
    static STARTED: Cell<Option<Instant>> = const { Cell::new(None) };
    static WITHIN: Cell<Option<(Instant, Duration)>> = const { Cell::new(None) };
    static WROTE: Cell<Option<Instant>> = const { Cell::new(None) };
}
/// How often a program that waits looks again. SQLite's own wait looks ten times a second.
const LOOK: Duration = Duration::from_millis(10);
/// SQLite gives the file to whoever looks at the right moment, not to who waited longest.
fn wait(tries: i32) -> bool {
    if tries == 0 {
        STARTED.set(Some(Instant::now()));
    }
    std::thread::sleep(LOOK);
    !time_left().is_zero()
}
fn time_left() -> Duration {
    let one = STARTED.get().map(|since| (since, PATIENCE));
    let (since, limit) = WITHIN.get().or(one).unwrap_or((Instant::now(), PATIENCE));
    limit.saturating_sub(since.elapsed())
}

/// One limit for all waits of this work together. Inside other such work, that one's limit counts.
fn within<T>(limit: Duration, work: impl FnOnce() -> T) -> T {
    if WITHIN.get().is_some() {
        return work();
    }
    WITHIN.set(Some((Instant::now(), limit)));
    let result = work();
    WITHIN.set(None);
    result
}
fn patiently<T>(work: impl FnOnce() -> Outcome<T>) -> Outcome<T> {
    within(PATIENCE, work)
}
/// For a program that is started for one answer. It opens the file, waits and writes within the time
/// of one call. Not for work that asks a person something.
pub fn one_call<T>(work: impl FnOnce() -> T) -> T {
    within(CALL, work)
}

fn private(folder: &Path) -> Outcome<()> {
    let info = folder
        .symlink_metadata()
        .map_err(|_| Refusal::Unavailable)?;
    if !info.file_type().is_dir() {
        return Err(Refusal::Unavailable);
    }
    #[cfg(unix)]
    {
        use std::os::unix::fs::PermissionsExt;
        if info.permissions().mode() & 0o077 != 0 {
            return Err(Refusal::Unavailable);
        }
    }
    Ok(())
}
fn version(db: &Connection) -> Outcome<i64> {
    Ok(db.pragma_query_value(None, "user_version", |r| r.get(0))?)
}
fn defined_by(db: &Connection, sql: &str) -> Outcome<bool> {
    let reference = Connection::open_in_memory()?;
    reference.execute_batch(sql)?;
    let (want, have) = (definitions(&reference), definitions(db));
    Ok(matches!((want, have), (Ok(want), Ok(have)) if want == have))
}
/// All of it or nothing. Another session may have done it while this one waited.
fn upgrade(db: &mut Connection) -> Outcome<()> {
    db.execute_batch("PRAGMA temp_store=MEMORY;")?;
    let tx = db.transaction_with_behavior(TransactionBehavior::Immediate)?;
    let was = match version(&tx)? {
        1 => SQL_V1,
        2 => SQL_V2,
        _ => return Ok(()),
    };
    if !defined_by(&tx, was)? {
        return Err(Refusal::Unavailable);
    }
    if was == SQL_V1 {
        tx.execute_batch(include_str!("sql/assistant_upgrade.sql"))?;
        tx.execute_batch(SQL_V2)?;
        tx.execute_batch(include_str!("sql/assistant_upgraded.sql"))?;
    }
    tx.execute_batch(SQL_V3)?;
    tx.pragma_update(None, "user_version", SCHEMA)?;
    Ok(tx.commit()?)
}
/// A whole file of this kind, in any version.
fn checked(db: &Connection) -> Outcome<()> {
    let app: i64 = db.pragma_query_value(None, "application_id", |r| r.get(0))?;
    let status: String = db.query_row("PRAGMA quick_check", [], |r| r.get(0))?;
    if app != APP_ID || status != "ok" {
        return Err(Refusal::Unavailable);
    }
    Ok(())
}
/// Takes one step back for each version, inside the caller's transaction. Drafts, tasks and the main
/// switches stay as they are now. True if everything had to be switched off, because the earlier
/// version cannot hold an assistant to what the owner has set.
fn older(tx: &Transaction, folder: &Path, target: i64, time: i64) -> Outcome<bool> {
    let mut narrow = false;
    if version(tx)? == SCHEMA {
        narrow = tx.query_row(
            "SELECT EXISTS (SELECT 1 FROM mode WHERE read_only = 1)
                 OR EXISTS (SELECT 1 FROM tool WHERE allowed = 0)",
            [],
            |r| r.get(0),
        )?;
        if live::count(tx, folder)? > 0 {
            return Err(Refusal::Busy);
        }
        if narrow {
            tx.execute("UPDATE switch SET off = 1", [])?;
        }
        // Asked for again in the version that will send them.
        end(tx, time, "expired", "state IN ('waiting', 'approved')", [])?;
        tx.execute_batch("DROP TABLE mode; DROP TABLE tool; DROP TABLE live;")?;
    }
    if target == 1 {
        tx.execute_batch(include_str!("sql/assistant_back.sql"))?;
        tx.execute_batch(SQL_V1)?;
        tx.execute_batch(include_str!("sql/assistant_backed.sql"))?;
    }
    tx.pragma_update(None, "user_version", target)?;
    let sql = if target == 1 { SQL_V1 } else { SQL_V2 };
    if !defined_by(tx, sql)? {
        return Err(Refusal::Unavailable);
    }
    Ok(narrow)
}
fn file(folder: &Path) -> Outcome<PathBuf> {
    if !folder.is_absolute() {
        return Err(Refusal::Invalid);
    }
    Ok(folder.join(FILE))
}

impl Workspace {
    /// Makes the folder and the file, or brings what is there to this version. Only setup calls it:
    /// an earlier Ridge that is still registered could not open the file any more.
    pub fn create(folder: &Path) -> Outcome<()> {
        let path = file(folder)?;
        if path.symlink_metadata().is_ok() {
            return patiently(|| {
                let mut db = Self::connection(folder)?;
                let look = db.unchecked_transaction()?;
                checked(&look)?;
                let older = [1, 2].contains(&version(&look)?);
                look.commit()?;
                if older {
                    upgrade(&mut db)?;
                }
                Ok(())
            })
            .and_then(|()| Self::open(folder).map(|_| ()));
        }
        let mut builder = std::fs::DirBuilder::new();
        builder.recursive(true);
        #[cfg(unix)]
        {
            use std::os::unix::fs::DirBuilderExt;
            builder.mode(0o700);
        }
        builder.create(folder).map_err(|_| Refusal::Unavailable)?;
        private(folder)?;
        // Built under another name first, so an interrupted start leaves no half-made file.
        let partial = folder.join(format!("{FILE}.{}.new", std::process::id()));
        let made = (|| -> Outcome<()> {
            reserve(&partial).map_err(|_| Refusal::Unavailable)?;
            let mut db = connect(&partial).map_err(|_| Refusal::Unavailable)?;
            let tx = db.transaction_with_behavior(TransactionBehavior::Immediate)?;
            tx.execute_batch(SQL)?;
            tx.pragma_update(None, "application_id", APP_ID)?;
            tx.pragma_update(None, "user_version", SCHEMA)?;
            tx.commit()?;
            drop(db);
            // Unlike a rename, a hard link never replaces a file made by someone else meanwhile.
            std::fs::hard_link(&partial, &path).or_else(|_| {
                if path.symlink_metadata().is_ok() {
                    Ok(())
                } else {
                    Err(Refusal::Unavailable)
                }
            })
        })();
        let _ = std::fs::remove_file(&partial);
        made?;
        Self::open(folder).map(|_| ())
    }
    pub fn open(folder: &Path) -> Outcome<Self> {
        Self::open_at(folder, now)
    }
    /// Never changes the file. One of an earlier version is refused as such.
    pub fn open_at(folder: &Path, clock: Clock) -> Outcome<Self> {
        patiently(|| {
            let db = Self::connection(folder)?;
            // One look for all of it. Each look has to find a gap between the writers, and on a slow
            // disk several looks one after the other did not fit into the time.
            let look = db.unchecked_transaction()?;
            checked(&look)?;
            let is = version(&look)?;
            for (older, sql) in [(1, SQL_V1), (2, SQL_V2)] {
                if is == older && defined_by(&look, sql)? {
                    return Err(Refusal::Older);
                }
            }
            if is != SCHEMA || !defined_by(&look, SQL)? {
                return Err(Refusal::Unavailable);
            }
            look.commit()?;
            Ok(Self {
                folder: folder.to_owned(),
                db,
                clock,
                real: REAL_ACCOUNTS,
            })
        })
    }
    /// The file in any version, not looked at yet.
    fn connection(folder: &Path) -> Outcome<Connection> {
        let path = file(folder)?;
        private(folder)?;
        let db = connect_with(&path, |db| db.busy_handler(Some(wait)))
            .map_err(|_| Refusal::Unavailable)?;
        // Several sessions may write at once, and each write waits for the disk. Emptying the journal
        // is quicker on Windows than deleting it, and no other program can hold it open meanwhile.
        db.execute_batch("PRAGMA secure_delete=ON; PRAGMA journal_mode=TRUNCATE;")?;
        Ok(db)
    }
    /// Brings the file back to an earlier version, for a rollback. Refused while an assistant is
    /// connected. True if everything was switched off for it.
    pub fn step_back(folder: &Path, target: i64) -> Outcome<bool> {
        let time = now();
        patiently(|| {
            let mut db = Self::connection(folder)?;
            db.execute_batch("PRAGMA temp_store=MEMORY;")?;
            let tx = db.transaction_with_behavior(TransactionBehavior::Immediate)?;
            checked(&tx)?;
            let at = version(&tx)?;
            if at == target {
                return Ok(false);
            }
            if !(1..SCHEMA).contains(&target) || at < target || at > SCHEMA {
                return Err(Refusal::Invalid);
            }
            let narrow = older(&tx, folder, target, time)?;
            note(&tx, time, "owner", "all", "", "step-back", "ok", None)?;
            tx.commit()?;
            Ok(narrow)
        })
    }
    /// The emergency stop for a file of an earlier version, which has the same main switch.
    pub fn stop_older(folder: &Path) -> Outcome<()> {
        let time = now();
        patiently(|| {
            let mut db = Self::connection(folder)?;
            let tx = db.transaction_with_behavior(TransactionBehavior::Immediate)?;
            checked(&tx)?;
            tx.execute("UPDATE switch SET off = 1", [])?;
            if version(&tx)? > 1 {
                end(&tx, time, "expired", "state = 'approved'", [])?;
            }
            note(&tx, time, "owner", "all", "", "stop", "ok", None)?;
            Ok(tx.commit()?)
        })
    }
    /// For tests against pretend services. The program never calls it.
    pub fn with_pretend_services(mut self) -> Self {
        self.real = true;
        self
    }
    /// Where a request can go now.
    pub fn destinations(&self) -> &'static [&'static str] {
        if self.real {
            &DESTINATIONS
        } else {
            &DESTINATIONS[..1]
        }
    }

    pub fn folder(&self) -> &Path {
        &self.folder
    }
    /// The right to write, in the order in which programs asked for it.
    fn begin(&mut self) -> Outcome<Transaction<'_>> {
        let start = Instant::now();
        let (folder, db) = (&self.folder, &mut self.db);
        let tx = within(CALL, move || -> Outcome<_> {
            let _turn = turn::wait_for_turn(folder);
            Ok(db.transaction_with_behavior(TransactionBehavior::Immediate)?)
        })?;
        // Others can read until this one is written down. When writes follow each other closely, all
        // who wait to read get the time to look at least once.
        let busy = start.elapsed() > LOOK;
        if busy || WROTE.get().is_some_and(|at| at.elapsed() < PATIENCE) {
            std::thread::sleep(LOOK * 2);
        }
        WROTE.set(Some(Instant::now()));
        Ok(tx)
    }

    /// An owner's change and its history row, together or not at all.
    fn change<T>(
        &mut self,
        action: &str,
        name: &str,
        profile: &str,
        work: impl FnOnce(&Transaction) -> Outcome<(T, Option<i64>)>,
    ) -> Outcome<T> {
        let time = (self.clock)();
        let tx = self.begin()?;
        let (value, item) = work(&tx)?;
        note(&tx, time, "owner", name, profile, action, "ok", item)?;
        tx.commit()?;
        Ok(value)
    }

    /// Adds an assistant with the first permissions, or leaves an existing one as it is. One that the
    /// owner has switched off by name stays off in a new profile too.
    pub fn enroll(&mut self, name: &str, profile: &str) -> Outcome<()> {
        check_client(name, profile)?;
        if known(&self.db, name, Some(profile))? {
            return Ok(());
        }
        self.change("enroll", name, profile, |tx| {
            tx.execute(
                "INSERT OR IGNORE INTO client(name, profile, off)
                 VALUES (?1, ?2, (SELECT coalesce(max(off), 0) FROM client WHERE name = ?1))",
                [name, profile],
            )?;
            Ok(((), None))
        })
    }
    /// Without a name, the main switch. With one, that assistant in every profile.
    pub fn switch(&mut self, name: Option<&str>, off: bool) -> Outcome<()> {
        let time = (self.clock)();
        let action = if off { "off" } else { "on" };
        self.change(action, name.unwrap_or("all"), "", |tx| {
            let changed = match name {
                None => tx.execute("UPDATE switch SET off = ?1", [off])?,
                Some(name) => tx.execute(
                    "UPDATE client SET off = ?1 WHERE name = ?2",
                    params![off, name],
                )?,
            };
            if changed == 0 {
                return Err(Refusal::NotFound);
            }
            if off {
                let who = name.unwrap_or("");
                end(
                    tx,
                    time,
                    "expired",
                    "state = 'approved' AND (?1 = '' OR name = ?1)",
                    [who],
                )?;
            }
            Ok(((), None))
        })
    }
    pub fn allow(&mut self, name: &str, profile: &str, group: Group, yes: bool) -> Outcome<()> {
        let time = (self.clock)();
        let action = format!("{}.{}", if yes { "allow" } else { "deny" }, group.word());
        self.change(&action, name, profile, |tx| {
            if !known(tx, name, Some(profile))? {
                return Err(Refusal::NotFound);
            }
            tx.execute(
                "INSERT INTO permission(name, profile, what, allowed) VALUES (?1, ?2, ?3, ?4)
                 ON CONFLICT DO UPDATE SET allowed = excluded.allowed",
                params![name, profile, group.word(), yes],
            )?;
            if group == Group::Requests && !yes {
                let filter = "state = 'approved' AND name = ?1 AND profile = ?2";
                end(tx, time, "expired", filter, [name, profile])?;
            }
            Ok(((), None))
        })
    }
    /// `what` is one of `LIMITS`.
    pub fn limit(&mut self, name: &str, profile: &str, what: &str, most: i64) -> Outcome<()> {
        if !LIMITS.iter().any(|l| l.0 == what) || !(0..=100_000).contains(&most) {
            return Err(Refusal::Invalid);
        }
        self.change(&format!("limit.{what}"), name, profile, |tx| {
            if !known(tx, name, Some(profile))? {
                return Err(Refusal::NotFound);
            }
            tx.execute(
                "INSERT INTO quota(name, profile, what, most) VALUES (?1, ?2, ?3, ?4)
                 ON CONFLICT DO UPDATE SET most = excluded.most",
                params![name, profile, what, most],
            )?;
            Ok(((), Some(most)))
        })
    }
    pub fn is_off(&self) -> Outcome<bool> {
        Ok(self
            .db
            .query_row("SELECT off FROM switch", [], |r| r.get(0))?)
    }
    pub fn clients(&self) -> Outcome<Vec<Client>> {
        let day = (self.clock)() / DAY;
        let mut query = self
            .db
            .prepare("SELECT name, profile, off FROM client ORDER BY name, profile")?;
        let rows = query.query_map([], |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)))?;
        let rows: Vec<(String, String, bool)> = rows.collect::<rusqlite::Result<_>>()?;
        rows.into_iter()
            .map(|(name, profile, off)| {
                let mut allowed = Vec::new();
                for group in Group::ALL {
                    if allows(&self.db, &name, &profile, group)? {
                        allowed.push(group);
                    }
                }
                let mut today = Vec::new();
                for (what, _) in LIMITS {
                    let (used, most) = counted(&self.db, &name, &profile, day, what)?;
                    today.push((what, used, most));
                }
                Ok(Client {
                    name,
                    profile,
                    off,
                    allowed,
                    today,
                })
            })
            .collect()
    }
    pub fn choices(&self, profile: &str, what: &str) -> Outcome<Vec<String>> {
        one_of(profile, &PROFILES)?;
        one_of(what, &CHOICES)?;
        let sql = "SELECT value FROM choice WHERE profile = ?1 AND what = ?2 ORDER BY value";
        let mut query = self.db.prepare(sql)?;
        let rows = query.query_map([profile, what], |r| r.get(0))?;
        Ok(rows.collect::<rusqlite::Result<_>>()?)
    }
    /// Adds or removes one thing the owner picks. The history says that, but not what.
    pub fn choose(&mut self, profile: &str, what: &str, value: &str, yes: bool) -> Outcome<()> {
        one_of(profile, &PROFILES)?;
        one_of(what, &CHOICES)?;
        let fits = if what == "site" {
            host(value)
        } else {
            folder_id(value)
        };
        if yes && !fits {
            return Err(Refusal::Invalid);
        }
        let held = self.choices(profile, what)?.len() as i64;
        let action = format!("{what}.{}", if yes { "add" } else { "remove" });
        self.change(&action, "", profile, |tx| {
            if yes && held >= MAX_CHOICES {
                return Err(Refusal::Full);
            }
            let sql = if yes {
                "INSERT OR IGNORE INTO choice(profile, what, value) VALUES (?1, ?2, ?3)"
            } else {
                "DELETE FROM choice WHERE profile = ?1 AND what = ?2 AND value = ?3"
            };
            if tx.execute(sql, [profile, what, value])? == 0 && !yes {
                return Err(Refusal::NotFound);
            }
            Ok(((), None))
        })
    }
    pub fn drafts(&self) -> Outcome<Vec<Draft>> {
        read_drafts(&self.db, "1 = 1", [])
    }
    pub fn draft(&self, id: i64) -> Outcome<Draft> {
        read_drafts(&self.db, "id = ?1", [id])?
            .pop()
            .ok_or(Refusal::NotFound)
    }
    /// One draft, or every draft and every text kept in a request. Says how many drafts went.
    pub fn delete(&mut self, id: Option<i64>) -> Outcome<usize> {
        let time = (self.clock)();
        self.change("draft.delete", "", "", |tx| {
            let gone = match id {
                Some(id) => tx.execute("DELETE FROM draft WHERE id = ?1", [id])?,
                None => {
                    end(tx, time, "refused", "state IN ('waiting', 'approved')", [])?;
                    // Being sent at this moment: emptied when that ends.
                    tx.execute(
                        "UPDATE request SET title = '', text = '', details = '{}'
                         WHERE state <> 'sending'",
                        [],
                    )?;
                    tx.execute("DELETE FROM draft", [])?
                }
            };
            if id.is_some() && gone == 0 {
                return Err(Refusal::NotFound);
            }
            Ok((gone, id))
        })
    }
    /// The newest rows, oldest first.
    pub fn history(&self, name: Option<&str>, most: i64) -> Outcome<Vec<Row>> {
        if let Some(name) = name {
            if !known(&self.db, name, None)? {
                return Err(Refusal::NotFound);
            }
        }
        let mut query = self.db.prepare(
            "SELECT datetime(created, 'unixepoch', 'localtime'), who, name, profile, action,
                    outcome, item, created
             FROM (SELECT * FROM history WHERE ?1 IS NULL OR name = ?1 ORDER BY seq DESC LIMIT ?2)
             ORDER BY seq",
        )?;
        let rows = query.query_map(params![name, most], |r| {
            Ok(Row {
                time: r.get(0)?,
                who: r.get(1)?,
                name: r.get(2)?,
                profile: r.get(3)?,
                action: r.get(4)?,
                outcome: r.get(5)?,
                item: r.get(6)?,
                unix: r.get(7)?,
            })
        })?;
        Ok(rows.collect::<rusqlite::Result<_>>()?)
    }

    /// `at` is a time of day, `HH:MM`, or `YYYY-MM-DD HH:MM` for the first occurrence. Local time.
    pub fn add_task(
        &mut self,
        (name, profile): (&str, &str),
        repeats: &str,
        at: &str,
        heading: &str,
        instruction: &str,
    ) -> Outcome<Task> {
        one_of(repeats, &REPEATS)?;
        let heading = title(heading)?.to_owned();
        let instruction = body(instruction)?;
        if heading.is_empty() || instruction.len() > 4096 {
            return Err(Refusal::Invalid);
        }
        let time = (self.clock)();
        self.change("task.add", name, profile, |tx| {
            if !known(tx, name, Some(profile))? {
                return Err(Refusal::NotFound);
            }
            let held: i64 = tx.query_row("SELECT count(*) FROM task", [], |r| r.get(0))?;
            if held >= MAX_TASKS {
                return Err(Refusal::Full);
            }
            let due = first(tx, repeats, at, time)?;
            tx.execute(
                "INSERT INTO task(name, profile, title, instruction, repeats, due)
                 VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
                params![name, profile, heading, instruction, repeats, due],
            )?;
            let id = tx.last_insert_rowid();
            let task = read_tasks(tx, "id = ?1", [id])?
                .pop()
                .ok_or(Refusal::Unavailable)?;
            Ok((task, Some(id)))
        })
    }
    pub fn tasks(&self) -> Outcome<Vec<Task>> {
        read_tasks(&self.db, "1 = 1", [])
    }
    pub fn tasks_due(&self) -> Outcome<usize> {
        let time = local(&self.db, (self.clock)())?;
        Ok(read_tasks(&self.db, "due <= ?1", [time])?.len())
    }
    pub fn remove_task(&mut self, id: i64) -> Outcome<()> {
        self.change("task.remove", "", "", |tx| {
            match tx.execute("DELETE FROM task WHERE id = ?1", [id])? {
                1 => Ok(((), Some(id))),
                _ => Err(Refusal::NotFound),
            }
        })
    }

    /// Every request, newest last, after ending those whose time is over.
    pub fn requests(&mut self) -> Outcome<Vec<Request>> {
        let time = (self.clock)();
        let tx = self.begin()?;
        run_out(&tx, time)?;
        let all = read_requests(&tx, "1 = 1", [])?;
        tx.commit()?;
        Ok(all)
    }
    pub fn request(&mut self, id: i64) -> Outcome<Request> {
        let found = self.requests()?.into_iter().find(|r| r.id == id);
        found.ok_or(Refusal::NotFound)
    }
    /// Moves one request on, if it is in the state `from` and its assistant is not stopped.
    fn step(
        &mut self,
        action: &str,
        id: i64,
        from: &[&str],
        to: &str,
        check: impl FnOnce(&Transaction, &Request) -> Outcome<()>,
    ) -> Outcome<Request> {
        let time = (self.clock)();
        let tx = self.begin()?;
        run_out(&tx, time)?;
        let moved = (|| {
            let found = read_requests(&tx, "id = ?1", [id])?
                .pop()
                .ok_or(Refusal::NotFound)?;
            if !from.contains(&found.state.as_str()) {
                return Err(Refusal::Changed);
            }
            check(&tx, &found)?;
            Ok(found)
        })();
        // What ran out stays ended, also when this step is refused.
        let found = match moved {
            Ok(found) => found,
            Err(refusal) => {
                tx.commit()?;
                return Err(refusal);
            }
        };
        end(&tx, time, to, "id = ?1", [id])?;
        note(
            &tx,
            time,
            "owner",
            &found.name,
            &found.profile,
            action,
            to,
            Some(id),
        )?;
        tx.commit()?;
        Ok(found)
    }
    /// The owner's choice of the account, and of the picture for Instagram. It becomes part of what
    /// is approved.
    pub fn aim(&mut self, id: i64, account: &str, image: Option<Picture>) -> Outcome<()> {
        let digits = !account.is_empty() && account.bytes().all(|b| b.is_ascii_digit());
        if !digits || account.len() > 30 || image.is_some_and(|i| !picture(i.address)) {
            return Err(Refusal::Invalid);
        }
        let real = self.real;
        let time = (self.clock)();
        let tx = self.begin()?;
        run_out(&tx, time)?;
        let mut r = read_requests(&tx, "id = ?1 AND state = 'waiting'", [id])?
            .pop()
            .ok_or(Refusal::NotFound)?;
        open_to(real, &r.destination)?;
        let social = ["linkedin", "instagram"].contains(&r.destination.as_str());
        if !social || (r.destination == "instagram") != image.is_some() {
            return Err(Refusal::Invalid);
        }
        if r.sum() != r.digest {
            return Err(Refusal::Changed);
        }
        let mut details = serde_json::json!({ "account": account });
        if let Some(image) = image {
            details["picture"] = image.address.into();
            details["picture_sha256"] = hex(&image.sha256).into();
        }
        r.details = details.to_string();
        tx.execute(
            "UPDATE request SET details = ?2, digest = ?3 WHERE id = ?1",
            params![id, r.details, r.sum()],
        )?;
        Ok(tx.commit()?)
    }
    /// The owner's yes to exactly what `digest` covers.
    pub fn approve(&mut self, id: i64, digest: &[u8]) -> Outcome<()> {
        let real = self.real;
        self.step("request.approve", id, &["waiting"], "approved", |tx, r| {
            open_to(real, &r.destination)?;
            may_go(tx, r)?;
            if r.digest != digest {
                return Err(Refusal::Changed);
            }
            Ok(())
        })
        .map(|_| ())
    }
    pub fn refuse(&mut self, id: i64) -> Outcome<()> {
        let open = ["waiting", "approved"];
        self.step("request.refuse", id, &open, "refused", |_, _| Ok(()))
            .map(|_| ())
    }
    /// Takes an approved request, once, for the program that sends it.
    pub fn claim(&mut self, id: i64) -> Outcome<Request> {
        let real = self.real;
        self.step("request.claim", id, &["approved"], "sending", |tx, r| {
            open_to(real, &r.destination)?;
            may_go(tx, r)
        })
    }
    /// Whether a claimed request may still go out. The sending program asks just before the step that
    /// others can see.
    pub fn still(&mut self, id: i64) -> Outcome<()> {
        let real = self.real;
        let tx = self.db.transaction()?;
        let r = read_requests(&tx, "id = ?1", [id])?
            .pop()
            .ok_or(Refusal::NotFound)?;
        let age = (self.clock)() - r.since;
        if r.state != "sending" || !(0..SENDING).contains(&age) {
            return Err(Refusal::Changed);
        }
        open_to(real, &r.destination)?;
        may_go(&tx, &r)
    }
    /// What became of a claimed request: `sent`, `failed`, or `unknown` if nobody can tell.
    pub fn finish(&mut self, id: i64, outcome: &str) -> Outcome<()> {
        one_of(outcome, &["sent", "failed", "unknown"])?;
        self.step("request.result", id, &["sending"], outcome, |_, _| Ok(()))
            .map(|_| ())
    }
    /// The owner has looked at the destination and says what happened.
    pub fn settle(&mut self, id: i64, outcome: &str) -> Outcome<()> {
        one_of(outcome, &["sent", "failed"])?;
        self.step("request.settle", id, &["unknown"], outcome, |_, _| Ok(()))
            .map(|_| ())
    }

    /// The assistant's side. The pair must have been enrolled by the owner.
    pub fn session(self, name: &str, profile: &str) -> Outcome<Session> {
        check_client(name, profile)?;
        if !known(&self.db, name, Some(profile))? {
            return Err(Refusal::NotFound);
        }
        Ok(Session {
            space: self,
            name: name.to_owned(),
            profile: profile.to_owned(),
            live: None,
        })
    }
}

fn known(db: &Connection, name: &str, profile: Option<&str>) -> Outcome<bool> {
    Ok(db.query_row(
        "SELECT EXISTS(SELECT 1 FROM client WHERE name = ?1 AND (?2 IS NULL OR profile = ?2))",
        params![name, profile],
        |r| r.get(0),
    )?)
}

fn allows(db: &Connection, name: &str, profile: &str, group: Group) -> Outcome<bool> {
    let set: Option<bool> = db.query_row(
        "SELECT (SELECT allowed FROM permission WHERE name = ?1 AND profile = ?2 AND what = ?3)",
        [name, profile, group.word()],
        |r| r.get(0),
    )?;
    Ok(set.unwrap_or(group.at_first()))
}
/// Used on that day, and the limit.
fn counted(
    db: &Connection,
    name: &str,
    profile: &str,
    day: i64,
    what: &str,
) -> Outcome<(i64, i64)> {
    let first = LIMITS.iter().find(|l| l.0 == what);
    let first = first.ok_or(Refusal::Invalid)?.1;
    Ok(db.query_row(
        "SELECT ifnull((SELECT used FROM usage
                        WHERE name = ?1 AND profile = ?2 AND day = ?3 AND what = ?4), 0),
                ifnull((SELECT most FROM quota
                        WHERE name = ?1 AND profile = ?2 AND what = ?4), ?5)",
        params![name, profile, day, what, first],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?)
}
/// One more. Returns how many that makes on that day.
fn count(db: &Connection, name: &str, profile: &str, day: i64, what: &str) -> Outcome<i64> {
    Ok(db.query_row(
        "INSERT INTO usage(name, profile, day, what, used) VALUES (?1, ?2, ?3, ?4, 1)
         ON CONFLICT DO UPDATE SET used = used + 1 RETURNING used",
        params![name, profile, day, what],
        |r| r.get(0),
    )?)
}
fn stopped(db: &Connection, name: &str, profile: &str) -> Outcome<bool> {
    Ok(db.query_row(
        "SELECT off OR (SELECT off FROM switch) FROM client WHERE name = ?1 AND profile = ?2",
        [name, profile],
        |r| r.get(0),
    )?)
}

// ---- Requests ------------------------------------------------------------------------------------

fn read_requests<P: rusqlite::Params>(
    db: &Connection,
    filter: &str,
    p: P,
) -> Outcome<Vec<Request>> {
    let mut query = db.prepare(&format!(
        "SELECT id, name, profile, draft, revision, destination, details, kind, title, text, nonce,
                digest, state, since
         FROM request WHERE {filter} ORDER BY id"
    ))?;
    let rows = query.query_map(p, |r| {
        Ok(Request {
            id: r.get(0)?,
            name: r.get(1)?,
            profile: r.get(2)?,
            draft: r.get(3)?,
            revision: r.get(4)?,
            destination: r.get(5)?,
            details: r.get(6)?,
            kind: r.get(7)?,
            title: r.get(8)?,
            text: r.get(9)?,
            nonce: r.get(10)?,
            digest: r.get(11)?,
            state: r.get(12)?,
            since: r.get(13)?,
        })
    })?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}
/// Puts requests into the state `to`. Only an open or doubtful one keeps its text.
fn end<P: rusqlite::Params>(
    tx: &Connection,
    time: i64,
    to: &str,
    filter: &str,
    p: P,
) -> Outcome<usize> {
    let open = ["waiting", "approved", "sending", "unknown"].contains(&to);
    let empty = if open {
        ""
    } else {
        ", title = '', text = '', details = '{}'"
    };
    // `to` is always one of this module's own words, and `time` a number.
    let sql = format!("UPDATE request SET state = '{to}', since = {time}{empty} WHERE {filter}");
    Ok(tx.execute(&sql, p)?)
}
/// Ends what has waited too long. A clock that was set back counts as too long as well.
fn run_out(tx: &Connection, time: i64) -> Outcome<()> {
    for (from, to, most) in [
        ("waiting", "expired", WAITING),
        ("approved", "expired", APPROVED),
        ("sending", "unknown", SENDING),
    ] {
        let late = "state = ?1 AND (since > ?2 OR since <= ?2 - ?3)";
        for r in read_requests(tx, late, params![from, time, most])? {
            end(tx, time, to, "id = ?1", [r.id])?;
            let action = "request.timeout";
            note(
                tx,
                time,
                "ridge",
                &r.name,
                &r.profile,
                action,
                to,
                Some(r.id),
            )?;
        }
    }
    tx.execute(
        "DELETE FROM request WHERE since < ?1
         AND state NOT IN ('waiting', 'approved', 'sending', 'unknown')",
        [time - KEEP_DAYS * DAY],
    )?;
    Ok(())
}
/// Asked at the approval and again when it is used.
fn may_go(tx: &Transaction, r: &Request) -> Outcome<()> {
    if stopped(tx, &r.name, &r.profile)? {
        return Err(Refusal::Off);
    }
    if !allows(tx, &r.name, &r.profile, Group::Requests)? {
        return Err(Refusal::NotAllowed);
    }
    if let Some(held) = live::held_back(tx, &r.name, &r.profile, "request.create")? {
        return Err(held);
    }
    if r.sum() != r.digest {
        return Err(Refusal::Changed);
    }
    // Without an account there is nowhere for it to go; the review asks for one.
    let details: serde_json::Value =
        serde_json::from_str(&r.details).map_err(|_| Refusal::Unavailable)?;
    let ready = match r.destination.as_str() {
        "practice" => true,
        "linkedin" => details["account"].is_string(),
        "instagram" => ["account", "picture", "picture_sha256"]
            .iter()
            .all(|k| details[k].is_string()),
        "calendar" => details["start"].is_string() && details["end"].is_string(),
        _ => false,
    };
    if ready {
        Ok(())
    } else {
        Err(Refusal::Invalid)
    }
}
fn open_to(real: bool, destination: &str) -> Outcome<()> {
    one_of(destination, &DESTINATIONS)?;
    if real || destination == "practice" {
        Ok(())
    } else {
        Err(Refusal::RealOff)
    }
}
pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}
/// The picture of a post: where the service fetches it, and what must be found there.
#[derive(Clone, Copy)]
pub struct Picture<'a> {
    pub address: &'a str,
    pub sha256: [u8; 32],
}
/// When and where an event is, and which one it changes. The draft holds its title and text.
#[derive(Clone, Copy, Default)]
pub struct Event<'a> {
    /// Both a day, `YYYY-MM-DD`, with the end not included, or both a moment with its offset.
    pub start: &'a str,
    pub end: &'a str,
    /// Without one, a changed event keeps the place it has.
    pub place: Option<&'a str>,
    /// The ID and the etag of the event to change, as the assistant read them.
    pub change: Option<(&'a str, &'a str)>,
}
impl Event<'_> {
    fn details(&self, db: &Connection) -> Outcome<String> {
        let day = |t: &str| t.len() == 10;
        let point = |t: &str| -> Outcome<f64> {
            let form = match t.len() {
                10 => "0000-00-00",
                20 => "0000-00-00T00:00:00Z",
                25 if t.as_bytes()[19] == b'-' => "0000-00-00T00:00:00-00:00",
                _ => "0000-00-00T00:00:00+00:00",
            };
            if !shape(t, form) {
                return Err(Refusal::Invalid);
            }
            // SQLite turns 31 February into March, so the wall clock part must come back unchanged.
            let wall = &t[..t.len().min(19)];
            let sql = "SELECT julianday(?1), strftime(?3, ?2, '+0 days')";
            let format = if day(t) {
                "%Y-%m-%d"
            } else {
                "%Y-%m-%dT%H:%M:%S"
            };
            let (point, same): (Option<f64>, Option<String>) =
                db.query_row(sql, [t, wall, format], |r| Ok((r.get(0)?, r.get(1)?)))?;
            match point {
                Some(point) if same.as_deref() == Some(wall) => Ok(point),
                _ => Err(Refusal::Invalid),
            }
        };
        if day(self.start) != day(self.end) || point(self.end)? <= point(self.start)? {
            return Err(Refusal::Invalid);
        }
        let mut details = serde_json::json!({"calendar":"primary","start":self.start,
            "end":self.end});
        if let Some(place) = self.place {
            details["place"] = title(place)?.into();
        }
        if let Some((id, etag)) = self.change {
            let sign = |b: u8| b.is_ascii_alphanumeric() || b == b'_' || b == b'-';
            let known = (5..=1024).contains(&id.len()) && id.bytes().all(sign);
            // As the service writes it, in quotes. A weak one ("W/") cannot protect a change.
            let inner = etag.strip_prefix('"').and_then(|e| e.strip_suffix('"'));
            let tagged = inner.is_some_and(|e| {
                (1..=200).contains(&e.len()) && e.bytes().all(|b| b.is_ascii_graphic() && b != b'"')
            });
            if !known || !tagged {
                return Err(Refusal::Invalid);
            }
            details["change"] = serde_json::json!({ "id": id, "etag": etag });
        }
        Ok(details.to_string())
    }
}
/// Whether each sign fits the form, in which 0 stands for a digit.
fn shape(text: &str, form: &str) -> bool {
    text.len() == form.len()
        && text.bytes().zip(form.bytes()).all(|(t, f)| match f {
            b'0' => t.is_ascii_digit(),
            f => t == f,
        })
}
/// A web address of a picture that a service will fetch.
fn picture(address: &str) -> bool {
    let plain = |c: char| c.is_ascii_graphic() && !matches!(c, '"' | '\\' | '<' | '>' | '#');
    let rest = address.strip_prefix("https://").unwrap_or("");
    let (name, path) = rest.split_once('/').unwrap_or(("", ""));
    address.len() <= 1000 && host(name) && !path.is_empty() && path.chars().all(plain)
}

#[allow(clippy::too_many_arguments)]
fn note(
    tx: &Connection,
    time: i64,
    who: &str,
    name: &str,
    profile: &str,
    action: &str,
    outcome: &str,
    item: Option<i64>,
) -> Outcome<()> {
    tx.execute(
        "INSERT INTO history(created, who, name, profile, action, outcome, item)
         VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)",
        params![time, who, name, profile, action, outcome, item],
    )?;
    tx.execute(
        "DELETE FROM history WHERE created < ?1 OR seq <= (SELECT max(seq) FROM history) - ?2",
        [time - KEEP_DAYS * DAY, KEEP_ROWS],
    )?;
    Ok(())
}

fn read_drafts<P: rusqlite::Params>(db: &Connection, filter: &str, p: P) -> Outcome<Vec<Draft>> {
    let mut query = db.prepare(&format!(
        "SELECT id, name, profile, kind, title, text, revision, updated
         FROM draft WHERE {filter} ORDER BY id"
    ))?;
    let rows = query.query_map(p, |r| {
        Ok(Draft {
            id: r.get(0)?,
            name: r.get(1)?,
            profile: r.get(2)?,
            kind: r.get(3)?,
            title: r.get(4)?,
            text: r.get(5)?,
            revision: r.get(6)?,
            updated: r.get(7)?,
        })
    })?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}
fn read_tasks<P: rusqlite::Params>(db: &Connection, filter: &str, p: P) -> Outcome<Vec<Task>> {
    let mut query = db.prepare(&format!(
        "SELECT id, name, profile, title, instruction, repeats, due
         FROM task WHERE {filter} ORDER BY due IS NULL, due, id"
    ))?;
    let rows = query.query_map(p, |r| {
        Ok(Task {
            id: r.get(0)?,
            name: r.get(1)?,
            profile: r.get(2)?,
            title: r.get(3)?,
            instruction: r.get(4)?,
            repeats: r.get(5)?,
            due: r.get(6)?,
        })
    })?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}

// ---- Task times. All in local time, as text that sorts by time. ----------------------------------

fn local(db: &Connection, time: i64) -> Outcome<String> {
    Ok(db.query_row(
        "SELECT strftime('%Y-%m-%d %H:%M', ?1, 'unixepoch', 'localtime')",
        [time],
        |r| r.get(0),
    )?)
}
/// Moves `due` on by whole days until it is after `after` and on a day the rule allows.
fn later(db: &Connection, repeats: &str, due: &str, after: &str) -> Outcome<String> {
    // Whole weeks or days are skipped at once, so a task missed for years takes no longer.
    let step = if repeats == "weekly" { 7 } else { 1 };
    let days: i64 = db.query_row(
        "SELECT CAST(max(0, julianday(substr(?1, 1, 10)) - julianday(substr(?2, 1, 10))) AS INTEGER)",
        [after, due],
        |r| r.get(0),
    )?;
    let mut ahead = days / step * step;
    for _ in 0..10 {
        let (next, weekday): (String, String) = db.query_row(
            "SELECT strftime('%Y-%m-%d %H:%M', ?1, ?2), strftime('%w', ?1, ?2)",
            params![due, format!("+{ahead} days")],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )?;
        let works = repeats != "weekdays" || !matches!(weekday.as_str(), "0" | "6");
        if works && next.as_str() > after {
            return Ok(next);
        }
        ahead += step;
    }
    Err(Refusal::Unavailable)
}
fn first(db: &Connection, repeats: &str, at: &str, time: i64) -> Outcome<String> {
    let today = local(db, time)?;
    let dated = shape(at, "0000-00-00 00:00");
    let full = if dated {
        at.to_owned()
    } else if shape(at, "00:00") {
        format!("{} {at}", &today[..10])
    } else {
        return Err(Refusal::Invalid);
    };
    // SQLite turns 31 February into March and refuses 25:00, so the text must come back unchanged.
    let same: Option<String> = db.query_row(
        "SELECT strftime('%Y-%m-%d %H:%M', ?1, '+0 days')",
        [&full],
        |r| r.get(0),
    )?;
    if same.as_deref() != Some(&full) {
        return Err(Refusal::Invalid);
    }
    if dated && (repeats == "once" || full > today) {
        // A past date is a mistake. A future one starts there, or on the next day the rule allows.
        if full <= today {
            return Err(Refusal::Invalid);
        }
        return if repeats == "weekdays" {
            later(db, repeats, &full, &today)
        } else {
            Ok(full)
        };
    }
    later(db, repeats, &full, &today)
}

// ---- The assistant's side ------------------------------------------------------------------------

pub struct Session {
    space: Workspace,
    name: String,
    profile: String,
    /// The number of this running program and the lock that shows it runs.
    live: Option<(i64, std::fs::File)>,
}

impl Session {
    /// The one way in. `work` runs only when the switch, the permission and the limits allow it,
    /// and is undone when it refuses. Either way the call is counted and recorded. `cost` is what a
    /// call that succeeds uses up besides one of the day's calls.
    fn act<T>(
        &mut self,
        action: &str,
        group: Option<Group>,
        cost: Option<&'static str>,
        work: impl FnOnce(&Connection, i64) -> Outcome<(T, Option<i64>)>,
    ) -> Outcome<T> {
        within(CALL, || self.act_now(action, group, cost, work))
    }
    fn act_now<T>(
        &mut self,
        action: &str,
        group: Option<Group>,
        cost: Option<&'static str>,
        work: impl FnOnce(&Connection, i64) -> Outcome<(T, Option<i64>)>,
    ) -> Outcome<T> {
        let time = (self.space.clock)();
        let day = time / DAY;
        let (name, profile) = (self.name.clone(), self.profile.clone());
        let mut tx = self.space.begin()?;
        tx.execute("DELETE FROM usage WHERE day < ?1", [day - KEEP_DAYS])?;
        let over = |what| counted(&tx, &name, &profile, day, what).map(|(used, most)| used >= most);
        // A loop of refused calls leaves one row a day for each reason, not thousands.
        let mut once = None;
        let kind = match group {
            Some(Group::Pages) => "pages",
            _ => "connect",
        };
        let live = self.live.as_ref().map(|l| l.0);
        // A separate program asks without its number, so there every one of its kind counts as used.
        let here: Option<bool> =
            tx.query_row("SELECT min(stop) FROM live WHERE id = ?1", [live], |r| {
                r.get(0)
            })?;
        tx.execute(
            "UPDATE live SET last = ?1 WHERE id = ?2
             OR (?2 IS NULL AND name = ?3 AND profile = ?4 AND kind = ?5)",
            params![time, live, name, profile, kind],
        )?;
        let refused = if live.is_some() && here != Some(false) {
            once = Some("refused.disconnected".to_owned());
            Some(Refusal::Ended)
        } else if stopped(&tx, &name, &profile)? {
            once = Some("refused.off".to_owned());
            Some(Refusal::Off)
        } else if over("calls")? {
            once = Some("refused.calls".to_owned());
            Some(Refusal::Limit)
        } else if group.map_or(Ok(false), |g| {
            allows(&tx, &name, &profile, g).map(|yes| !yes)
        })? {
            Some(Refusal::NotAllowed)
        } else if let Some(held) = live::held_back(&tx, &name, &profile, action)? {
            Some(held)
        } else if cost.map_or(Ok(false), over)? {
            once = cost.map(|what| format!("refused.{what}"));
            Some(Refusal::Limit)
        } else {
            None
        };
        let result = match refused {
            Some(refusal) => Err(refusal),
            None => {
                let part = tx.savepoint()?;
                let result = work(&part, time);
                if result.is_ok() {
                    part.commit()?;
                } // otherwise dropped, which rolls it back
                result
            }
        };
        count(&tx, &name, &profile, day, "calls")?;
        if let (Some(what), true) = (cost, result.is_ok()) {
            count(&tx, &name, &profile, day, what)?;
        }
        let first = match once {
            Some(reason) => count(&tx, &name, &profile, day, &reason)? == 1,
            None => true,
        };
        if first {
            let (outcome, item) = match &result {
                Ok((_, item)) => ("ok", *item),
                Err(refusal) => (refusal.code(), None),
            };
            note(
                &tx,
                time,
                "assistant",
                &name,
                &profile,
                action,
                outcome,
                item,
            )?;
        }
        tx.commit()?;
        result.map(|(value, _)| value)
    }

    /// Which groups the owner allows now. Asking is not a call.
    pub fn allowed(&self) -> Outcome<Vec<Group>> {
        let mut allowed = Vec::new();
        for group in Group::ALL {
            if allows(&self.space.db, &self.name, &self.profile, group)? {
                allowed.push(group);
            }
        }
        Ok(allowed)
    }
    /// A call that names no known tool, or whose arguments do not fit. Nothing it sent is kept.
    pub fn reject(&mut self) -> Refusal {
        self.act("unknown", None, None, |_, _| {
            Err::<((), _), _>(Refusal::Invalid)
        })
        .err()
        .unwrap_or(Refusal::Invalid)
    }
    pub fn help(&mut self) -> Outcome<()> {
        self.act("help", None, None, |_, _| Ok(((), None)))
    }

    pub fn create(&mut self, kind: &str, heading: &str, text: &str) -> Outcome<Draft> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act(
            "draft.create",
            Some(Group::Drafts),
            Some("drafts"),
            |tx, time| {
                one_of(kind, &KINDS)?;
                let (heading, text) = (title(heading)?, body(text)?);
                let held: i64 = tx.query_row(
                    "SELECT count(*) FROM draft WHERE name = ?1 AND profile = ?2",
                    [&name, &profile],
                    |r| r.get(0),
                )?;
                if held >= MAX_DRAFTS {
                    return Err(Refusal::Full);
                }
                tx.execute(
                    "INSERT INTO draft(name, profile, kind, title, text, updated)
                 VALUES (?1, ?2, ?3, ?4, ?5, ?6)",
                    params![name, profile, kind, heading, text, time],
                )?;
                let id = tx.last_insert_rowid();
                Ok((mine(tx, &name, &profile, id)?, Some(id)))
            },
        )
    }
    pub fn list(&mut self) -> Outcome<Vec<Draft>> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act("draft.list", Some(Group::Drafts), None, |tx, _| {
            let all = read_drafts(tx, "name = ?1 AND profile = ?2", [&name, &profile])?;
            Ok((all, None))
        })
    }
    pub fn read(&mut self, id: i64) -> Outcome<Draft> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act("draft.read", Some(Group::Drafts), None, |tx, _| {
            Ok((mine(tx, &name, &profile, id)?, Some(id)))
        })
    }
    /// Refused when the draft is no longer at `revision`, so two sessions cannot overwrite each other.
    pub fn update(&mut self, id: i64, revision: i64, edit: Edit) -> Outcome<Draft> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act("draft.update", Some(Group::Drafts), None, |tx, time| {
            let old = mine(tx, &name, &profile, id)?;
            if old.revision != revision {
                return Err(Refusal::Changed);
            }
            if edit.kind.is_none() && edit.title.is_none() && edit.text.is_none() {
                return Err(Refusal::Invalid);
            }
            let kind = edit.kind.unwrap_or(&old.kind);
            one_of(kind, &KINDS)?;
            let heading = title(edit.title.unwrap_or(&old.title))?;
            let text = body(edit.text.unwrap_or(&old.text))?;
            tx.execute(
                "UPDATE draft SET kind = ?2, title = ?3, text = ?4, updated = ?5,
                                  revision = revision + 1
                 WHERE id = ?1",
                params![id, kind, heading, text, time],
            )?;
            Ok((mine(tx, &name, &profile, id)?, Some(id)))
        })
    }
    pub fn cancel(&mut self, id: i64) -> Outcome<()> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act("draft.cancel", Some(Group::Drafts), None, |tx, _| {
            mine(tx, &name, &profile, id)?;
            tx.execute("DELETE FROM draft WHERE id = ?1", [id])?;
            Ok(((), Some(id)))
        })
    }

    pub fn due(&mut self) -> Outcome<Vec<Task>> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act("task.due", Some(Group::Tasks), None, |tx, time| {
            let time = local(tx, time)?;
            let filter = "name = ?1 AND profile = ?2 AND due <= ?3";
            Ok((read_tasks(tx, filter, [&name, &profile, &time])?, None))
        })
    }
    /// Finishes a due task and returns its next time. `skipped` moves it on in the same way.
    pub fn done(&mut self, id: i64, outcome: &str) -> Outcome<Option<String>> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        let action = match outcome {
            "done" => "task.done",
            _ => "task.skipped",
        };
        self.act(action, Some(Group::Tasks), None, |tx, time| {
            one_of(outcome, &["done", "skipped"])?;
            let time = local(tx, time)?;
            let filter = "id = ?1 AND name = ?2 AND profile = ?3 AND due <= ?4";
            let task = read_tasks(tx, filter, params![id, name, profile, time])?
                .pop()
                .ok_or(Refusal::NotFound)?;
            let next = match (task.repeats.as_str(), &task.due) {
                ("once", _) | (_, None) => None,
                (repeats, Some(due)) => Some(later(tx, repeats, due, &time)?),
            };
            tx.execute("UPDATE task SET due = ?2 WHERE id = ?1", params![id, next])?;
            Ok((next, Some(id)))
        })
    }

    pub fn destinations(&self) -> &'static [&'static str] {
        self.space.destinations()
    }
    /// Asks the owner to let one revision of a draft go to one destination. Sends nothing.
    /// `event` belongs to the calendar and to nothing else.
    pub fn request(
        &mut self,
        draft: i64,
        revision: i64,
        destination: &str,
        event: Option<Event>,
    ) -> Outcome<Request> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        let group = Some(Group::Requests);
        let real = self.space.real;
        self.act("request.create", group, Some("requests"), |tx, time| {
            open_to(real, destination)?;
            run_out(tx, time)?;
            let d = mine(tx, &name, &profile, draft)?;
            if d.revision != revision {
                return Err(Refusal::Changed);
            }
            if d.text.chars().count() > longest(destination) {
                return Err(Refusal::Invalid);
            }
            let details = match (destination, event) {
                // The service shows the text as HTML, so what looks like it would not show as approved.
                ("calendar", Some(event)) if !d.title.is_empty() && !d.text.contains(['<', '&']) => {
                    event.details(tx)?
                }
                ("calendar", _) | (_, Some(_)) => return Err(Refusal::Invalid),
                _ => "{}".to_owned(),
            };
            let own = "name = ?1 AND profile = ?2 AND state IN ('waiting', 'approved', 'sending', 'unknown')";
            let open = read_requests(tx, own, [&name, &profile])?;
            let same = |r: &Request| {
                (r.draft, r.revision, r.destination.as_str()) == (draft, revision, destination)
            };
            if open.iter().any(same) {
                return Err(Refusal::Already);
            }
            if open.len() as i64 >= MAX_WAITING {
                return Err(Refusal::Full);
            }
            let mut nonce = vec![0; 16];
            getrandom::fill(&mut nonce).map_err(|_| Refusal::Unavailable)?;
            let mut r = Request {
                id: 0,
                name: d.name,
                profile: d.profile,
                draft,
                revision,
                destination: destination.to_owned(),
                details,
                kind: d.kind,
                title: d.title,
                text: d.text,
                nonce,
                digest: Vec::new(),
                state: "waiting".to_owned(),
                since: time,
            };
            r.digest = r.sum();
            tx.execute(
                "INSERT INTO request(name, profile, draft, revision, destination, details, kind,
                                     title, text, nonce, digest, state, since)
                 VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13)",
                params![
                    r.name,
                    r.profile,
                    r.draft,
                    r.revision,
                    r.destination,
                    r.details,
                    r.kind,
                    r.title,
                    r.text,
                    r.nonce,
                    r.digest,
                    r.state,
                    r.since
                ],
            )?;
            r.id = tx.last_insert_rowid();
            let id = r.id;
            Ok((r, Some(id)))
        })
    }
    pub fn requests(&mut self) -> Outcome<Vec<Request>> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act("request.list", Some(Group::Requests), None, |tx, time| {
            run_out(tx, time)?;
            let own = "name = ?1 AND profile = ?2";
            Ok((read_requests(tx, own, [&name, &profile])?, None))
        })
    }
    /// Takes back a request that has not been used yet.
    pub fn withdraw(&mut self, id: i64) -> Outcome<()> {
        let (name, profile) = (self.name.clone(), self.profile.clone());
        self.act("request.cancel", Some(Group::Requests), None, |tx, time| {
            run_out(tx, time)?;
            let own = "id = ?1 AND name = ?2 AND profile = ?3";
            let found = read_requests(tx, own, params![id, name, profile])?
                .pop()
                .ok_or(Refusal::NotFound)?;
            if !["waiting", "approved"].contains(&found.state.as_str()) {
                return Err(Refusal::Changed);
            }
            end(tx, time, "cancelled", "id = ?1", [id])?;
            Ok(((), Some(id)))
        })
    }

    /// Asked by a separate program before each call. How it ended is recorded by `result`.
    pub fn permit(&mut self, tool: &str) -> Outcome<()> {
        let Some((_, action, group, cost)) = TOOLS.into_iter().find(|t| t.0 == tool) else {
            return Err(self.reject());
        };
        self.act(action, Some(group), cost, |_, _| Ok(((), None)))
    }
    /// How a permitted call ended, in one of the fixed words.
    pub fn result(&mut self, outcome: &str) -> Outcome<()> {
        one_of(outcome, &RESULTS)?;
        let time = (self.space.clock)();
        let tx = self.space.begin()?;
        note(
            &tx,
            time,
            "assistant",
            &self.name,
            &self.profile,
            "tool.result",
            outcome,
            None,
        )?;
        Ok(tx.commit()?)
    }
    /// What the owner has picked for this profile.
    pub fn choices(&self, what: &str) -> Outcome<Vec<String>> {
        self.space.choices(&self.profile, what)
    }
}

/// A draft of this assistant and profile. Anyone else's looks the same as one that does not exist.
fn mine(tx: &Connection, name: &str, profile: &str, id: i64) -> Outcome<Draft> {
    read_drafts(
        tx,
        "id = ?1 AND name = ?2 AND profile = ?3",
        params![id, name, profile],
    )?
    .pop()
    .ok_or(Refusal::NotFound)
}
