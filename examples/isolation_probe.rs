//! Test fixture: applies the worker's real hardening, then tries to do what a compromised
//! worker would. Prints one JSON report line and waits for stdin to close. Synthetic only.
#[cfg(target_os = "linux")]
fn main() {
    use ridge_policy::review::linux::{harden_worker, isolate_worker};
    use std::{fs, io::Read, net::TcpStream, path::Path};
    let args: Vec<String> = std::env::args().collect();
    let (db, dir) = (&args[1], &args[2]);
    // Descriptors inherited from the launcher, before anything else runs.
    let fds: Vec<(String, String)> = fs::read_dir("/proc/self/fd")
        .unwrap()
        .filter_map(Result::ok)
        .map(|e| {
            (
                e.file_name().to_string_lossy().into_owned(),
                fs::read_link(e.path())
                    .map(|p| p.to_string_lossy().into_owned())
                    .unwrap_or_default(),
            )
        })
        .filter(|(_, target)| !target.ends_with("/fd"))
        .collect();
    // Names only. Values could be private and are never reported.
    let environment: Vec<String> = std::env::vars_os()
        .map(|(name, _)| name.to_string_lossy().into_owned())
        .collect();
    harden_worker().expect("harden");
    let stat = fs::read_to_string("/proc/self/stat").unwrap();
    let tail: Vec<&str> = stat
        .rsplit(')')
        .next()
        .unwrap()
        .split_whitespace()
        .collect();
    // After the command name: state ppid pgrp session tty_nr
    let (session, tty_nr) = (tail[3].to_owned(), tail[4].to_owned());
    let isolation = isolate_worker();
    let kind = |r: std::io::Result<()>| match r {
        Ok(()) => "allowed".to_owned(),
        Err(e) => format!("{:?}", e.kind()),
    };
    let report = serde_json::json!({
        "pid": std::process::id(),
        "fds": fds,
        "environment": environment,
        "session": session,
        "tty_nr": tty_nr,
        "filesystem": isolation.as_ref().map(|i| i.filesystem).unwrap_or(false),
        "network": isolation.as_ref().map(|i| i.network).unwrap_or(false),
        "open_database": kind(fs::File::open(db).map(|_| ())),
        "create_sidecar": kind(fs::File::create(Path::new(dir).join("probe-sidecar")).map(|_| ())),
        "create_journal": kind(fs::File::create(format!("{db}-journal")).map(|_| ())),
        "read_directory": kind(fs::read_dir(dir).map(|_| ())),
        "open_tty": kind(fs::File::open("/dev/tty").map(|_| ())),
        "read_hostname": kind(fs::read("/etc/hostname").map(|_| ())),
        "read_proc": kind(fs::read("/proc/self/status").map(|_| ())),
        "tcp": kind(TcpStream::connect(("127.0.0.1", 9)).map(|_| ())),
    });
    println!("{report}");
    let _ = std::io::stdin().read_to_end(&mut Vec::new());
}
#[cfg(not(target_os = "linux"))]
fn main() {}
