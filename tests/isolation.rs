//! OS-enforced worker isolation on Linux, checked with a probe that plays a compromised worker.
//! The probe applies the real hardening code, then tries to reach the database, the terminal
//! and the network. Disposable synthetic fixtures only.
#![cfg(target_os = "linux")]
use ridge_policy::review::{linux::spawn_with_output, Config, Reviewer, SystemClock};
use ridge_policy::store::Store;
use serde_json::Value;
use std::{
    fs,
    io::{BufRead, BufReader},
    path::PathBuf,
    process::{Child, Command, Stdio},
    sync::Arc,
    time::Duration,
};

struct Probe {
    child: Child,
    report: Value,
}
impl Drop for Probe {
    fn drop(&mut self) {
        let _ = self.child.kill();
        let _ = self.child.wait();
    }
}

/// `cargo test --test isolation` does not build examples, a plain `cargo test` does. Build the
/// probe on demand, with the same profile and without the network, and ask Cargo where the
/// executable went. Test and build directories differ between Cargo layouts, so never guess.
fn probe_exe() -> PathBuf {
    static PATH: std::sync::OnceLock<PathBuf> = std::sync::OnceLock::new();
    PATH.get_or_init(|| {
        let release = std::env::current_exe()
            .unwrap()
            .components()
            .any(|c| c.as_os_str() == "release");
        let mut build = Command::new(env!("CARGO"));
        build.args([
            "build",
            "--example",
            "isolation_probe",
            "--locked",
            "--offline",
            "--message-format=json-render-diagnostics",
        ]);
        if release {
            build.arg("--release");
        }
        let out = build.stderr(Stdio::inherit()).output().unwrap();
        assert!(out.status.success(), "building the isolation probe");
        String::from_utf8(out.stdout)
            .unwrap()
            .lines()
            .filter_map(|l| serde_json::from_str::<Value>(l).ok())
            .filter(|v| {
                v["reason"] == "compiler-artifact" && v["target"]["name"] == "isolation_probe"
            })
            .find_map(|v| v["executable"].as_str().map(PathBuf::from))
            .expect("cargo reported the probe executable")
    })
    .clone()
}

/// A disposable database directory with the reviewer's own handles open, so that leaked
/// descriptors would show up in the probe.
struct Fixture {
    dir: PathBuf,
    db: PathBuf,
    _reviewer: Reviewer,
}
impl Fixture {
    fn new(name: &str) -> Self {
        let dir = std::env::temp_dir().join(format!("ridge-iso-{}-{name}", std::process::id()));
        fs::create_dir(&dir).unwrap();
        let db = dir.join("data.db");
        Store::create(&db).unwrap();
        let reviewer = Reviewer::bind(
            Store::open(&db).unwrap(),
            Arc::new(SystemClock),
            Config::default(),
        )
        .unwrap();
        Self {
            dir,
            db,
            _reviewer: reviewer,
        }
    }
    fn probe(&self) -> Probe {
        let mut child = spawn_with_output(
            &probe_exe(),
            &[self.db.as_os_str(), self.dir.as_os_str()],
            Stdio::piped(),
        )
        .expect("probe example is built by cargo test");
        let mut line = String::new();
        BufReader::new(child.stdout.take().unwrap())
            .read_line(&mut line)
            .unwrap();
        let report = serde_json::from_str(&line).unwrap_or_else(|_| panic!("probe said {line:?}"));
        Probe { child, report }
    }
}
impl Drop for Fixture {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.dir);
    }
}

#[test]
fn the_worker_inherits_no_database_listener_or_terminal_handle() {
    let f = Fixture::new("fds");
    let p = f.probe();
    let fds: Vec<(String, String)> = serde_json::from_value(p.report["fds"].clone()).unwrap();
    let numbers: Vec<&str> = fds.iter().map(|(n, _)| n.as_str()).collect();
    assert_eq!(
        numbers,
        ["0", "1", "2"]
            .iter()
            .copied()
            .fold(Vec::new(), |mut v, n| {
                if numbers.contains(&n) {
                    v.push(n);
                }
                v
            }),
        "unexpected descriptors: {fds:?}"
    );
    for (n, target) in &fds {
        assert!(["0", "1", "2"].contains(&n.as_str()), "fd {n} -> {target}");
        for bad in [
            ".db",
            "ridge-iso",
            "ridge-review",
            "socket:",
            "/dev/tty",
            "/dev/pts",
        ] {
            assert!(!target.contains(bad), "fd {n} -> {target}");
        }
    }
    // stdin is the private pipe, and stderr is the null device.
    assert!(fds.iter().any(|(n, t)| n == "0" && t.starts_with("pipe:")));
    assert!(fds.iter().any(|(n, t)| n == "2" && t == "/dev/null"));
}

#[test]
fn the_worker_leaves_the_controlling_terminal() {
    let f = Fixture::new("tty");
    let p = f.probe();
    let pid = p.report["pid"].as_u64().unwrap().to_string();
    assert_eq!(p.report["session"].as_str().unwrap(), pid, "own session");
    assert_eq!(
        p.report["tty_nr"].as_str().unwrap(),
        "0",
        "no controlling terminal"
    );
}

#[test]
fn after_isolation_the_worker_cannot_reach_the_database_sidecars_terminal_or_files() {
    let f = Fixture::new("fs");
    let p = f.probe();
    assert_eq!(p.report["filesystem"], true);
    for key in [
        "open_database",
        "create_sidecar",
        "create_journal",
        "read_directory",
        "open_tty",
        "read_hostname",
        "read_proc",
    ] {
        let kind = p.report[key].as_str().unwrap();
        assert_ne!(kind, "allowed", "{key} must be denied");
    }
    for key in [
        "open_database",
        "create_sidecar",
        "create_journal",
        "read_directory",
        "read_hostname",
        "read_proc",
    ] {
        assert_eq!(
            p.report[key], "PermissionDenied",
            "{key} is denied by the OS, not by absence"
        );
    }
    // Nothing was created, and the database is untouched.
    assert!(!f.dir.join("probe-sidecar").exists());
    assert!(!f.dir.join("data.db-journal").exists());
    Store::open(&f.db).unwrap();
}

#[test]
fn network_access_is_denied_where_the_kernel_can_enforce_it() {
    let f = Fixture::new("net");
    let p = f.probe();
    if p.report["network"] == true {
        assert_eq!(p.report["tcp"], "PermissionDenied");
    } else {
        // Landlock before ABI 4 cannot restrict TCP. Say so instead of pretending.
        eprintln!(
            "network isolation not enforced by this kernel; tcp probe said {}",
            p.report["tcp"]
        );
        assert_ne!(p.report["tcp"], "allowed");
    }
}

#[test]
fn same_user_processes_cannot_read_a_hardened_process() {
    let f = Fixture::new("dump");
    let p = f.probe();
    let pid = p.report["pid"].as_u64().unwrap();
    for file in ["mem", "environ"] {
        let out = Command::new("cat")
            .arg(format!("/proc/{pid}/{file}"))
            .output()
            .unwrap();
        assert!(!out.status.success(), "{file}");
        assert!(
            String::from_utf8_lossy(&out.stderr).contains("Permission denied"),
            "{file}: {out:?}"
        );
    }
    // The reviewer hardens itself in Reviewer::bind, which the fixture already did.
    let me = std::process::id();
    let out = Command::new("cat")
        .arg(format!("/proc/{me}/mem"))
        .output()
        .unwrap();
    assert!(
        String::from_utf8_lossy(&out.stderr).contains("Permission denied"),
        "{out:?}"
    );
    std::thread::sleep(Duration::from_millis(10));
}

#[test]
fn the_worker_inherits_no_environment() {
    // The test runner itself has variables, so an inherited environment would show up here.
    assert!(std::env::var_os("PATH").is_some());
    let fixture = Fixture::new("environment");
    let probe = fixture.probe();
    assert_eq!(probe.report["environment"], serde_json::json!([]));
}
