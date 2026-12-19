//! Review is disabled outside Linux. No peer verification is implemented for these platforms,
//! so every entry point refuses. There is no permissive fallback.
use super::ReviewError;
use std::path::Path;

pub fn available() -> bool {
    false
}
pub fn run_review(_db: &Path, _job: i64, _args: &[String]) -> Result<(), ReviewError> {
    Err(ReviewError::Unsupported)
}
pub fn worker_main(_db: &Path, _job: i64) -> i32 {
    eprintln!("{}", ReviewError::Unsupported);
    1
}
