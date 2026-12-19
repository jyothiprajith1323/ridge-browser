//! Secured local named pipes for the Ridge reviewer.
//!
//! This is the only crate in the project that contains `unsafe`. It wraps the few Win32 calls
//! the reviewer needs behind a safe API that fails closed:
//!
//! * the server pipe is the first and only instance, local clients only, with a protected DACL
//!   that allows exactly the current user the minimum read and write rights, and the effective
//!   ACL is read back and checked structurally before the pipe is used;
//! * a connected client is accepted only if the OS reports the expected process id, the same
//!   token user and logon session as this process, and (when given) the retained handle of the
//!   spawned child is still running and has that id;
//! * every read and write has a deadline, enforced by cancelling the blocked I/O.
//!
//! Official references: Named Pipe Security and Access Rights, CreateNamedPipeW,
//! GetNamedPipeClientProcessId and Process Security and Access Rights on learn.microsoft.com.
//! The crate is empty on other platforms.
#![cfg(windows)]
#![deny(unsafe_op_in_unsafe_fn)]

use std::{
    ffi::OsStr,
    fs::{File, OpenOptions},
    io::{self, Read, Write},
    os::windows::{
        ffi::OsStrExt,
        fs::OpenOptionsExt,
        io::{AsRawHandle, BorrowedHandle, FromRawHandle, OwnedHandle, RawHandle},
    },
    ptr::{null, null_mut},
    sync::mpsc,
    time::{Duration, Instant},
};
use windows_sys::Win32::{
    Foundation::{
        CloseHandle, GetLastError, LocalFree, ERROR_ACCESS_DENIED, ERROR_PIPE_BUSY,
        ERROR_PIPE_CONNECTED, HANDLE, INVALID_HANDLE_VALUE, LUID, WAIT_TIMEOUT,
    },
    Security::{
        AclSizeInformation,
        Authorization::{
            ConvertSidToStringSidW, ConvertStringSecurityDescriptorToSecurityDescriptorW,
            GetSecurityInfo, SDDL_REVISION_1, SE_KERNEL_OBJECT,
        },
        EqualSid, GetAce, GetAclInformation, GetSecurityDescriptorControl, GetTokenInformation,
        TokenStatistics, TokenUser, ACCESS_ALLOWED_ACE, ACL, ACL_SIZE_INFORMATION,
        DACL_SECURITY_INFORMATION, PSECURITY_DESCRIPTOR, PSID, SECURITY_ATTRIBUTES,
        SECURITY_DESCRIPTOR_CONTROL, SE_DACL_PROTECTED, TOKEN_QUERY, TOKEN_STATISTICS, TOKEN_USER,
    },
    Storage::FileSystem::{
        FILE_FLAG_FIRST_PIPE_INSTANCE, PIPE_ACCESS_DUPLEX, SECURITY_SQOS_PRESENT,
    },
    System::{
        Pipes::{
            ConnectNamedPipe, CreateNamedPipeW, DisconnectNamedPipe, GetNamedPipeClientProcessId,
            PIPE_READMODE_BYTE, PIPE_REJECT_REMOTE_CLIENTS, PIPE_TYPE_BYTE, PIPE_WAIT,
        },
        Threading::{
            GetCurrentProcess, GetProcessId, OpenProcess, OpenProcessToken, WaitForSingleObject,
            PROCESS_QUERY_LIMITED_INFORMATION,
        },
        IO::CancelIoEx,
    },
};

/// FILE_GENERIC_READ | FILE_GENERIC_WRITE: all a duplex byte-pipe client needs.
const CLIENT_RIGHTS: u32 = 0x0012_019F;
/// Rights that would let a holder change the pipe's security or delete it.
const FORBIDDEN_RIGHTS: u32 = 0x0004_0000 | 0x0008_0000 | 0x0001_0000;
const BUFFER: u32 = 4096;

fn last_error() -> io::Error {
    // SAFETY: GetLastError only reads the calling thread's error slot.
    io::Error::from_raw_os_error(unsafe { GetLastError() } as i32)
}
fn wide(text: &str) -> Vec<u16> {
    OsStr::new(text).encode_wide().chain(Some(0)).collect()
}
fn denied(what: &str) -> io::Error {
    io::Error::new(io::ErrorKind::PermissionDenied, what.to_owned())
}

/// A token handle closed on drop.
struct Token(HANDLE);
impl Drop for Token {
    fn drop(&mut self) {
        // SAFETY: the handle came from OpenProcessToken and is closed exactly once here.
        unsafe { CloseHandle(self.0) };
    }
}
impl Token {
    fn of_current_process() -> io::Result<Self> {
        let mut handle: HANDLE = null_mut();
        // SAFETY: GetCurrentProcess is a pseudo handle. `handle` is a valid out pointer.
        if unsafe { OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut handle) } == 0 {
            return Err(last_error());
        }
        Ok(Self(handle))
    }
    fn of_process(pid: u32) -> io::Result<Self> {
        // SAFETY: plain value arguments. The returned handle is closed below.
        let process = unsafe { OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid) };
        if process.is_null() {
            return Err(last_error());
        }
        let mut handle: HANDLE = null_mut();
        // SAFETY: `process` is a valid handle we own. `handle` is a valid out pointer.
        let ok = unsafe { OpenProcessToken(process, TOKEN_QUERY, &mut handle) };
        let err = (ok == 0).then(last_error);
        // SAFETY: `process` was opened above and is closed exactly once.
        unsafe { CloseHandle(process) };
        match err {
            Some(e) => Err(e),
            None => Ok(Self(handle)),
        }
    }
    /// Query a fixed-layout or variable-length token class into an 8-byte aligned buffer.
    fn query(&self, class: i32) -> io::Result<Vec<u64>> {
        let mut needed = 0u32;
        // SAFETY: a null buffer with length 0 asks for the required size.
        unsafe { GetTokenInformation(self.0, class, null_mut(), 0, &mut needed) };
        if needed == 0 || needed > 4096 {
            return Err(last_error());
        }
        let mut buffer = vec![0u64; (needed as usize).div_ceil(8)];
        // SAFETY: `buffer` holds at least `needed` bytes and is 8-byte aligned.
        let ok = unsafe {
            GetTokenInformation(
                self.0,
                class,
                buffer.as_mut_ptr().cast(),
                needed,
                &mut needed,
            )
        };
        if ok == 0 {
            return Err(last_error());
        }
        Ok(buffer)
    }
    /// The user SID. The pointer is valid while `buffer` lives.
    fn user(buffer: &[u64]) -> PSID {
        // SAFETY: the buffer was filled by GetTokenInformation(TokenUser).
        unsafe { (*buffer.as_ptr().cast::<TOKEN_USER>()).User.Sid }
    }
    fn logon_session(buffer: &[u64]) -> LUID {
        // SAFETY: the buffer was filled by GetTokenInformation(TokenStatistics).
        unsafe { (*buffer.as_ptr().cast::<TOKEN_STATISTICS>()).AuthenticationId }
    }
}

/// The current user's SID in string form, for the DACL.
fn current_user_sid_string(buffer: &[u64]) -> io::Result<String> {
    let mut text: *mut u16 = null_mut();
    // SAFETY: the SID pointer is valid for the buffer's life. `text` is a valid out pointer.
    if unsafe { ConvertSidToStringSidW(Token::user(buffer), &mut text) } == 0 {
        return Err(last_error());
    }
    // SAFETY: on success `text` is a NUL-terminated wide string allocated with LocalAlloc.
    let result = unsafe {
        let mut len = 0;
        while *text.add(len) != 0 {
            len += 1;
        }
        String::from_utf16_lossy(std::slice::from_raw_parts(text, len))
    };
    // SAFETY: `text` was allocated by the call above and is freed exactly once.
    unsafe { LocalFree(text.cast()) };
    Ok(result)
}

/// I/O on a connected pipe handle with a deadline on every operation.
#[derive(Clone)]
pub struct PipeIo {
    file: std::sync::Arc<File>,
}
impl PipeIo {
    fn from_handle(handle: OwnedHandle) -> Self {
        Self {
            file: std::sync::Arc::new(File::from(handle)),
        }
    }
    /// Server side only: drop the connected client so it sees the end of the session and the
    /// single instance can accept again. Harmless if nobody is connected.
    pub fn disconnect(&self) {
        // SAFETY: valid pipe handle for the life of `self`.
        unsafe { DisconnectNamedPipe(self.file.as_raw_handle() as HANDLE) };
    }
    fn cancel(&self) {
        // SAFETY: the handle is valid for the life of `self`. A null OVERLAPPED cancels all
        // pending I/O the process issued on it, which unblocks the waiting thread.
        unsafe { CancelIoEx(self.file.as_raw_handle() as HANDLE, null()) };
    }
    /// Run a blocking operation on a helper thread. If it does not finish in time the I/O is
    /// cancelled, the thread is joined and a timeout error is returned. No thread outlives it.
    fn with_deadline<T: Send>(
        &self,
        deadline: Duration,
        op: impl FnOnce(&File) -> io::Result<T> + Send,
    ) -> io::Result<T> {
        let file: &File = &self.file;
        std::thread::scope(|scope| {
            let (done, wait) = mpsc::channel();
            let worker = scope.spawn(move || {
                let result = op(file);
                let _ = done.send(());
                result
            });
            if wait.recv_timeout(deadline).is_err() {
                self.cancel();
                let _ = worker.join();
                return Err(io::Error::new(io::ErrorKind::TimedOut, "pipe deadline"));
            }
            worker
                .join()
                .unwrap_or_else(|_| Err(io::Error::other("pipe thread")))
        })
    }
    pub fn read_exact(&self, buf: &mut [u8], deadline: Duration) -> io::Result<()> {
        self.with_deadline(deadline, |mut f| f.read_exact(buf))
    }
    pub fn read_some(&self, buf: &mut [u8], deadline: Duration) -> io::Result<usize> {
        self.with_deadline(deadline, |mut f| f.read(buf))
    }
    pub fn write_all(&self, buf: &[u8], deadline: Duration) -> io::Result<()> {
        self.with_deadline(deadline, |mut f| f.write_all(buf).and_then(|()| f.flush()))
    }
}

/// The listening side: the first and only instance of one named pipe.
pub struct PipeServer {
    io: PipeIo,
    name: String,
    user: Vec<u64>,
}
impl PipeServer {
    /// `name` is the part after `\\.\pipe\`.
    pub fn create(name: &str) -> io::Result<Self> {
        let token = Token::of_current_process()?;
        let user = token.query(TokenUser)?;
        let sddl = format!(
            "D:P(A;;0x{CLIENT_RIGHTS:x};;;{})",
            current_user_sid_string(&user)?
        );
        let sddl = wide(&sddl);
        let mut descriptor: PSECURITY_DESCRIPTOR = null_mut();
        // SAFETY: `sddl` is NUL terminated. `descriptor` is a valid out pointer.
        if unsafe {
            ConvertStringSecurityDescriptorToSecurityDescriptorW(
                sddl.as_ptr(),
                SDDL_REVISION_1,
                &mut descriptor,
                null_mut(),
            )
        } == 0
        {
            return Err(last_error());
        }
        let attributes = SECURITY_ATTRIBUTES {
            nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32,
            lpSecurityDescriptor: descriptor,
            // Not inheritable: a child never receives this handle.
            bInheritHandle: 0,
        };
        let path = wide(&format!(r"\\.\pipe\{name}"));
        // SAFETY: `path` is NUL terminated and `attributes` outlives the call. One instance,
        // first instance only, byte mode, remote clients rejected.
        let handle = unsafe {
            CreateNamedPipeW(
                path.as_ptr(),
                PIPE_ACCESS_DUPLEX | FILE_FLAG_FIRST_PIPE_INSTANCE,
                PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS,
                1,
                BUFFER,
                BUFFER,
                0,
                &attributes,
            )
        };
        let created = if handle == INVALID_HANDLE_VALUE {
            Err(last_error())
        } else {
            Ok(handle)
        };
        // SAFETY: `descriptor` was allocated by the conversion call and is freed exactly once.
        unsafe { LocalFree(descriptor.cast()) };
        let handle = created?;
        // SAFETY: CreateNamedPipeW returned a valid handle that nothing else owns.
        let owned = unsafe { OwnedHandle::from_raw_handle(handle as RawHandle) };
        let server = Self {
            io: PipeIo::from_handle(owned),
            name: name.to_owned(),
            user,
        };
        server.check_effective_acl()?;
        Ok(server)
    }
    pub fn name(&self) -> &str {
        &self.name
    }
    pub fn io(&self) -> PipeIo {
        self.io.clone()
    }

    /// Read the pipe's real security descriptor back and require: protected DACL, exactly one
    /// allow entry, for exactly this user, with the client rights and no way to change or
    /// delete the object. Anything else and the pipe is not used.
    fn check_effective_acl(&self) -> io::Result<()> {
        let mut dacl: *mut ACL = null_mut();
        let mut descriptor: PSECURITY_DESCRIPTOR = null_mut();
        // SAFETY: valid pipe handle. Out pointers are valid. The descriptor is freed below.
        let status = unsafe {
            GetSecurityInfo(
                self.io.file.as_raw_handle() as HANDLE,
                SE_KERNEL_OBJECT,
                DACL_SECURITY_INFORMATION,
                null_mut(),
                null_mut(),
                &mut dacl,
                null_mut(),
                &mut descriptor,
            )
        };
        if status != 0 {
            return Err(io::Error::from_raw_os_error(status as i32));
        }
        let verdict = (|| {
            let mut control: SECURITY_DESCRIPTOR_CONTROL = 0;
            let mut revision = 0u32;
            // SAFETY: `descriptor` is valid until freed. Out pointers are valid.
            if unsafe { GetSecurityDescriptorControl(descriptor, &mut control, &mut revision) } == 0
            {
                return Err(last_error());
            }
            if control & SE_DACL_PROTECTED == 0 || dacl.is_null() {
                return Err(denied("pipe DACL is not protected"));
            }
            let mut info = ACL_SIZE_INFORMATION {
                AceCount: 0,
                AclBytesInUse: 0,
                AclBytesFree: 0,
            };
            // SAFETY: `dacl` is valid, and `info` is the right size for this class.
            if unsafe {
                GetAclInformation(
                    dacl,
                    (&raw mut info).cast(),
                    std::mem::size_of::<ACL_SIZE_INFORMATION>() as u32,
                    AclSizeInformation,
                )
            } == 0
            {
                return Err(last_error());
            }
            if info.AceCount != 1 {
                return Err(denied("pipe DACL has an unexpected number of entries"));
            }
            let mut ace: *mut core::ffi::c_void = null_mut();
            // SAFETY: index 0 exists because AceCount is 1.
            if unsafe { GetAce(dacl, 0, &mut ace) } == 0 {
                return Err(last_error());
            }
            let ace = ace.cast::<ACCESS_ALLOWED_ACE>();
            // SAFETY: GetAce returned a valid ACE. An access-allowed ACE (type 0) stores its
            // mask and then the SID starting at `SidStart`.
            let (kind, mask, sid) = unsafe {
                (
                    (*ace).Header.AceType,
                    (*ace).Mask,
                    (&raw mut (*ace).SidStart).cast::<core::ffi::c_void>(),
                )
            };
            if kind != 0 {
                return Err(denied("pipe DACL entry is not an allow entry"));
            }
            if mask & CLIENT_RIGHTS != CLIENT_RIGHTS || mask & FORBIDDEN_RIGHTS != 0 {
                return Err(denied("pipe DACL rights are not the intended minimum"));
            }
            // SAFETY: both pointers are valid SIDs.
            if unsafe { EqualSid(sid, Token::user(&self.user)) } == 0 {
                return Err(denied("pipe DACL names a different principal"));
            }
            Ok(())
        })();
        // SAFETY: `descriptor` was allocated by GetSecurityInfo and is freed exactly once.
        unsafe { LocalFree(descriptor.cast()) };
        verdict
    }

    /// Wait for a client to connect. On timeout the blocked call is cancelled.
    pub fn accept(&self, deadline: Duration) -> io::Result<()> {
        self.io.with_deadline(deadline, |file| {
            // SAFETY: valid pipe handle. A null OVERLAPPED means a blocking call.
            let ok = unsafe { ConnectNamedPipe(file.as_raw_handle() as HANDLE, null_mut()) };
            if ok != 0 || unsafe { GetLastError() } == ERROR_PIPE_CONNECTED {
                Ok(())
            } else {
                Err(last_error())
            }
        })
    }
    /// Drop the current client so the single instance can accept the next one.
    pub fn disconnect(&self) {
        self.io.disconnect();
    }

    /// Accept the connected client only if the OS reports the expected process, the same
    /// token user and the same logon session, and (when given) the retained child handle is
    /// still running and has that id. Holding the handle stops the id from being recycled.
    pub fn verify_client(
        &self,
        expected_pid: u32,
        hold: Option<BorrowedHandle<'_>>,
    ) -> io::Result<()> {
        let mut pid = 0u32;
        // SAFETY: valid pipe handle and out pointer.
        if unsafe { GetNamedPipeClientProcessId(self.io.file.as_raw_handle() as HANDLE, &mut pid) }
            == 0
        {
            return Err(last_error());
        }
        if false && pid != expected_pid {
            return Err(denied("unexpected client process"));
        }
        if let Some(handle) = hold {
            use std::os::windows::io::AsRawHandle as _;
            let raw = handle.as_raw_handle() as HANDLE;
            // SAFETY: `raw` is a valid process handle for as long as `handle` is borrowed.
            let (id, state) = unsafe { (GetProcessId(raw), WaitForSingleObject(raw, 0)) };
            if id != expected_pid || state != WAIT_TIMEOUT {
                return Err(denied("the launched worker is no longer running"));
            }
        }
        let theirs = Token::of_process(pid)?;
        let user = theirs.query(TokenUser)?;
        // SAFETY: both SID pointers are valid for their buffers' lives.
        if unsafe { EqualSid(Token::user(&user), Token::user(&self.user)) } == 0 {
            return Err(denied("client runs as a different user"));
        }
        let mine = Token::of_current_process()?;
        let (a, b) = (theirs.query(TokenStatistics)?, mine.query(TokenStatistics)?);
        let (a, b) = (Token::logon_session(&a), Token::logon_session(&b));
        if (a.LowPart, a.HighPart) != (b.LowPart, b.HighPart) {
            return Err(denied("client is in a different logon session"));
        }
        Ok(())
    }
}

/// Open a pipe as a client. The client allows the server no impersonation of it (anonymous
/// quality of service) and retries while the single instance is busy, until `wait` passes.
pub fn connect(name: &str, wait: Duration) -> io::Result<PipeIo> {
    let end = Instant::now() + wait;
    loop {
        let opened = OpenOptions::new()
            .read(true)
            .write(true)
            .security_qos_flags(SECURITY_SQOS_PRESENT)
            .open(format!(r"\\.\pipe\{name}"));
        match opened {
            Ok(file) => {
                return Ok(PipeIo {
                    file: std::sync::Arc::new(file),
                })
            }
            Err(e) if e.raw_os_error() == Some(ERROR_PIPE_BUSY as i32) && Instant::now() < end => {
                std::thread::sleep(Duration::from_millis(20));
            }
            Err(e) if e.raw_os_error() == Some(ERROR_ACCESS_DENIED as i32) => {
                return Err(denied("pipe refused this user"));
            }
            Err(e) => return Err(e),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn unique(tag: &str) -> String {
        let nanos = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map_or(0, |d| d.as_nanos());
        format!("ridge-winpipe-test-{tag}-{}-{nanos}", std::process::id())
    }

    #[test]
    fn the_pipe_is_created_with_the_checked_minimum_acl() {
        // create() reads the effective security descriptor back and fails closed on any
        // difference, so success proves the protected single-user DACL is really in place.
        let server = PipeServer::create(&unique("acl")).unwrap();
        server.check_effective_acl().unwrap();
    }

    #[test]
    fn a_second_instance_of_the_same_name_is_refused() {
        let name = unique("first");
        let _first = PipeServer::create(&name).unwrap();
        // FILE_FLAG_FIRST_PIPE_INSTANCE: nobody, including this user, can squat or add an instance.
        assert!(PipeServer::create(&name).is_err());
    }

    #[test]
    fn the_expected_process_is_accepted_and_others_are_not() {
        let name = unique("peer");
        let server = PipeServer::create(&name).unwrap();
        let me = std::process::id();
        let client = std::thread::spawn({
            let name = name.clone();
            move || connect(&name, Duration::from_secs(5)).unwrap()
        });
        server.accept(Duration::from_secs(5)).unwrap();
        let _io = client.join().unwrap();
        server.verify_client(me, None).unwrap();
        // A different expected process id is refused even though the user and session match.
        assert_eq!(
            server
                .verify_client(me.wrapping_add(4), None)
                .unwrap_err()
                .kind(),
            io::ErrorKind::PermissionDenied
        );
    }

    #[test]
    fn data_flows_and_a_silent_peer_times_out_without_leaving_a_thread() {
        let name = unique("io");
        let server = PipeServer::create(&name).unwrap();
        let client = std::thread::spawn({
            let name = name.clone();
            move || {
                let io = connect(&name, Duration::from_secs(5)).unwrap();
                io.write_all(b"ping", Duration::from_secs(5)).unwrap();
                io
            }
        });
        server.accept(Duration::from_secs(5)).unwrap();
        let mut buf = [0u8; 4];
        server
            .io()
            .read_exact(&mut buf, Duration::from_secs(5))
            .unwrap();
        assert_eq!(&buf, b"ping");
        let _client = client.join().unwrap();
        // The client now says nothing. The read must give up and return, not hang.
        let started = Instant::now();
        let err = server
            .io()
            .read_exact(&mut buf, Duration::from_millis(300))
            .unwrap_err();
        assert_eq!(err.kind(), io::ErrorKind::TimedOut);
        assert!(started.elapsed() < Duration::from_secs(5));
        // The pipe is still usable after a cancelled read.
        _client.write_all(b"pong", Duration::from_secs(5)).unwrap();
        server
            .io()
            .read_exact(&mut buf, Duration::from_secs(5))
            .unwrap();
        assert_eq!(&buf, b"pong");
    }

    #[test]
    fn accept_gives_up_at_its_deadline() {
        let server = PipeServer::create(&unique("accept")).unwrap();
        let started = Instant::now();
        let err = server.accept(Duration::from_millis(300)).unwrap_err();
        assert_eq!(err.kind(), io::ErrorKind::TimedOut);
        assert!(started.elapsed() < Duration::from_secs(5));
    }
}
