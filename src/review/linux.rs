//! Linux transport, peer verification and worker isolation. The only platform-specific code.
//!
//! Peer identity: a Unix socket in a private 0700 directory, with the kernel's SO_PEERCRED
//! uid and pid checked against the child the reviewer launched.
//! Isolation (worker): new session (no controlling terminal), non-dumpable (same-user processes
//! cannot ptrace it or read its memory), and Landlock denying every filesystem access, failing
//! closed when the kernel cannot enforce it. TCP bind and connect are denied too where the
//! kernel supports it (Landlock ABI 4, Linux 6.7). Landlock does not stop a process with the
//! user's privileges from acting on its own account. It restricts this worker only.
use super::*;
use landlock::{
    Access, AccessFs, AccessNet, CompatLevel, Compatible, Ruleset, RulesetAttr, RulesetStatus, ABI,
};
use std::{
    fs,
    os::unix::{
        fs::{DirBuilderExt, MetadataExt, PermissionsExt},
        net::{UnixListener, UnixStream},
    },
    path::{Path, PathBuf},
    process::{Child, Command, Stdio},
    time::{Duration, Instant},
};

pub const MAX_REJECTED: u32 = 8;

/// Nothing to hold on Linux: the pid is checked by the kernel at connect time.
pub struct Hold;
impl Hold {
    pub fn none() -> Self {
        Self
    }
}
pub fn hold(_child: &Child) -> Hold {
    Hold
}

pub struct Listener {
    listener: UnixListener,
    dir: PathBuf,
}
impl Drop for Listener {
    fn drop(&mut self) {
        let _ = fs::remove_file(self.dir.join("s"));
        let _ = fs::remove_dir(&self.dir);
    }
}
impl Listener {
    pub fn bind() -> Result<Self, ReviewError> {
        let base = std::env::var_os("XDG_RUNTIME_DIR")
            .map(PathBuf::from)
            .filter(|p| p.is_dir())
            .unwrap_or_else(std::env::temp_dir);
        let dir = base.join(format!("ridge-review-{}", hex(&random::<8>()?)));
        // create fails if the name exists, so a pre-planted directory or link is never reused.
        fs::DirBuilder::new().mode(0o700).create(&dir)?;
        let meta = fs::metadata(&dir)?;
        if meta.mode() & 0o077 != 0 || meta.uid() != rustix::process::getuid().as_raw() {
            let _ = fs::remove_dir(&dir);
            return Err(ReviewError::Io("endpoint directory is not private".into()));
        }
        let listener = UnixListener::bind(dir.join("s")).inspect_err(|_| {
            let _ = fs::remove_dir(&dir);
        })?;
        fs::set_permissions(dir.join("s"), fs::Permissions::from_mode(0o600))?;
        listener.set_nonblocking(true)?;
        Ok(Self { listener, dir })
    }
    pub fn name(&self) -> String {
        self.dir.join("s").to_string_lossy().into_owned()
    }
    fn peer_ok(stream: &UnixStream, pid: u32) -> bool {
        match rustix::net::sockopt::socket_peercred(stream) {
            Ok(cred) => {
                cred.uid == rustix::process::getuid()
                    && cred.pid.as_raw_nonzero().get() as u32 == pid
            }
            Err(_) => false,
        }
    }
    /// Wait for a connection from the expected process. Everything else is dropped unanswered
    /// and counted. The caller authenticates the session secret on what is returned.
    pub fn accept(
        &self,
        expected: &Expected,
        accept_deadline: Duration,
        io_deadline: Duration,
        mut authenticate: impl FnMut(&mut Stream) -> Result<(), ReviewError>,
    ) -> Result<Stream, ReviewError> {
        let end = Instant::now() + accept_deadline;
        let mut rejected = 0;
        loop {
            match self.listener.accept() {
                Ok((stream, _)) => {
                    stream.set_nonblocking(false)?;
                    stream.set_read_timeout(Some(io_deadline))?;
                    stream.set_write_timeout(Some(io_deadline))?;
                    let mut stream = Stream(stream);
                    if Self::peer_ok(&stream.0, expected.pid) && authenticate(&mut stream).is_ok() {
                        return Ok(stream);
                    }
                    rejected += 1;
                    if rejected >= MAX_REJECTED {
                        return Err(ReviewError::Rejected);
                    }
                }
                Err(e) if e.kind() == std::io::ErrorKind::WouldBlock => {
                    if Instant::now() >= end {
                        return Err(ReviewError::Timeout);
                    }
                    std::thread::sleep(Duration::from_millis(10));
                }
                Err(e) => return Err(e.into()),
            }
        }
    }
}

pub struct Stream(UnixStream);
impl Stream {
    pub fn recv(&mut self) -> Result<Map<String, Value>, ReviewError> {
        read_frame(&mut self.0)
    }
    pub fn send(&mut self, value: &Value) -> Result<(), ReviewError> {
        write_frame(&mut self.0, value)
    }
    /// Raw access for tests that must send malformed bytes.
    pub fn raw(&mut self) -> &mut (impl Read + Write) {
        &mut self.0
    }
}
pub fn connect(name: &str, wait: Duration) -> Result<Stream, ReviewError> {
    let stream = UnixStream::connect(name)?;
    stream.set_read_timeout(Some(wait))?;
    stream.set_write_timeout(Some(wait))?;
    Ok(Stream(stream))
}

/// Start the worker with only a private stdin pipe. Rust marks every descriptor it opens
/// close-on-exec, and SQLite does the same, so no database or listener handle crosses exec.
/// The worker's output is discarded and it never receives the human's terminal.
pub fn spawn_worker(exe: &Path, args: &[&std::ffi::OsStr]) -> std::io::Result<Child> {
    spawn_with_output(exe, args, Stdio::null())
}
/// The same hardened launch with the worker's stdout captured. Used by isolation tests to read
/// a probe's report. It grants the child nothing the real launch does not.
pub fn spawn_with_output(
    exe: &Path,
    args: &[&std::ffi::OsStr],
    stdout: Stdio,
) -> std::io::Result<Child> {
    Command::new(exe)
        .args(args)
        // The worker needs no environment: its bootstrap arrives on stdin. This drops display
        // variables among others. It is cleanup, not a sandbox: see docs/review.md.
        .env_clear()
        .stdin(Stdio::piped())
        .stdout(stdout)
        .stderr(Stdio::null())
        .spawn()
}

/// Called by the reviewer: keep same-user processes from ptracing it or reading its memory,
/// which holds the session secret and the approval table.
pub fn harden_reviewer() -> Result<(), ReviewError> {
    rustix::process::set_dumpable_behavior(rustix::process::DumpableBehavior::NotDumpable)
        .map_err(|e| ReviewError::Io(format!("dumpable: {e}")))
}
/// First thing the worker does: a new session without a controlling terminal, and non-dumpable.
pub fn harden_worker() -> Result<(), ReviewError> {
    harden_reviewer()?;
    if rustix::process::setsid().is_err() {
        // Already a session leader is fine, since a leader has no inherited terminal either.
        let me = rustix::process::getpid();
        if rustix::process::getsid(None).ok() != Some(me) {
            return Err(ReviewError::Io(
                "cannot leave the controlling terminal".into(),
            ));
        }
    }
    Ok(())
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Isolation {
    pub filesystem: bool,
    pub network: bool,
}
/// Irreversibly deny the calling process every filesystem access. Fails closed: if the kernel
/// cannot fully enforce it, this returns an error and the worker must not continue.
pub fn isolate_worker() -> Result<Isolation, ReviewError> {
    let fail = |what: &str, e: &dyn std::fmt::Display| ReviewError::Io(format!("{what}: {e}"));
    let fs_status = Ruleset::default()
        .set_compatibility(CompatLevel::HardRequirement)
        .handle_access(AccessFs::from_all(ABI::V1))
        .map_err(|e| fail("landlock", &e))?
        .set_compatibility(CompatLevel::BestEffort)
        .handle_access(AccessFs::from_all(ABI::V5))
        .map_err(|e| fail("landlock", &e))?
        .create()
        .map_err(|e| fail("landlock", &e))?
        .restrict_self()
        .map_err(|e| fail("landlock", &e))?;
    if fs_status.ruleset != RulesetStatus::FullyEnforced {
        return Err(ReviewError::Io(
            "filesystem isolation is not fully enforced".into(),
        ));
    }
    let net_status = Ruleset::default()
        .set_compatibility(CompatLevel::BestEffort)
        .handle_access(AccessNet::from_all(ABI::V4))
        .and_then(|r| r.create())
        .and_then(|r| r.restrict_self());
    let network = matches!(net_status, Ok(s) if s.ruleset == RulesetStatus::FullyEnforced);
    Ok(Isolation {
        filesystem: true,
        network,
    })
}
