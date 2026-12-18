//! Trusted CLI metadata and opt-in, content-free MCP events.
//! Agent requests never choose a database, identifier, path or audit string.
use rusqlite::{params, Connection, OpenFlags, TransactionBehavior};
use serde_json::json;
use std::{fs::OpenOptions, path::Path};

type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
const APP_ID: i64 = 0x52494447; // RIDG
const SCHEMA: i64 = 1;
pub struct Store {
    db: Connection,
}

#[derive(Clone, Copy)]
pub enum Event {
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

fn reserve(path: &Path) -> Result<()> {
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

fn connect(path: &Path) -> Result<Connection> {
    if !path.symlink_metadata()?.file_type().is_file() {
        return Err("expected regular file".into());
    }
    let db = Connection::open_with_flags(
        path,
        OpenFlags::SQLITE_OPEN_READ_WRITE | OpenFlags::SQLITE_OPEN_NO_MUTEX,
    )?;
    db.busy_timeout(std::time::Duration::from_secs(3))?;
    db.execute_batch(
        "PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL;",
    )?;
    Ok(db)
}

fn definitions(db: &Connection) -> Result<Vec<String>> {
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
        tx.execute_batch(include_str!("schema.sql"))?;
        tx.pragma_update(None, "application_id", APP_ID)?;
        tx.pragma_update(None, "user_version", SCHEMA)?;
        tx.commit()?;
        Ok(())
    }
    pub fn open(path: &Path) -> Result<Self> {
        let db = connect(path)?;
        for (name, value) in [("application_id", APP_ID), ("user_version", SCHEMA)] {
            if db.pragma_query_value(None, name, |row| row.get::<_, i64>(0))? != value {
                return Err("wrong database or unsupported schema".into());
            }
        }
        let store = Self { db };
        store.check()?;
        Ok(store)
    }
    fn check(&self) -> Result<()> {
        let status: String = self
            .db
            .query_row("PRAGMA quick_check", [], |row| row.get(0))?;
        if status != "ok" {
            return Err("database integrity check failed".into());
        }
        let reference = Connection::open_in_memory()?;
        reference.execute_batch(include_str!("schema.sql"))?;
        if definitions(&reference)? != definitions(&self.db)? {
            return Err("unexpected database schema".into());
        }
        Ok(())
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
            "SELECT seq,created,session,event FROM audit ORDER BY seq"
        } else {
            "SELECT id,profile,label FROM workspace ORDER BY id"
        };
        let mut stmt = self.db.prepare(sql)?;
        let mut rows = stmt.query([])?;
        while let Some(r) = rows.next()? {
            let id = r.get::<_, i64>(0)?;
            let value = if audit {
                json!({"seq":id,"unix":r.get::<_,i64>(1)?,"session":r.get::<_,String>(2)?,"event":r.get::<_,String>(3)?})
            } else {
                json!({"id":id,"profile":r.get::<_,String>(1)?,"label":r.get::<_,String>(2)?})
            };
            println!("{value}");
        }
        Ok(())
    }
    pub fn begin(self) -> Result<Audit> {
        let session = self
            .db
            .query_row("SELECT lower(hex(randomblob(16)))", [], |r| r.get(0))?;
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
        tx.execute(
            "INSERT INTO audit(session,event) VALUES (?1,?2)",
            params![self.session, event.label()],
        )?;
        // Prune on writes, including after a quiet period. No background service.
        tx.execute("DELETE FROM audit WHERE created < unixepoch()-604800", [])?;
        tx.execute(
            "DELETE FROM audit WHERE seq <= (SELECT max(seq)-10000 FROM audit)",
            [],
        )?;
        tx.commit()?;
        Ok(())
    }
}
pub fn run(path: &Path, args: &[String]) -> Result<()> {
    match args {
        [cmd] if cmd == "init" => Store::init(path),
        [cmd] if cmd == "check" => {
            Store::open(path)?;
            println!("Ridge schema {SCHEMA} OK");
            Ok(())
        }
        [cmd] if cmd == "list" || cmd == "audit" => Store::open(path)?.print(cmd == "audit"),
        [cmd, profile, label] if cmd == "add" => Store::open(path)?.add(profile, label),
        [cmd, dst] if cmd == "backup" || cmd == "restore" => Store::open(path)?.backup(Path::new(dst)),
        _ => Err("expected init, check, add PROFILE LABEL, list, audit, backup NEW_FILE or restore NEW_FILE".into()),
    }
}
