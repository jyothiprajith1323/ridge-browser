use ridge_policy::store::Store;
use std::{
    fs,
    path::PathBuf,
    sync::atomic::{AtomicUsize, Ordering},
};

static NEXT: AtomicUsize = AtomicUsize::new(0);
pub const SESSION: &str = "0123456789abcdef0123456789abcdef";

/// A disposable synthetic database in its own directory.
pub struct Temp(pub PathBuf);
impl Temp {
    pub fn new() -> Self {
        let dir = std::env::temp_dir().join(format!(
            "ridge-desk-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&dir).unwrap();
        let t = Self(dir);
        Store::create(&t.db()).unwrap();
        t
    }
    pub fn db(&self) -> PathBuf {
        self.0.join("data.db")
    }
    pub fn store(&self) -> Store {
        Store::open(&self.db()).unwrap()
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}
