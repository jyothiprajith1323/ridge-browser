//! Who writes next: first come, first served.
//!
//! SQLite gives the file to whoever looks at the right moment. With several programs on a slow disk
//! one of them could lose again and again until its time was over. So a program that wants to write
//! puts a file with the time into `queue`, holds a lock on it, and waits until no older one is held.
//! The system lets go of the lock when a program ends, so a crash holds nobody up.
//!
//! This only sets the order. What protects the data is still SQLite's own lock, so anything that goes
//! wrong here is passed over, and a program that knows no queue does no harm.
use super::{LOOK, PATIENCE};
use std::fs::{File, OpenOptions, TryLockError};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU32, Ordering};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

static NEXT: AtomicU32 = AtomicU32::new(0);

/// A place in the queue. The next one moves up when it is dropped.
pub(super) struct Turn {
    path: PathBuf,
    _lock: File,
}
impl Drop for Turn {
    fn drop(&mut self) {
        let _ = std::fs::remove_file(&self.path);
    }
}

fn nanos() -> Option<u128> {
    let since = SystemTime::now().duration_since(UNIX_EPOCH).ok()?;
    Some(since.as_nanos())
}
fn held(path: &Path) -> bool {
    let file = File::open(path);
    file.is_ok_and(|f| matches!(f.try_lock_shared(), Err(TryLockError::WouldBlock)))
}

/// Waits until everyone who came earlier has had a turn, or nearly the whole patience is used.
pub(super) fn wait_for_turn(folder: &Path) -> Option<Turn> {
    let start = Instant::now();
    let place = folder.join("queue");
    let _ = std::fs::create_dir(&place);
    if !place.symlink_metadata().ok()?.is_dir() {
        return None;
    }
    let number = NEXT.fetch_add(1, Ordering::Relaxed);
    let name = format!("{:020}-{}-{number}", nanos()?, std::process::id());
    let path = place.join(&name);
    let lock = OpenOptions::new()
        .read(true)
        .write(true)
        .create_new(true)
        .open(&path)
        .ok()?;
    let turn = Turn { path, _lock: lock };
    turn._lock.try_lock().ok()?;
    while start.elapsed() < PATIENCE - Duration::from_secs(1) && earlier(&place, &name) {
        std::thread::sleep(LOOK / 2);
    }
    Some(turn)
}

/// Whether someone who came before `name` still waits.
fn earlier(place: &Path, name: &str) -> bool {
    let (Ok(all), Some(now)) = (std::fs::read_dir(place), nanos()) else {
        return false;
    };
    for entry in all.flatten() {
        let other = entry.file_name();
        let Some(other) = other.to_str().filter(|o| *o < name) else {
            continue;
        };
        let Some(came) = other.get(..20).and_then(|t| t.parse::<u128>().ok()) else {
            continue;
        };
        // Everyone gives up by then. What is still there was left by a crash, or its program sleeps.
        if now.saturating_sub(came) > PATIENCE.as_nanos() {
            if !held(&entry.path()) {
                let _ = std::fs::remove_file(entry.path());
            }
        } else if held(&entry.path()) {
            return true;
        }
    }
    false
}
