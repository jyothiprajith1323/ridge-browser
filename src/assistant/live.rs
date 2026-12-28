//! Which assistants are connected, what each may use, and how the owner ends a session.
//!
//! A running program holds a lock on a file of its own. The system lets go of it when the program
//! ends in any way, so a crash leaves nothing that looks connected, and nothing is written while an
//! assistant is idle.
use super::*;
use rusqlite::OptionalExtension;
use serde_json::{json, Value};
use std::fs::{File, OpenOptions, TryLockError};

pub const PROGRAMS: [&str; 3] = ["workspace", "pages", "connect"];

/// Every tool the owner can switch: its name, its permission, and whether it changes something.
pub const CATALOGUE: [(&str, Group, bool); 21] = [
    ("draft.create", Group::Drafts, true),
    ("draft.list", Group::Drafts, false),
    ("draft.read", Group::Drafts, false),
    ("draft.update", Group::Drafts, true),
    ("draft.cancel", Group::Drafts, true),
    ("task.due", Group::Tasks, false),
    ("task.done", Group::Tasks, true),
    ("page.list", Group::Pages, false),
    ("page.check", Group::Pages, false),
    ("page.screenshot", Group::Pages, false),
    ("request.create", Group::Requests, true),
    ("request.list", Group::Requests, false),
    ("request.cancel", Group::Requests, true),
    ("research.sites", Group::Research, false),
    ("research.read", Group::Research, false),
    ("mail.search", Group::Mail, false),
    ("mail.read", Group::Mail, false),
    ("mail.draft", Group::Mail, true),
    ("calendar.list", Group::Calendar, false),
    ("files.search", Group::Files, false),
    ("files.read", Group::Files, false),
];

fn read_only(db: &Connection, name: &str, profile: &str) -> Outcome<bool> {
    let sql = "SELECT read_only FROM mode WHERE name = ?1 AND profile = ?2";
    let set = db.query_row(sql, [name, profile], |r| r.get(0));
    Ok(set.optional()?.unwrap_or(false))
}
fn switched_on(db: &Connection, name: &str, profile: &str, tool: &str) -> Outcome<bool> {
    let sql = "SELECT allowed FROM tool WHERE name = ?1 AND profile = ?2 AND tool = ?3";
    let set = db.query_row(sql, [name, profile, tool], |r| r.get(0));
    Ok(set.optional()?.unwrap_or(true))
}
/// Why the owner's choices hold this action back, if they do. The main switch and the permission
/// are asked elsewhere. An action that is not in the catalogue is held back.
pub(super) fn held_back(
    db: &Connection,
    name: &str,
    profile: &str,
    action: &str,
) -> Outcome<Option<Refusal>> {
    if ["help", "unknown"].contains(&action) {
        return Ok(None);
    }
    let id = match action {
        "task.skipped" => "task.done",
        other => other,
    };
    let Some((_, _, writes)) = CATALOGUE.into_iter().find(|t| t.0 == id) else {
        return Ok(Some(Refusal::NotAllowed));
    };
    if !switched_on(db, name, profile, id)? {
        return Ok(Some(Refusal::NotAllowed));
    }
    let held = writes && read_only(db, name, profile)?;
    Ok(held.then_some(Refusal::ReadOnly))
}

fn lock_file(folder: &Path, id: i64) -> PathBuf {
    folder.join("live").join(id.to_string())
}
/// Whether that program still runs. Looking takes a shared lock for a moment, so two who look at
/// the same time do not mistake each other for the program.
fn alive(folder: &Path, id: i64) -> bool {
    match File::open(lock_file(folder, id)) {
        Ok(file) => matches!(file.try_lock_shared(), Err(TryLockError::WouldBlock)),
        Err(_) => false,
    }
}
/// Forgets the programs that are gone. Only inside a write transaction: a row can be seen only
/// after its lock is held.
fn sweep(tx: &Connection, folder: &Path) -> Outcome<()> {
    let mut query = tx.prepare("SELECT id FROM live")?;
    let ids: Vec<i64> = query
        .query_map([], |r| r.get(0))?
        .collect::<rusqlite::Result<_>>()?;
    for id in ids {
        if !alive(folder, id) {
            let _ = std::fs::remove_file(lock_file(folder, id));
            tx.execute("DELETE FROM live WHERE id = ?1", [id])?;
        }
    }
    Ok(())
}

/// How many programs run now. Inside a write transaction, like `sweep`.
pub(super) fn count(tx: &Connection, folder: &Path) -> Outcome<i64> {
    sweep(tx, folder)?;
    Ok(tx.query_row("SELECT count(*) FROM live", [], |r| r.get(0))?)
}

impl Session {
    /// Says that a program of this assistant runs now, for as long as this value or the program
    /// lasts.
    pub fn join(&mut self, kind: &str) -> Outcome<i64> {
        one_of(kind, &PROGRAMS)?;
        let folder = self.space.folder.clone();
        let time = (self.space.clock)();
        let (name, profile) = (self.name.clone(), self.profile.clone());
        let place = folder.join("live");
        if let Err(e) = std::fs::create_dir(&place) {
            if e.kind() != std::io::ErrorKind::AlreadyExists {
                return Err(Refusal::Unavailable);
            }
        }
        let plain = place.symlink_metadata().is_ok_and(|m| m.is_dir());
        if !plain {
            return Err(Refusal::Unavailable);
        }
        let tx = self.space.begin()?;
        sweep(&tx, &folder)?;
        tx.execute(
            "INSERT INTO live(name, profile, kind, since, last) VALUES (?1, ?2, ?3, ?4, ?4)",
            params![name, profile, kind, time],
        )?;
        let id = tx.last_insert_rowid();
        // A program that died before its row was kept leaves a file with the number that comes next.
        // Nobody holds it, so it is used again.
        let lock = OpenOptions::new()
            .read(true)
            .write(true)
            .create(true)
            .truncate(false)
            .open(lock_file(&folder, id))
            .map_err(|_| Refusal::Unavailable)?;
        lock.try_lock().map_err(|_| Refusal::Unavailable)?;
        note(
            &tx,
            time,
            "ridge",
            &name,
            &profile,
            "connect",
            "ok",
            Some(id),
        )?;
        tx.commit()?;
        self.live = Some((id, lock));
        Ok(id)
    }
    /// True once the owner has ended this session, or removed the whole workspace: then nobody could end
    /// it any more. A file that is busy says nothing.
    pub fn ended(&self) -> bool {
        let Some((id, _)) = &self.live else {
            return false;
        };
        if !self.space.folder.join(super::FILE).exists() {
            return true;
        }
        let sql = "SELECT stop FROM live WHERE id = ?1";
        let row = self.space.db.query_row(sql, [id], |r| r.get(0)).optional();
        row.is_ok_and(|stop| stop.unwrap_or(true))
    }
    /// The tools that the owner's choices leave to the assistant. Asking is not a call.
    pub fn offered(&self) -> Outcome<Vec<&'static str>> {
        let (db, name, profile) = (&self.space.db, &self.name, &self.profile);
        let mut all = Vec::new();
        for (id, group, _) in CATALOGUE {
            if allows(db, name, profile, group)? && held_back(db, name, profile, id)?.is_none() {
                all.push(id);
            }
        }
        Ok(all)
    }
}

impl Workspace {
    /// The owner's switch for one assistant in one profile.
    pub fn set_read_only(&mut self, name: &str, profile: &str, yes: bool) -> Outcome<()> {
        let time = (self.clock)();
        let action = if yes { "read-only.on" } else { "read-only.off" };
        self.change(action, name, profile, |tx| {
            if !known(tx, name, Some(profile))? {
                return Err(Refusal::NotFound);
            }
            tx.execute(
                "INSERT INTO mode(name, profile, read_only) VALUES (?1, ?2, ?3)
                 ON CONFLICT DO UPDATE SET read_only = excluded.read_only",
                params![name, profile, yes],
            )?;
            if yes {
                let filter = "state = 'approved' AND name = ?1 AND profile = ?2";
                end(tx, time, "expired", filter, [name, profile])?;
            }
            Ok(((), None))
        })
    }
    /// The owner's switch for one tool of one assistant. It gives nothing that the permission or
    /// read-only holds back.
    pub fn set_tool(&mut self, name: &str, profile: &str, id: &str, yes: bool) -> Outcome<()> {
        if !CATALOGUE.iter().any(|t| t.0 == id) {
            return Err(Refusal::Invalid);
        }
        let time = (self.clock)();
        let action = format!("tool-{}.{id}", if yes { "on" } else { "off" });
        self.change(&action, name, profile, |tx| {
            if !known(tx, name, Some(profile))? {
                return Err(Refusal::NotFound);
            }
            tx.execute(
                "INSERT INTO tool(name, profile, tool, allowed) VALUES (?1, ?2, ?3, ?4)
                 ON CONFLICT DO UPDATE SET allowed = excluded.allowed",
                params![name, profile, id, yes],
            )?;
            if id == "request.create" && !yes {
                let filter = "state = 'approved' AND name = ?1 AND profile = ?2";
                end(tx, time, "expired", filter, [name, profile])?;
            }
            Ok(((), None))
        })
    }
    /// Ends one running program by its number. Its drafts and requests stay.
    pub fn disconnect(&mut self, id: i64) -> Outcome<usize> {
        self.dismiss("", "", Some(id))
    }
    /// Ends every running program of an assistant in one profile. Says how many.
    pub fn disconnect_all(&mut self, name: &str, profile: &str) -> Outcome<usize> {
        check_client(name, profile)?;
        self.dismiss(name, profile, None)
    }
    fn dismiss(&mut self, name: &str, profile: &str, id: Option<i64>) -> Outcome<usize> {
        let folder = self.folder.clone();
        self.change("disconnect", name, profile, |tx| {
            sweep(tx, &folder)?;
            let told = tx.execute(
                "UPDATE live SET stop = 1 WHERE id = ?1 OR (name = ?2 AND profile = ?3)",
                params![id, name, profile],
            )?;
            if told == 0 {
                return Err(Refusal::NotFound);
            }
            Ok((told, id))
        })
    }
    /// How many programs run now.
    /// Switches every assistant off and ends every running program, in one step.
    pub fn stop(&mut self) -> Outcome<usize> {
        let time = (self.clock)();
        let folder = self.folder.clone();
        self.change("stop", "all", "", |tx| {
            tx.execute("UPDATE switch SET off = 1", [])?;
            end(tx, time, "expired", "state = 'approved'", [])?;
            sweep(tx, &folder)?;
            Ok((tx.execute("UPDATE live SET stop = 1", [])?, None))
        })
    }

    /// Everything the assistants page shows, without waiting for a writer or changing anything. No
    /// text, title, address, path or account.
    pub fn page(&self) -> Outcome<Value> {
        let time = (self.clock)();
        let tx = self.db.unchecked_transaction()?;
        let off = self.is_off()?;
        let waiting: i64 = tx.query_row(
            "SELECT count(*) FROM request WHERE state = 'waiting' AND since > ?1",
            [time - WAITING],
            |r| r.get(0),
        )?;
        let mut all = Vec::new();
        for c in self.clients()? {
            let (name, profile) = (c.name.as_str(), c.profile.as_str());
            let mut query = tx.prepare(
                "SELECT id, kind, since, last FROM live
                 WHERE name = ?1 AND profile = ?2 AND stop = 0 ORDER BY id",
            )?;
            let rows = query.query_map([name, profile], |r| {
                Ok((r.get(0)?, r.get(1)?, r.get(2)?, r.get(3)?))
            })?;
            let mut sessions = Vec::new();
            for row in rows {
                let (id, kind, since, last): (i64, String, i64, i64) = row?;
                if alive(&self.folder, id) {
                    sessions.push(
                        json!({"id":id,"kind":kind,"since_unix":since,"last_used_unix":last}),
                    );
                }
            }
            let last: Option<i64> = tx.query_row(
                "SELECT max(created) FROM history
                 WHERE who = 'assistant' AND name = ?1 AND profile = ?2",
                [name, profile],
                |r| r.get(0),
            )?;
            let stopped = off || c.off;
            let state = match (stopped, sessions.is_empty()) {
                (true, _) => "off",
                (_, false) => "connected",
                _ => "idle",
            };
            let mut tools = Vec::new();
            for (id, group, writes) in CATALOGUE {
                let on = switched_on(&tx, name, profile, id)?;
                let free = held_back(&tx, name, profile, id)?.is_none();
                let usable = !stopped && c.allowed.contains(&group) && free;
                tools.push(json!({"id":id,"permission":group.word(),"writes":writes,"on":on,"usable":usable}));
            }
            let permissions: Vec<_> = Group::ALL
                .iter()
                .map(|g| {
                    let (title, about) = g.about();
                    json!({"id":g.word(),"title":title,"about":about,"allowed":c.allowed.contains(g)})
                })
                .collect();
            let limits: Vec<_> = c
                .today
                .iter()
                .map(|(id, used, most)| json!({"id":id,"used":used,"most":most}))
                .collect();
            all.push(json!({"name":name,"profile":profile,"state":state,
                "read_only":read_only(&tx, name, profile)?,"last_used_unix":last,
                "sessions":sessions,"permissions":permissions,"tools":tools,"limits":limits}));
        }
        Ok(
            json!({"version":1,"off":off,"requests_waiting":waiting,"real_accounts":REAL_ACCOUNTS,"assistants":all}),
        )
    }
    pub fn page_history(&self, name: Option<&str>) -> Outcome<Value> {
        let rows: Vec<_> = self
            .history(name, 200)?
            .iter()
            .map(|r| {
                json!({"time_unix":r.unix,"who":r.who,"name":r.name,"profile":r.profile,
                    "action":r.action,"outcome":r.outcome,"item":r.item})
            })
            .collect();
        Ok(json!({ "version": 1, "rows": rows }))
    }
}
