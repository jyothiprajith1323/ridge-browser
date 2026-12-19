//! Windows transport, peer verification and launch hygiene (candidate, behind the
//! `windows-review` feature, never on by default).
//!
//! Peer identity: a local-only named pipe that is the first and only instance, with a
//! protected DACL for the current user and an effective ACL that is read back and checked.
//! A connecting client must be the child the reviewer launched (process id from the OS,
//! retained process handle still running), with the same token user and logon session.
//! All `unsafe` lives in the `ridge-winpipe` crate.
//!
//! Isolation (worker): the worker has no console (DETACHED_PROCESS), starts in its own process
//! group and receives only its private stdin pipe. **Filesystem and network access are NOT
//! restricted on Windows.** A process running as the same user can still open files the
//! worker's user can. That is why Windows review is off unless this feature is compiled in.
use super::*;
use ridge_winpipe::{PipeIo, PipeServer};
use std::{
    io::{Read, Write},
    os::windows::{
        io::{AsHandle, OwnedHandle},
        process::CommandExt,
    },
    process::{Child, Command, Stdio},
    time::{Duration, Instant},
};

pub const MAX_REJECTED: u32 = 8;
const DETACHED_PROCESS: u32 = 0x0000_0008;
const CREATE_NEW_PROCESS_GROUP: u32 = 0x0000_0200;

/// The retained handle of the launched child. While it is held its process id cannot be reused.
pub enum Hold {
    None,
    Held(OwnedHandle),
    /// Duplicating the handle failed, so the child's identity cannot be pinned. Nothing matches.
    Failed,
}
impl Hold {
    pub fn none() -> Self {
        Self::None
    }
}
pub fn hold(child: &Child) -> Hold {
    match child.as_handle().try_clone_to_owned() {
        Ok(handle) => Hold::Held(handle),
        Err(_) => Hold::Failed,
    }
}

pub struct Listener {
    server: PipeServer,
}
impl Listener {
    pub fn bind() -> Result<Self, ReviewError> {
        let name = format!("ridge-review-{}", hex(&random::<16>()?));
        Ok(Self {
            server: PipeServer::create(&name)?,
        })
    }
    pub fn name(&self) -> String {
        self.server.name().to_owned()
    }
    /// Wait for the expected process. Everything else is dropped unanswered and counted.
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
            let left = end.saturating_duration_since(Instant::now());
            if left.is_zero() {
                return Err(ReviewError::Timeout);
            }
            self.server.accept(left)?;
            let held = match &expected.hold {
                Hold::None => Some(None),
                Hold::Held(h) => Some(Some(h.as_handle())),
                Hold::Failed => None,
            };
            let verified = held.is_some_and(|h| self.server.verify_client(expected.pid, h).is_ok());
            let mut stream = Stream {
                io: self.server.io(),
                deadline: io_deadline,
                server_side: true,
            };
            if verified && authenticate(&mut stream).is_ok() {
                return Ok(stream);
            }
            drop(stream); // disconnects the rejected client
            rejected += 1;
            if rejected >= MAX_REJECTED {
                return Err(ReviewError::Rejected);
            }
        }
    }
}

/// Every read and write is bounded by `deadline`.
pub struct Stream {
    io: PipeIo,
    deadline: Duration,
    server_side: bool,
}
impl Drop for Stream {
    fn drop(&mut self) {
        if self.server_side {
            self.io.disconnect();
        }
    }
}
/// Adapter that gives `read_frame` and `write_frame` a `Read` and `Write` with deadlines.
pub struct Deadlined<'a> {
    io: &'a PipeIo,
    deadline: Duration,
}
impl Read for Deadlined<'_> {
    fn read(&mut self, buf: &mut [u8]) -> std::io::Result<usize> {
        self.io.read_some(buf, self.deadline)
    }
}
impl Write for Deadlined<'_> {
    fn write(&mut self, buf: &[u8]) -> std::io::Result<usize> {
        self.io.write_all(buf, self.deadline)?;
        Ok(buf.len())
    }
    fn flush(&mut self) -> std::io::Result<()> {
        Ok(())
    }
}
impl Stream {
    pub fn recv(&mut self) -> Result<Map<String, Value>, ReviewError> {
        read_frame(&mut self.raw())
    }
    pub fn send(&mut self, value: &Value) -> Result<(), ReviewError> {
        write_frame(&mut self.raw(), value)
    }
    /// Raw access for tests that must send malformed bytes.
    pub fn raw(&mut self) -> Deadlined<'_> {
        Deadlined {
            io: &self.io,
            deadline: self.deadline,
        }
    }
}
pub fn connect(name: &str, wait: Duration) -> Result<Stream, ReviewError> {
    let io = ridge_winpipe::connect(name, wait.min(Duration::from_secs(10)))?;
    Ok(Stream {
        io,
        deadline: wait,
        server_side: false,
    })
}

/// Start the worker with no console and only a private stdin pipe. Rust passes just the
/// standard handles it was given to the child. The worker's output is discarded.
pub fn spawn_worker(exe: &std::path::Path, args: &[&std::ffi::OsStr]) -> std::io::Result<Child> {
    Command::new(exe)
        .args(args)
        .stdin(Stdio::piped())
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .creation_flags(DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP)
        .spawn()
}

pub fn harden_reviewer() -> Result<(), ReviewError> {
    Ok(())
}
pub fn harden_worker() -> Result<(), ReviewError> {
    Ok(())
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Isolation {
    pub filesystem: bool,
    pub network: bool,
}
/// Reports honestly that nothing is enforced. Reaching this on Windows means the candidate
/// feature was compiled in on purpose.
pub fn isolate_worker() -> Result<Isolation, ReviewError> {
    Ok(Isolation {
        filesystem: false,
        network: false,
    })
}
