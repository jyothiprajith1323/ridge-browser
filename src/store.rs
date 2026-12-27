//! Trusted CLI metadata and opt-in, content-free MCP events.
//! Agent requests never choose a database, identifier, path or audit string.
use rusqlite::{params, Connection, OpenFlags, TransactionBehavior};
use serde_json::json;
use std::{fs::OpenOptions, path::Path};

pub mod viewer;

type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
const APP_ID: i64 = 0x52494447; // RIDG
pub const SCHEMA: i64 = 3;
const V1: &str = concat!(
    include_str!("sql/workspace.sql"),
    include_str!("sql/v1_audit.sql")
);
macro_rules! v2_new {
    () => {
        concat!(
            include_str!("sql/audit_v2.sql"),
            include_str!("sql/job.sql"),
            include_str!("sql/delete_v2.sql")
        )
    };
}
macro_rules! v3_new {
    () => {
        concat!(
            include_str!("sql/audit_v3.sql"),
            include_str!("sql/delete_v3.sql")
        )
    };
}
const V2: &str = concat!(include_str!("sql/workspace.sql"), v2_new!());
const V3: &str = concat!(
    include_str!("sql/workspace.sql"),
    include_str!("sql/audit_v3.sql"),
    include_str!("sql/job.sql"),
    include_str!("sql/delete_v3.sql")
);
/// Ordered SQL batches for each upgrade. Each runs inside the caller's transaction.
const STEPS_1_2: [&str; 4] = [
    include_str!("sql/migrate_1_2.sql"),
    v2_new!(),
    include_str!("sql/migrate_1_2_copy.sql"),
    "PRAGMA user_version=2;",
];
const STEPS_2_3: [&str; 4] = [
    include_str!("sql/migrate_2_3.sql"),
    v3_new!(),
    include_str!("sql/migrate_2_3_copy.sql"),
    "PRAGMA user_version=3;",
];
const NOW_MS: &str = "CAST(unixepoch('subsec') * 1000 AS INTEGER)";
pub struct Store {
    db: Connection,
}

#[derive(Clone, Copy)]
pub enum Event {
    Job(State),
    Started,
    Closed,
    Aborted,
    Malformed,
    Rejected,
    Read,
    Create,
    List,
    Cancel,
    Denied,
}
impl Event {
    fn label(self) -> &'static str {
        match self {
            Self::Job(state) => state.event(),
            Self::Started => "session.started",
            Self::Closed => "session.closed",
            Self::Aborted => "session.aborted",
            Self::Malformed => "protocol.invalid",
            Self::Rejected => "protocol.rejected",
            Self::Read => "guide.read",
            Self::Create => "draft.created",
            Self::List => "draft.list",
            Self::Cancel => "draft.cancelled",
            Self::Denied => "tool.denied",
        }
    }
}

pub(crate) fn reserve(path: &Path) -> Result<()> {
    let mut opts = OpenOptions::new();
    opts.create_new(true).write(true);
    #[cfg(unix)]
    {
        use std::os::unix::fs::OpenOptionsExt;
        opts.mode(0o600);
    }
    opts.open(path)?;
    Ok(())
}

pub(crate) fn connect(path: &Path) -> Result<Connection> {
    connect_with(path, |db| {
        db.busy_timeout(std::time::Duration::from_secs(3))
    })
}
/// `patient` says how to wait for other programs. It comes first, because the settings below already
/// read the file.
pub(crate) fn connect_with(
    path: &Path,
    patient: impl FnOnce(&Connection) -> rusqlite::Result<()>,
) -> Result<Connection> {
    if !path.symlink_metadata()?.file_type().is_file() {
        return Err("expected regular file".into());
    }
    let db = Connection::open_with_flags(
        path,
        OpenFlags::SQLITE_OPEN_READ_WRITE | OpenFlags::SQLITE_OPEN_NO_MUTEX,
    )?;
    patient(&db)?;
    db.execute_batch(
        "PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL;",
    )?;
    Ok(db)
}

pub(crate) fn definitions(db: &Connection) -> Result<Vec<String>> {
    let mut statement =
        db.prepare("SELECT sql FROM sqlite_schema WHERE sql IS NOT NULL ORDER BY type, name")?;
    let data = statement
        .query_map([], |row| row.get(0))?
        .collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(data)
}

impl Store {
    fn init(path: &Path) -> Result<()> {
        reserve(path)?;
        let mut db = connect(path)?;
        let tx = db.transaction_with_behavior(TransactionBehavior::Immediate)?;
        tx.execute_batch(V3)?;
        tx.pragma_update(None, "application_id", APP_ID)?;
        tx.pragma_update(None, "user_version", SCHEMA)?;
        tx.commit()?;
        Ok(())
    }
    pub fn create(path: &Path) -> Result<()> {
        Self::init(path)
    }
    pub fn open(path: &Path) -> Result<Self> {
        let db = connect(path)?;
        validate(&db, SCHEMA)?;
        Ok(Self { db })
    }
    /// Fresh random label. Not an identity.
    pub fn session_label(&self) -> Result<String> {
        Ok(self
            .db
            .query_row("SELECT lower(hex(randomblob(16)))", [], |r| r.get(0))?)
    }
    fn backup(&self, destination: &Path) -> Result<()> {
        reserve(destination)?;
        let mut output = connect(destination)?;
        rusqlite::backup::Backup::new(&self.db, &mut output)?.run_to_completion(
            128,
            std::time::Duration::from_millis(10),
            None,
        )?;
        drop(output);
        Self::open(destination)?;
        Ok(())
    }
    fn add(&self, profile: &str, label: &str) -> Result<()> {
        if !matches!(profile, "development" | "research" | "testing")
            || label.trim() != label
            || label.is_empty()
            || label.len() > 80
            || label.chars().any(char::is_control)
        {
            return Err("expected a preview profile and 1-80 byte label without controls or outer whitespace".into());
        }
        self.db.execute(
            "INSERT INTO workspace(profile,label) VALUES (?1,?2)",
            params![profile, label],
        )?;
        Ok(())
    }
    fn print(&self, audit: bool) -> Result<()> {
        let sql = if audit {
            "SELECT seq,created,session,event,job FROM audit ORDER BY seq"
        } else {
            "SELECT id,profile,label FROM workspace ORDER BY id"
        };
        let mut stmt = self.db.prepare(sql)?;
        let mut rows = stmt.query([])?;
        while let Some(r) = rows.next()? {
            let id = r.get::<_, i64>(0)?;
            let value = if audit {
                let mut v = json!({"seq":id,"unix":r.get::<_,i64>(1)?,"session":r.get::<_,String>(2)?,"event":r.get::<_,String>(3)?});
                if let Some(job) = r.get::<_, Option<i64>>(4)? {
                    v["job"] = job.into();
                }
                v
            } else {
                json!({"id":id,"profile":r.get::<_,String>(1)?,"label":r.get::<_,String>(2)?})
            };
            println!("{value}");
        }
        Ok(())
    }
    pub fn begin(self) -> Result<Audit> {
        let session = self.session_label()?;
        let mut audit = Audit {
            store: self,
            session,
        };
        audit.record(Event::Started)?;
        Ok(audit)
    }
}
pub struct Audit {
    store: Store,
    session: String,
}
impl Audit {
    pub fn record(&mut self, event: Event) -> Result<()> {
        let tx = self
            .store
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        append(&tx, &self.session, None, event.label())?;
        tx.commit()?;
        Ok(())
    }
}

/// Insert one content-free event and apply retention. Callers hold the transaction,
/// so a state change and its event commit or roll back together.
fn append(tx: &rusqlite::Transaction, session: &str, job: Option<i64>, event: &str) -> Result<()> {
    tx.execute(
        "INSERT INTO audit(session,event,job) VALUES (?1,?2,?3)",
        params![session, event, job],
    )?;
    // Prune on writes, including after a quiet period. No background service.
    tx.execute("DELETE FROM audit WHERE created < unixepoch()-604800", [])?;
    tx.execute(
        "DELETE FROM audit WHERE seq <= (SELECT max(seq)-10000 FROM audit)",
        [],
    )?;
    Ok(())
}

fn validate(db: &Connection, version: i64) -> Result<()> {
    let app: i64 = db.pragma_query_value(None, "application_id", |r| r.get(0))?;
    if app != APP_ID {
        return Err("foreign database".into());
    }
    let found: i64 = db.pragma_query_value(None, "user_version", |r| r.get(0))?;
    if found > SCHEMA {
        return Err("future schema version".into());
    }
    if found != version {
        return Err(if found < version {
            "older schema: run store DB migrate".into()
        } else {
            "unsupported schema version".into()
        });
    }
    let status: String = db.query_row("PRAGMA quick_check", [], |row| row.get(0))?;
    if status != "ok" {
        return Err("database integrity check failed".into());
    }
    let reference = Connection::open_in_memory()?;
    reference.execute_batch(match version {
        1 => V1,
        2 => V2,
        _ => V3,
    })?;
    if definitions(&reference)? != definitions(db)? {
        return Err("unexpected database schema".into());
    }
    Ok(())
}

fn count(db: &Connection, table: &str) -> Result<i64> {
    Ok(db.query_row(&format!("SELECT count(*) FROM {table}"), [], |r| r.get(0))?)
}

/// Run the upgrade batches from `version` to the next one. `done` counts steps already run across
/// the whole chain, so `fault` can abort at any point for rollback tests.
fn upgrade(db: &Connection, version: i64, done: &mut usize, fault: Option<usize>) -> Result<()> {
    let steps = if version == 1 { STEPS_1_2 } else { STEPS_2_3 };
    for step in steps {
        db.execute_batch(step)?;
        *done += 1;
        if fault == Some(*done) {
            return Err("injected migration failure".into());
        }
    }
    Ok(())
}

/// Migrate step by step to the current schema inside one transaction. Returns the row counts.
fn migrate_checked(db: &mut Connection, fault: Option<usize>) -> Result<(i64, i64)> {
    let tx = db.transaction_with_behavior(TransactionBehavior::Immediate)?;
    let mut version: i64 = tx.pragma_query_value(None, "user_version", |r| r.get(0))?;
    validate(&tx, version)?;
    if version == SCHEMA {
        return Err("already at the current schema".into());
    }
    let (workspaces, events) = (count(&tx, "workspace")?, count(&tx, "audit")?);
    let start = version;
    let jobs = if start >= 2 { count(&tx, "job")? } else { 0 };
    let mut done = 0;
    while version < SCHEMA {
        upgrade(&tx, version, &mut done, fault)?;
        version += 1;
        validate(&tx, version)?;
    }
    let jobs_after = if jobs > 0 || count(&tx, "job")? > 0 {
        count(&tx, "job")?
    } else {
        0
    };
    if count(&tx, "workspace")? != workspaces
        || count(&tx, "audit")? != events
        || jobs_after != jobs
    {
        return Err("row counts changed during migration".into());
    }
    tx.commit()?;
    Ok((workspaces, events))
}

/// Dry run on an in-memory copy, or a real migration after a verified backup to a new file.
pub fn migrate(path: &Path, target: &str) -> Result<()> {
    if target == "--dry-run" {
        let source = Connection::open_with_flags(
            path,
            OpenFlags::SQLITE_OPEN_READ_ONLY | OpenFlags::SQLITE_OPEN_NO_MUTEX,
        )?;
        let found: i64 = source.pragma_query_value(None, "user_version", |r| r.get(0))?;
        validate(&source, found)?;
        let mut copy = Connection::open_in_memory()?;
        rusqlite::backup::Backup::new(&source, &mut copy)?.run_to_completion(
            128,
            std::time::Duration::from_millis(1),
            None,
        )?;
        let (w, e) = migrate_checked(&mut copy, None)?;
        println!("Dry run OK: {w} workspaces and {e} events would move to schema 3. Nothing was changed.");
        return Ok(());
    }
    let mut db = connect(path)?;
    let found: i64 = db.pragma_query_value(None, "user_version", |r| r.get(0))?;
    validate(&db, found)?;
    if found == SCHEMA {
        return Err("already at the current schema".into());
    }
    let backup = Path::new(target);
    reserve(backup)?;
    let mut output = connect(backup)?;
    rusqlite::backup::Backup::new(&db, &mut output)?.run_to_completion(
        128,
        std::time::Duration::from_millis(10),
        None,
    )?;
    validate(&output, found)?;
    drop(output);
    let (w, e) = migrate_checked(&mut db, None)?;
    println!(
        "Migrated to schema 3: {w} workspaces and {e} events. Backup verified at the given path."
    );
    Ok(())
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum State {
    Queued,
    AwaitingApproval,
    Running,
    Interrupted,
    Cancelled,
    Failed,
    Completed,
}
impl State {
    pub fn label(self) -> &'static str {
        match self {
            Self::Queued => "queued",
            Self::AwaitingApproval => "awaiting_approval",
            Self::Running => "running",
            Self::Interrupted => "interrupted",
            Self::Cancelled => "cancelled",
            Self::Failed => "failed",
            Self::Completed => "completed",
        }
    }
    fn event(self) -> &'static str {
        match self {
            Self::Queued => "job.created",
            Self::AwaitingApproval => "job.awaiting_approval",
            Self::Running => "job.running",
            Self::Interrupted => "job.interrupted",
            Self::Cancelled => "job.cancelled",
            Self::Failed => "job.failed",
            Self::Completed => "job.completed",
        }
    }
    fn parse(label: &str) -> Option<Self> {
        [
            Self::Queued,
            Self::AwaitingApproval,
            Self::Running,
            Self::Interrupted,
            Self::Cancelled,
            Self::Failed,
            Self::Completed,
        ]
        .into_iter()
        .find(|s| s.label() == label)
    }
    pub fn is_terminal(self) -> bool {
        matches!(self, Self::Cancelled | Self::Failed | Self::Completed)
    }
    /// The only legal edges. The schema trigger enforces the same table.
    pub fn allows(self, to: State) -> bool {
        use State::*;
        matches!(
            (self, to),
            (Queued, Running)
                | (Queued, Cancelled)
                | (Running, AwaitingApproval)
                | (Running, Completed)
                | (Running, Failed)
                | (Running, Cancelled)
                | (Running, Interrupted)
                | (AwaitingApproval, Running)
                | (AwaitingApproval, Cancelled)
                | (AwaitingApproval, Failed)
                | (AwaitingApproval, Interrupted)
                | (Interrupted, AwaitingApproval)
                | (Interrupted, Cancelled)
                | (Interrupted, Failed)
        )
    }
}

#[derive(Debug, PartialEq, Eq)]
pub enum JobError {
    /// No such job.
    Missing,
    /// The edge is not in the lifecycle table.
    Illegal,
    /// Wrong owner, fence or revision, or the lease lapsed. The caller lost authority.
    Stale,
    /// Another live owner holds the lease.
    Owned,
    /// A lapsed lease is waiting for reconciliation.
    NeedsReconcile,
    Db(String),
}
impl std::fmt::Display for JobError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(match self {
            Self::Missing => "no such job",
            Self::Illegal => "illegal job transition",
            Self::Stale => "stale job authority",
            Self::Owned => "job is owned by a live worker",
            Self::NeedsReconcile => "job lease lapsed: run reconcile first",
            Self::Db(m) => m,
        })
    }
}
impl std::error::Error for JobError {}
impl From<rusqlite::Error> for JobError {
    fn from(e: rusqlite::Error) -> Self {
        Self::Db(e.to_string())
    }
}
type JobResult<T> = std::result::Result<T, JobError>;

/// Worker authority. Valid only while owner, fence, revision and an unexpired lease all match.
/// Hold it in memory. Never print or store the owner.
#[derive(Debug, Clone)]
pub struct Lease {
    pub job: i64,
    owner: String,
    pub fence: i64,
    pub revision: i64,
}
impl Lease {
    /// SHA-256 of the owner token. Lets a reviewer bind to this claim without learning the token.
    pub fn owner_digest(&self) -> [u8; 32] {
        owner_digest(&self.owner)
    }
    /// Follow the revision after a transition the reviewer made on this job's behalf.
    #[cfg_attr(not(target_os = "linux"), allow(dead_code))] // only the Linux reviewer calls this
    pub(crate) fn adopt_revision(&mut self, revision: i64) {
        self.revision = revision;
    }
}
/// LEGACY v0.4 simulations. Nothing here involves a human, an authenticated peer or a binding.
/// The reviewed path (`crate::review`) never touches this module.
pub mod legacy {
    /// Stands for a simulated in-process decision. Not persisted, not serializable, not a review.
    pub struct Grant(());
    impl Grant {
        pub fn synthetic() -> Self {
            Self(())
        }
    }
}
pub use legacy::Grant;

/// What the reviewer can see about a job. The owner appears only as a digest.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Snapshot {
    pub state: State,
    pub fence: i64,
    pub revision: i64,
    pub owner: Option<[u8; 32]>,
    pub lease_live: bool,
}

pub fn owner_digest(owner: &str) -> [u8; 32] {
    use sha2::{Digest, Sha256};
    Sha256::digest(owner.as_bytes()).into()
}
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct JobRow {
    pub id: i64,
    pub state: State,
    pub revision: i64,
    pub fence: i64,
    pub lease_ms: Option<i64>,
}

impl Store {
    fn job_event(tx: &rusqlite::Transaction, session: &str, job: i64, state: State) -> Result<()> {
        append(tx, session, Some(job), state.event())
    }
    fn wrap<T>(r: Result<T>) -> JobResult<T> {
        r.map_err(|e| match e.downcast::<rusqlite::Error>() {
            Ok(db) => JobError::from(*db),
            Err(other) => JobError::Db(other.to_string()),
        })
    }
    pub fn create_job(&mut self, session: &str) -> JobResult<i64> {
        Self::wrap((|| {
            let tx = self
                .db
                .transaction_with_behavior(TransactionBehavior::Immediate)?;
            tx.execute(
                "INSERT INTO job(kind,state) VALUES ('synthetic','queued')",
                [],
            )?;
            let id = tx.last_insert_rowid();
            Self::job_event(&tx, session, id, State::Queued)?;
            tx.commit()?;
            Ok(id)
        })())
    }
    /// Take ownership. Queued becomes running. Interrupted becomes awaiting_approval,
    /// so a retry needs fresh review. A live or lapsed-but-unreconciled owner blocks the claim.
    fn claim_inner(&mut self, session: &str, id: i64, lease_ms: i64) -> JobResult<Lease> {
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let (state, revision, fence, live): (String, i64, i64, bool) = tx
            .query_row(
                &format!("SELECT state,revision,fence,coalesce(lease_ms > {NOW_MS}, 0) FROM job WHERE id=?1"),
                [id],
                |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?)),
            )
            .map_err(|e| match e {
                rusqlite::Error::QueryReturnedNoRows => JobError::Missing,
                other => other.into(),
            })?;
        let to = match State::parse(&state) {
            Some(State::Queued) => State::Running,
            Some(State::Interrupted) => State::AwaitingApproval,
            Some(State::Running | State::AwaitingApproval) if live => return Err(JobError::Owned),
            Some(State::Running | State::AwaitingApproval) => return Err(JobError::NeedsReconcile),
            _ => return Err(JobError::Illegal),
        };
        let owner: String = tx.query_row("SELECT lower(hex(randomblob(16)))", [], |r| r.get(0))?;
        tx.execute(
            &format!("UPDATE job SET state=?1, owner=?2, fence=fence+1, revision=revision+1, lease_ms={NOW_MS}+?3, updated=unixepoch() WHERE id=?4 AND revision=?5"),
            params![to.label(), owner, lease_ms, id, revision],
        )?;
        Self::wrap(Self::job_event(&tx, session, id, to))?;
        tx.commit()?;
        Ok(Lease {
            job: id,
            owner,
            fence: fence + 1,
            revision: revision + 1,
        })
    }
    /// Move a held job. Fails with Stale if anything about the caller's authority changed.
    fn step_inner(
        &mut self,
        session: &str,
        lease: &Lease,
        to: State,
        extend_ms: Option<i64>,
    ) -> JobResult<Lease> {
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let current: Option<String> = tx
            .query_row(
                &format!("SELECT state FROM job WHERE id=?1 AND owner=?2 AND fence=?3 AND revision=?4 AND lease_ms > {NOW_MS}"),
                params![lease.job, lease.owner, lease.fence, lease.revision],
                |r| r.get(0),
            )
            .ok();
        let Some(from) = current.as_deref().and_then(State::parse) else {
            let exists: bool =
                tx.query_row("SELECT count(*) FROM job WHERE id=?1", [lease.job], |r| {
                    Ok(r.get::<_, i64>(0)? > 0)
                })?;
            return Err(if exists {
                JobError::Stale
            } else {
                JobError::Missing
            });
        };
        let held = matches!(to, State::Running | State::AwaitingApproval);
        if from != to && !from.allows(to) || from == to && extend_ms.is_none() {
            return Err(JobError::Illegal);
        }
        let ms = extend_ms.unwrap_or(0);
        tx.execute(
            &format!("UPDATE job SET state=?1, revision=revision+1, owner=CASE WHEN ?2 THEN owner END, lease_ms=CASE WHEN ?2 THEN {NOW_MS}+?3 END, updated=unixepoch() WHERE id=?4"),
            params![to.label(), held, ms, lease.job],
        )?;
        if from != to {
            Self::wrap(Self::job_event(&tx, session, lease.job, to))?;
        }
        tx.commit()?;
        Ok(Lease {
            revision: lease.revision + 1,
            ..lease.clone()
        })
    }
    /// Best-effort, content-free record of a refused attempt. A failed audit write never
    /// changes the refusal the caller sees. Volume is bounded by the audit retention caps.
    fn refused(&mut self, session: &str, id: i64, err: &JobError) {
        let event = match err {
            JobError::Stale => "job.stale",
            JobError::Illegal | JobError::Owned | JobError::NeedsReconcile => "job.refused",
            _ => return,
        };
        let _ = self.note(session, Some(id), event);
    }
    fn audited<T>(&mut self, session: &str, id: i64, result: JobResult<T>) -> JobResult<T> {
        if let Err(e) = &result {
            self.refused(session, id, e);
        }
        result
    }
    pub fn claim(&mut self, session: &str, id: i64, lease_ms: i64) -> JobResult<Lease> {
        let r = self.claim_inner(session, id, lease_ms);
        self.audited(session, id, r)
    }
    pub fn claim_awaiting(&mut self, session: &str, id: i64, lease_ms: i64) -> JobResult<Lease> {
        let r = self.claim_awaiting_inner(session, id, lease_ms);
        self.audited(session, id, r)
    }
    pub fn cancel(&mut self, session: &str, id: i64) -> JobResult<()> {
        let r = self.cancel_inner(session, id);
        self.audited(session, id, r)
    }
    fn step(
        &mut self,
        session: &str,
        lease: &Lease,
        to: State,
        extend_ms: Option<i64>,
    ) -> JobResult<Lease> {
        let r = self.step_inner(session, lease, to, extend_ms);
        self.audited(session, lease.job, r)
    }

    /// Reviewed claim. The job never commits a running state: queued goes through running to
    /// awaiting_approval inside one transaction, and interrupted lands there directly. Only
    /// `approve_resume` can move it on.
    fn claim_awaiting_inner(&mut self, session: &str, id: i64, lease_ms: i64) -> JobResult<Lease> {
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let (state, revision, fence, live): (String, i64, i64, bool) = tx
            .query_row(
                &format!("SELECT state,revision,fence,coalesce(lease_ms > {NOW_MS}, 0) FROM job WHERE id=?1"),
                [id],
                |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?)),
            )
            .map_err(|e| match e {
                rusqlite::Error::QueryReturnedNoRows => JobError::Missing,
                other => other.into(),
            })?;
        let hops = match State::parse(&state) {
            Some(State::Queued) => 2,
            Some(State::Interrupted) => 1,
            Some(State::Running | State::AwaitingApproval) if live => return Err(JobError::Owned),
            Some(State::Running | State::AwaitingApproval) => return Err(JobError::NeedsReconcile),
            _ => return Err(JobError::Illegal),
        };
        let owner: String = tx.query_row("SELECT lower(hex(randomblob(16)))", [], |r| r.get(0))?;
        let mut revision_now = revision;
        if hops == 2 {
            tx.execute(
                &format!("UPDATE job SET state='running', owner=?1, fence=fence+1, revision=revision+1, lease_ms={NOW_MS}+?2, updated=unixepoch() WHERE id=?3 AND revision=?4"),
                params![owner, lease_ms, id, revision],
            )?;
            revision_now += 1;
        }
        let from_interrupted = hops == 1;
        tx.execute(
            &format!("UPDATE job SET state='awaiting_approval', owner=?1, fence=CASE WHEN ?5 THEN fence+1 ELSE fence END, revision=revision+1, lease_ms={NOW_MS}+?2, updated=unixepoch() WHERE id=?3 AND revision=?4"),
            params![owner, lease_ms, id, revision_now, from_interrupted],
        )?;
        Self::wrap(Self::job_event(&tx, session, id, State::AwaitingApproval))?;
        tx.commit()?;
        Ok(Lease {
            job: id,
            owner,
            fence: fence + 1,
            revision: revision_now + 1,
        })
    }
    /// Read-only view for the reviewer. Never exposes the owner token.
    pub fn snapshot(&self, id: i64) -> JobResult<Snapshot> {
        let (state, fence, revision, owner, live): (String, i64, i64, Option<String>, bool) = self
            .db
            .query_row(
                &format!("SELECT state,fence,revision,owner,coalesce(lease_ms > {NOW_MS}, 0) FROM job WHERE id=?1"),
                [id],
                |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?)),
            )
            .map_err(|e| match e {
                rusqlite::Error::QueryReturnedNoRows => JobError::Missing,
                other => other.into(),
            })?;
        Ok(Snapshot {
            state: State::parse(&state).unwrap_or(State::Failed),
            fence,
            revision,
            owner: owner.as_deref().map(owner_digest),
            lease_live: live,
        })
    }
    /// The only reviewed route into running. One immediate transaction revalidates state, owner
    /// digest, fence, revision and a live lease, then moves the job and records both events.
    /// Any mismatch is `Stale` and changes nothing. Returns the new revision.
    #[cfg_attr(not(target_os = "linux"), allow(dead_code))] // only the Linux reviewer calls this
    pub(crate) fn approve_resume(
        &mut self,
        session: &str,
        id: i64,
        fence: i64,
        revision: i64,
        owner: [u8; 32],
    ) -> JobResult<i64> {
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let row: Option<(String, i64, i64, Option<String>, bool)> = tx
            .query_row(
                &format!("SELECT state,fence,revision,owner,coalesce(lease_ms > {NOW_MS}, 0) FROM job WHERE id=?1"),
                [id],
                |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?, r.get(4)?)),
            )
            .ok();
        let Some((state, f, r, current, live)) = row else {
            return Err(JobError::Missing);
        };
        let valid = state == State::AwaitingApproval.label()
            && f == fence
            && r == revision
            && live
            && current.as_deref().map(owner_digest) == Some(owner);
        if !valid {
            return Err(JobError::Stale);
        }
        tx.execute(
            "UPDATE job SET state='running', revision=revision+1, updated=unixepoch() WHERE id=?1 AND revision=?2",
            params![id, revision],
        )?;
        Self::wrap(append(&tx, session, Some(id), State::Running.event()))?;
        Self::wrap(append(&tx, session, Some(id), "review.approved"))?;
        tx.commit()?;
        Ok(revision + 1)
    }
    /// Record one fixed, content-free event. Callers pass only constant labels.
    pub(crate) fn note(
        &mut self,
        session: &str,
        id: Option<i64>,
        event: &'static str,
    ) -> JobResult<()> {
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        Self::wrap(append(&tx, session, id, event))?;
        tx.commit()?;
        Ok(())
    }
    pub fn heartbeat(&mut self, session: &str, lease: &Lease, lease_ms: i64) -> JobResult<Lease> {
        let state = self.job(lease.job)?.state;
        self.step(session, lease, state, Some(lease_ms))
    }
    pub fn await_approval(
        &mut self,
        session: &str,
        lease: &Lease,
        lease_ms: i64,
    ) -> JobResult<Lease> {
        self.step(session, lease, State::AwaitingApproval, Some(lease_ms))
    }
    /// LEGACY simulation: resume with a fake in-process grant. The reviewed path uses
    /// `approve_resume` through `crate::review` instead. Approvals are never stored.
    pub fn legacy_resume(
        &mut self,
        session: &str,
        lease: &Lease,
        _grant: Grant,
        lease_ms: i64,
    ) -> JobResult<Lease> {
        self.step(session, lease, State::Running, Some(lease_ms))
    }
    pub fn finish(&mut self, session: &str, lease: &Lease, to: State) -> JobResult<()> {
        if !matches!(to, State::Completed | State::Failed | State::Interrupted) {
            return Err(JobError::Illegal);
        }
        self.step(session, lease, to, None).map(|_| ())
    }
    /// Trusted local cancellation. Voids any worker lease by advancing the fence.
    fn cancel_inner(&mut self, session: &str, id: i64) -> JobResult<()> {
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let state: String = tx
            .query_row("SELECT state FROM job WHERE id=?1", [id], |r| r.get(0))
            .map_err(|_| JobError::Missing)?;
        if !State::parse(&state).is_some_and(|s| s.allows(State::Cancelled)) {
            return Err(JobError::Illegal);
        }
        tx.execute(
            "UPDATE job SET state='cancelled', owner=NULL, lease_ms=NULL, fence=fence+1, revision=revision+1, updated=unixepoch() WHERE id=?1",
            [id],
        )?;
        Self::wrap(Self::job_event(&tx, session, id, State::Cancelled))?;
        tx.commit()?;
        Ok(())
    }
    /// Interrupt jobs whose lease lapsed. Live leases are never touched. Safe to repeat.
    /// Approval authority is not stored, so none survives. Nothing is retried.
    pub fn reconcile(&mut self, session: &str) -> JobResult<usize> {
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let ids: Vec<i64> = {
            let mut q = tx.prepare(&format!(
                "SELECT id FROM job WHERE state IN ('running','awaiting_approval') AND lease_ms <= {NOW_MS} ORDER BY id"
            ))?;
            let rows = q.query_map([], |r| r.get(0))?;
            rows.collect::<rusqlite::Result<_>>()?
        };
        for id in &ids {
            tx.execute(
                "UPDATE job SET state='interrupted', owner=NULL, lease_ms=NULL, fence=fence+1, revision=revision+1, updated=unixepoch() WHERE id=?1",
                [id],
            )?;
            Self::wrap(Self::job_event(&tx, session, *id, State::Interrupted))?;
        }
        tx.commit()?;
        Ok(ids.len())
    }
    /// Delete final jobs not updated for at least `days` days. Queued, running, awaiting and
    /// interrupted jobs are never touched, so nothing live or recoverable is lost. The database
    /// trigger independently refuses anything younger than a day. Identifiers are never reused:
    /// AUTOINCREMENT keeps the high-water mark. Audit rows are separate and follow their own
    /// seven-day and row-count retention. Safe to repeat.
    pub fn prune(&mut self, session: &str, days: i64) -> JobResult<usize> {
        if !(1..=3650).contains(&days) {
            return Err(JobError::Illegal);
        }
        let tx = self
            .db
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let ids: Vec<i64> = {
            let mut q = tx.prepare(
                "SELECT id FROM job WHERE state IN ('cancelled','failed','completed') AND updated <= unixepoch() - ?1 * 86400 ORDER BY id",
            )?;
            let rows = q.query_map([days], |r| r.get(0))?;
            rows.collect::<rusqlite::Result<_>>()?
        };
        for id in &ids {
            tx.execute("DELETE FROM job WHERE id=?1", [id])?;
            Self::wrap(append(&tx, session, Some(*id), "job.pruned"))?;
        }
        tx.commit()?;
        Ok(ids.len())
    }
    pub fn job(&self, id: i64) -> JobResult<JobRow> {
        self.jobs(Some(id))?.pop().ok_or(JobError::Missing)
    }
    pub fn jobs(&self, id: Option<i64>) -> JobResult<Vec<JobRow>> {
        let mut q = self.db.prepare(&format!(
            "SELECT id,state,revision,fence,CASE WHEN lease_ms IS NULL THEN NULL ELSE MAX(lease_ms - {NOW_MS}, 0) END FROM job WHERE (?1 IS NULL OR id=?1) ORDER BY id"
        ))?;
        let rows = q.query_map([id], |r| {
            Ok(JobRow {
                id: r.get(0)?,
                state: State::parse(&r.get::<_, String>(1)?).unwrap_or(State::Failed),
                revision: r.get(2)?,
                fence: r.get(3)?,
                lease_ms: r.get(4)?,
            })
        })?;
        Ok(rows.collect::<rusqlite::Result<_>>()?)
    }
}

pub fn run(path: &Path, args: &[String]) -> Result<()> {
    match args {
        [cmd] if cmd == "init" => Store::init(path),
        [cmd, target] if cmd == "migrate" => migrate(path, target),
        [cmd] if cmd == "check" => {
            Store::open(path)?;
            println!("Ridge schema {SCHEMA} OK");
            Ok(())
        }
        [cmd] if cmd == "list" || cmd == "audit" => Store::open(path)?.print(cmd == "audit"),
        [cmd, profile, label] if cmd == "add" => Store::open(path)?.add(profile, label),
        [cmd, dst] if cmd == "backup" || cmd == "restore" => Store::open(path)?.backup(Path::new(dst)),
        _ => Err("expected init, check, migrate --dry-run|NEW_BACKUP, add PROFILE LABEL, list, audit, backup NEW_FILE or restore NEW_FILE".into()),
    }
}

fn number(text: &str, low: i64, high: i64) -> Result<i64> {
    match text.parse::<i64>() {
        Ok(n) if (low..=high).contains(&n) && text.chars().all(|c| c.is_ascii_digit()) => Ok(n),
        _ => Err("number out of range".into()),
    }
}

fn show(row: &JobRow) -> serde_json::Value {
    json!({"id":row.id,"state":row.state.label(),"revision":row.revision,"fence":row.fence,"lease_remaining_ms":row.lease_ms})
}

/// Trusted local job commands. Agents have no route to these. Output never includes owner tokens.
pub fn run_job(path: &Path, args: &[String]) -> Result<()> {
    let mut store = Store::open(path)?;
    let session = store.session_label()?;
    match args {
        [cmd] if cmd == "new" => println!("{}", store.create_job(&session)?),
        [cmd] if cmd == "status" => store.jobs(None)?.iter().for_each(|r| println!("{}", show(r))),
        [cmd, id] if cmd == "status" => println!("{}", show(&store.job(number(id, 1, i64::MAX)?)?)),
        [cmd, id] if cmd == "cancel" => {
            store.cancel(&session, number(id, 1, i64::MAX)?)?;
            println!("cancelled");
        }
        [cmd] if cmd == "reconcile" => println!("reconciled {}", store.reconcile(&session)?),
        [cmd, days] if cmd == "prune" => {
            println!("pruned {}", store.prune(&session, number(days, 1, 3650)?)?)
        }
        [cmd] if cmd == "demo" => demo(&mut store, &session)?,
        [cmd, id, rest @ ..] if cmd == "run" => {
            eprintln!("LEGACY SIMULATION: this worker needs no review. Use `ridge review` for review.");
            let (mut lease_s, mut hold) = (30, false);
            let mut it = rest.iter();
            while let Some(flag) = it.next() {
                match flag.as_str() {
                    "--await-approval" => hold = true,
                    "--lease" => lease_s = number(it.next().ok_or("missing lease")?, 1, 3600)?,
                    _ => return Err("expected --lease SECONDS or --await-approval".into()),
                }
            }
            worker(store, &session, number(id, 1, i64::MAX)?, lease_s * 1000, hold)?
        }
        _ => return Err("expected new, status [ID], cancel ID, reconcile, prune DAYS, demo or run ID [--lease SECONDS] [--await-approval]".into()),
    }
    Ok(())
}

/// Synthetic worker. Prints one handshake line, then reads commands on stdin:
/// `complete`, `fail`, or end of input (clean release as interrupted). It renews its
/// lease at a quarter of the lease time and stops without writing if it loses authority.
fn worker(mut store: Store, session: &str, id: i64, lease_ms: i64, hold: bool) -> Result<()> {
    use std::io::{BufRead, Write};
    let mut lease = store.claim(session, id, lease_ms)?;
    if hold && store.job(id)?.state == State::Running {
        lease = store.await_approval(session, &lease, lease_ms)?;
    }
    println!("ready {} {}", id, store.job(id)?.state.label());
    std::io::stdout().flush()?;
    let (tx, rx) = std::sync::mpsc::channel();
    std::thread::spawn(move || {
        for line in std::io::stdin().lock().lines() {
            if tx.send(line.unwrap_or_default()).is_err() {
                return;
            }
        }
    });
    // Renew on a fixed schedule from the last renewal. Waiting a full tick after each message or
    // after each renewal finished let input lines, or slow renewals, push the next renewal back.
    let tick = std::time::Duration::from_millis((lease_ms / 4).max(100) as u64);
    let mut renewed = std::time::Instant::now();
    loop {
        let wait = tick.saturating_sub(renewed.elapsed());
        match rx.recv_timeout(wait) {
            Ok(cmd) if cmd == "complete" || cmd == "fail" => {
                let to = if cmd == "complete" {
                    State::Completed
                } else {
                    State::Failed
                };
                store.finish(session, &lease, to)?;
                println!("{}", to.label());
                return Ok(());
            }
            Ok(_) => {}
            Err(std::sync::mpsc::RecvTimeoutError::Timeout) => {
                let started = std::time::Instant::now();
                let since = started.duration_since(renewed);
                lease = match store.heartbeat(session, &lease, lease_ms) {
                    Ok(next) => next,
                    Err(e) => {
                        // Timings only, so a failure on a slow machine can be told from a bug.
                        eprintln!(
                            "Authority lost: {e} (renewal started {} ms after the last, took {} ms, lease {lease_ms} ms)",
                            since.as_millis(),
                            started.elapsed().as_millis()
                        );
                        std::process::exit(3)
                    }
                };
                renewed = started;
            }
            Err(_) => {
                store.finish(session, &lease, State::Interrupted)?;
                println!("interrupted");
                return Ok(());
            }
        }
    }
}

fn demo(store: &mut Store, session: &str) -> Result<()> {
    use crate::{Broker, Resource::PublicGuide, Role::Editor};
    println!(
        "LEGACY SIMULATION: no human review, no authenticated peer. Use `ridge review` for review."
    );
    let id = store.create_job(session)?;
    let lease = store.claim(session, id, 30_000)?;
    let lease = store.await_approval(session, &lease, 30_000)?;
    println!("job {id}: {}", store.job(id)?.state.label());
    let (broker, reviewer) = Broker::new();
    let agent = broker.session(Editor);
    agent.read(PublicGuide).map_err(|_| "read refused")?;
    let op = agent
        .propose("Synthetic job step")
        .map_err(|_| "proposal refused")?;
    reviewer.decide(&op, true).map_err(|_| "decision refused")?;
    agent.execute(&op).map_err(|_| "execution refused")?;
    let lease = store.legacy_resume(session, &lease, Grant::synthetic(), 30_000)?;
    println!("job {id}: {}", store.job(id)?.state.label());
    store.finish(session, &lease, State::Completed)?;
    println!("job {id}: {}", store.job(id)?.state.label());
    assert_eq!(
        store.finish(session, &lease, State::Completed),
        Err(JobError::Stale)
    );
    println!("Stale completion rejected. Approval was in memory only and is gone.");
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::atomic::{AtomicUsize, Ordering};
    static N: AtomicUsize = AtomicUsize::new(0);

    fn file(schema: &str, version: i64) -> std::path::PathBuf {
        let path = std::env::temp_dir().join(format!(
            "ridge-unit-{}-{}.db",
            std::process::id(),
            N.fetch_add(1, Ordering::Relaxed)
        ));
        let db = Connection::open(&path).unwrap();
        db.execute_batch(schema).unwrap();
        db.execute_batch(
            "INSERT INTO workspace(profile,label) VALUES ('testing','One');
             INSERT INTO audit(session,event) VALUES ('00000000000000000000000000000001','session.started');
             INSERT INTO audit(session,event) VALUES ('00000000000000000000000000000001','session.closed');",
        )
        .unwrap();
        if version >= 2 {
            db.execute_batch("INSERT INTO job(kind,state) VALUES ('synthetic','queued');")
                .unwrap();
        }
        db.pragma_update(None, "user_version", version).unwrap();
        db.pragma_update(None, "application_id", APP_ID).unwrap();
        path
    }

    /// An injected failure after every step of the chain rolls back to the starting schema.
    fn rollback_at_every_step(schema: &str, version: i64, steps: usize) {
        for fault in 1..=steps {
            let path = file(schema, version);
            let mut db = connect(&path).unwrap();
            let err = migrate_checked(&mut db, Some(fault)).unwrap_err();
            assert!(err.to_string().contains("injected"), "{err}");
            drop(db);
            // A fresh connection sees the untouched original database.
            let db = connect(&path).unwrap();
            validate(&db, version).unwrap();
            assert_eq!(count(&db, "workspace").unwrap(), 1);
            assert_eq!(count(&db, "audit").unwrap(), 2);
            db.execute(
                "INSERT INTO workspace(profile,label) VALUES ('testing','Two')",
                [],
            )
            .unwrap();
            drop(db);
            // And a later clean migration succeeds.
            let mut db = connect(&path).unwrap();
            assert_eq!(migrate_checked(&mut db, None).unwrap(), (2, 2));
            validate(&db, SCHEMA).unwrap();
            drop(db); // Windows cannot delete an open file.
            std::fs::remove_file(path).unwrap();
        }
    }

    #[test]
    fn injected_failure_at_every_step_rolls_back_from_schema_one() {
        rollback_at_every_step(V1, 1, 8);
    }

    #[test]
    fn injected_failure_at_every_step_rolls_back_from_schema_two() {
        rollback_at_every_step(V2, 2, 4);
    }

    #[test]
    fn lifecycle_table_is_closed() {
        use State::*;
        let all = [
            Queued,
            AwaitingApproval,
            Running,
            Interrupted,
            Cancelled,
            Failed,
            Completed,
        ];
        for from in all {
            if from.is_terminal() {
                assert!(all.iter().all(|to| !from.allows(*to)));
            }
            assert!(!from.allows(from));
            assert_eq!(State::parse(from.label()), Some(from));
        }
        // Retry needs fresh review: interrupted never goes straight back to running.
        assert!(!Interrupted.allows(Running) && !Interrupted.allows(Queued));
    }
}
