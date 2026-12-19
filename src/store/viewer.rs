//! Read-only access for the activity viewer.
//!
//! The database is opened with `SQLITE_OPEN_READ_ONLY` and `query_only`, never created,
//! migrated, reconciled, pruned or written. Only fixed labels, numbers and timestamps leave this
//! module: the owner token and session labels are never selected. The data is as trustworthy as
//! the file, which is local and not authenticated.
use super::{validate, State, APP_ID, NOW_MS, SCHEMA};
use rusqlite::{Connection, ErrorCode, OpenFlags};
use std::{path::Path, time::Duration};

pub const PAGE_SIZE: usize = 50;
const DETAIL_EVENTS: usize = 100;
const BUSY_WAIT: Duration = Duration::from_millis(500);
/// Unfinished work. `interrupted` is unfinished, not a denial.
const PENDING: &str = "('queued','awaiting_approval','running','interrupted')";
const HISTORY: &str = "('completed','failed','cancelled')";

/// Why nothing could be shown. Messages never contain a path or file content.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ViewError {
    Missing,
    NotRidge,
    Older,
    Newer,
    Busy,
    NeedsRecovery,
    Invalid,
}
impl ViewError {
    pub fn message(self) -> &'static str {
        match self {
            Self::Missing => "The database file was not found. The viewer never creates one.",
            Self::NotRidge => "This file is not a Ridge database.",
            Self::Older => {
                "Older schema. The viewer does not migrate. Run `ridge store DB migrate`."
            }
            Self::Newer => "This database comes from a newer Ridge version.",
            Self::Busy => "The database is busy. Refresh to try again.",
            Self::NeedsRecovery => {
                "A writer stopped mid-change. Run `ridge job DB status` to recover."
            }
            Self::Invalid => "The database is damaged or has an unexpected structure.",
        }
    }
}
impl std::fmt::Display for ViewError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str(self.message())
    }
}
impl std::error::Error for ViewError {}

fn classify(error: &rusqlite::Error) -> ViewError {
    let Some(inner) = error.sqlite_error() else {
        return ViewError::Invalid;
    };
    // SQLITE_READONLY_ROLLBACK and SQLITE_READONLY_RECOVERY: a hot journal needs a writer.
    if matches!(inner.extended_code, 776 | 264) {
        return ViewError::NeedsRecovery;
    }
    match inner.code {
        ErrorCode::DatabaseBusy | ErrorCode::DatabaseLocked => ViewError::Busy,
        ErrorCode::NotADatabase => ViewError::NotRidge,
        _ => ViewError::Invalid,
    }
}
impl From<rusqlite::Error> for ViewError {
    fn from(e: rusqlite::Error) -> Self {
        classify(&e)
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum Tab {
    #[default]
    Pending,
    History,
    Activity,
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Query {
    pub tab: Tab,
    pub page: usize,
    pub selected: Option<i64>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct JobSummary {
    pub id: i64,
    pub state: State,
    pub revision: i64,
    pub fence: i64,
    /// Unix seconds, as stored.
    pub created: i64,
    pub updated: i64,
    /// Milliseconds left on a lease at read time. `Some(0)` means it has lapsed.
    pub lease_left_ms: Option<i64>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Activity {
    pub seq: i64,
    pub at: i64,
    /// One of the fixed event names, or `unrecognized`.
    pub event: &'static str,
    pub job: Option<i64>,
}

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Counts {
    pub pending: usize,
    pub history: usize,
    pub activity: usize,
}

#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Loaded {
    pub counts: Counts,
    pub jobs: Vec<JobSummary>,
    pub activity: Vec<Activity>,
    pub detail: Option<(JobSummary, Vec<Activity>)>,
    pub read_at: i64,
}

const EVENTS: [&str; 25] = [
    "session.started",
    "session.closed",
    "session.aborted",
    "protocol.invalid",
    "protocol.rejected",
    "guide.read",
    "draft.created",
    "draft.list",
    "draft.cancelled",
    "tool.denied",
    "job.created",
    "job.running",
    "job.awaiting_approval",
    "job.interrupted",
    "job.cancelled",
    "job.failed",
    "job.completed",
    "job.stale",
    "job.refused",
    "job.pruned",
    "review.requested",
    "review.approved",
    "review.denied",
    "review.expired",
    "review.failed",
];

fn open(path: &Path) -> Result<Connection, ViewError> {
    match path.symlink_metadata() {
        Ok(m) if m.file_type().is_file() => {}
        Ok(_) => return Err(ViewError::NotRidge),
        Err(_) => return Err(ViewError::Missing),
    }
    let db = Connection::open_with_flags(
        path,
        OpenFlags::SQLITE_OPEN_READ_ONLY | OpenFlags::SQLITE_OPEN_NO_MUTEX,
    )?;
    db.busy_timeout(BUSY_WAIT)?;
    db.execute_batch("PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;")?;
    let app: i64 = db.pragma_query_value(None, "application_id", |r| r.get(0))?;
    if app != APP_ID {
        return Err(ViewError::NotRidge);
    }
    let version: i64 = db.pragma_query_value(None, "user_version", |r| r.get(0))?;
    if version < SCHEMA {
        return Err(ViewError::Older);
    }
    if version > SCHEMA {
        return Err(ViewError::Newer);
    }
    validate(&db, SCHEMA).map_err(|e| match e.downcast_ref::<rusqlite::Error>() {
        Some(db) => classify(db),
        None => ViewError::Invalid,
    })?;
    Ok(db)
}

fn job_row(r: &rusqlite::Row) -> rusqlite::Result<JobSummary> {
    let state: String = r.get(1)?;
    Ok(JobSummary {
        id: r.get(0)?,
        state: State::parse(&state).ok_or(rusqlite::Error::InvalidQuery)?,
        revision: r.get(2)?,
        fence: r.get(3)?,
        created: r.get(4)?,
        updated: r.get(5)?,
        lease_left_ms: r.get(6)?,
    })
}

fn activity_row(r: &rusqlite::Row) -> rusqlite::Result<Activity> {
    let name: String = r.get(2)?;
    Ok(Activity {
        seq: r.get(0)?,
        at: r.get(1)?,
        event: EVENTS
            .iter()
            .find(|e| **e == name)
            .copied()
            .unwrap_or("unrecognized"),
        job: r.get(3)?,
    })
}

/// Read one consistent page. Opens, reads inside one transaction and closes.
pub fn load(path: &Path, query: Query) -> Result<Loaded, ViewError> {
    let db = open(path)?;
    let columns = format!(
        "id,state,revision,fence,created,updated,CASE WHEN lease_ms IS NULL THEN NULL ELSE MAX(lease_ms - {NOW_MS}, 0) END"
    );
    let tx = db.unchecked_transaction()?;
    let count = |sql: String| -> rusqlite::Result<usize> {
        tx.query_row(&sql, [], |r| r.get::<_, i64>(0))
            .map(|n| n.max(0) as usize)
    };
    let mut out = Loaded {
        counts: Counts {
            pending: count(format!("SELECT count(*) FROM job WHERE state IN {PENDING}"))?,
            history: count(format!("SELECT count(*) FROM job WHERE state IN {HISTORY}"))?,
            activity: count("SELECT count(*) FROM audit".into())?,
        },
        read_at: tx.query_row("SELECT unixepoch()", [], |r| r.get(0))?,
        ..Loaded::default()
    };
    let offset = query.page.saturating_mul(PAGE_SIZE).min(i64::MAX as usize) as i64;
    let limit = PAGE_SIZE as i64;
    match query.tab {
        Tab::Pending | Tab::History => {
            let set = if query.tab == Tab::Pending {
                PENDING
            } else {
                HISTORY
            };
            let mut q = tx.prepare(&format!(
                "SELECT {columns} FROM job WHERE state IN {set} ORDER BY id DESC LIMIT ?1 OFFSET ?2"
            ))?;
            out.jobs = q
                .query_map([limit, offset], job_row)?
                .collect::<rusqlite::Result<_>>()?;
        }
        Tab::Activity => {
            let mut q = tx.prepare(
                "SELECT seq,created,event,job FROM audit ORDER BY seq DESC LIMIT ?1 OFFSET ?2",
            )?;
            out.activity = q
                .query_map([limit, offset], activity_row)?
                .collect::<rusqlite::Result<_>>()?;
        }
    }
    if let Some(id) = query.selected {
        let mut q = tx.prepare(&format!("SELECT {columns} FROM job WHERE id=?1"))?;
        let job = q.query_map([id], job_row)?.next().transpose()?;
        if let Some(job) = job {
            let mut q = tx.prepare(
                "SELECT seq,created,event,job FROM audit WHERE job=?1 ORDER BY seq DESC LIMIT ?2",
            )?;
            let events = q
                .query_map([id, DETAIL_EVENTS as i64], activity_row)?
                .collect::<rusqlite::Result<_>>()?;
            out.detail = Some((job, events));
        }
    }
    Ok(out)
}

/// A validated read-only connection that follows one job, for noticing outside changes cheaply.
pub struct Watch {
    db: Connection,
    job: i64,
}
impl Watch {
    pub fn open(path: &Path, job: i64) -> Result<Self, ViewError> {
        Ok(Self {
            db: open(path)?,
            job,
        })
    }
    /// The job's state, fence and revision now.
    pub fn read(&self) -> Result<(State, i64, i64), ViewError> {
        let (state, fence, revision): (String, i64, i64) = self.db.query_row(
            "SELECT state,fence,revision FROM job WHERE id=?1",
            [self.job],
            |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
        )?;
        let state = State::parse(&state).ok_or(ViewError::Invalid)?;
        Ok((state, fence, revision))
    }
}
