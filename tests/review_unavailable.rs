//! Outside Linux, review is disabled and every entry point refuses. There is no fallback.
#![cfg(not(any(target_os = "linux", all(windows, feature = "windows-review"))))]
use std::process::{Command, Stdio};

#[test]
fn review_refuses_where_peer_verification_is_missing() {
    assert!(!ridge_policy::review::available());
    for args in [["review", "x.db", "1"], ["worker-session", "x.db", "1"]] {
        let out = Command::new(env!("CARGO_BIN_EXE_ridge"))
            .args(args)
            .stdin(Stdio::null())
            .output()
            .unwrap();
        assert!(!out.status.success());
    }
}
