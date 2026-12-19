//! Linux endpoint and peer verification. This is the only platform-specific part.
//!
//! Trust model, in order: a private 0700 directory holds one Unix socket. A connecting peer must
//! have the reviewer's uid and the pid of the child the reviewer launched (SO_PEERCRED), then
//! prove knowledge of a fresh 256-bit session secret by HMAC-SHA256 over a reviewer nonce. The
//! secret travels once, over the child's private stdin pipe. Same-user processes can still
//! attack each other by other means (ptrace, the shared terminal, a writable database), which
//! docs/storage.md lists. This is a developer preview, not a production boundary.
use super::*;
use crate::store::{JobError, Lease, State, Store};
use hmac::{Hmac, Mac};
use serde_json::json;
use std::{
    fs,
    io::IsTerminal,
    os::unix::{
        fs::{DirBuilderExt, MetadataExt, PermissionsExt},
        net::{UnixListener, UnixStream},
    },
    path::{Path, PathBuf},
    process::{Child, Command, Stdio},
    sync::{mpsc, Arc},
    time::{Duration, Instant},
};

type Mac256 = Hmac<Sha256>;
const AUTH_TAG: &[u8] = b"ridge.review.v1.auth";
const MAX_REJECTED: u32 = 8;

pub fn available() -> bool {
    true
}

#[derive(Clone, Copy, Debug)]
pub struct Config {
    /// How long a decision stays valid after the request.
    pub ttl: Duration,
    /// Deadline for each read or write on an accepted connection.
    pub io_deadline: Duration,
    /// How long to wait for the expected peer to connect and authenticate.
    pub accept_deadline: Duration,
    /// Extra worker lease beyond the decision window.
    pub lease_slack: Duration,
}
impl Default for Config {
    fn default() -> Self {
        Self {
            ttl: Duration::from_secs(60),
            io_deadline: Duration::from_secs(10),
            accept_deadline: Duration::from_secs(10),
            lease_slack: Duration::from_secs(30),
        }
    }
}

/// Which process may talk to this reviewer, and the secret it was given.
pub struct Expected {
    pub pid: u32,
    pub secret: [u8; 32],
}

pub enum Verdict {
    Approve,
    Deny,
}
/// Fields shown to the human. All come from the reviewer's own database read and the request,
/// never from worker prose. The payload is escaped and truncated.
#[derive(Debug, Clone)]
pub struct View {
    pub job: u64,
    pub state: &'static str,
    pub fence: u64,
    pub revision: u64,
    pub operation: String,
    pub payload: String,
    pub payload_digest: String,
    pub policy: u32,
    pub expires_in_s: u64,
    /// The human must type `approve <confirm>`. Fresh per request.
    pub confirm: String,
}
pub trait Decider {
    fn decide(&mut self, view: &View) -> Verdict;
}
impl<F: FnMut(&View) -> Verdict> Decider for F {
    fn decide(&mut self, view: &View) -> Verdict {
        self(view)
    }
}

#[derive(Debug, Default, Clone, PartialEq, Eq)]
pub struct Summary {
    pub approved: u32,
    pub denied: u32,
    pub expired: u32,
    pub refused: u32,
    pub executed: u32,
}

pub struct Reviewer {
    store: Store,
    clock: Arc<dyn Clock>,
    cfg: Config,
    table: ApprovalTable,
    listener: UnixListener,
    dir: PathBuf,
    session: [u8; 16],
}
impl Drop for Reviewer {
    fn drop(&mut self) {
        let _ = fs::remove_file(self.dir.join("s"));
        let _ = fs::remove_dir(&self.dir);
    }
}

impl Reviewer {
    pub fn bind(store: Store, clock: Arc<dyn Clock>, cfg: Config) -> Result<Self, ReviewError> {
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
        Ok(Self {
            store,
            clock,
            cfg,
            table: ApprovalTable::default(),
            listener,
            dir,
            session: random()?,
        })
    }
    pub fn endpoint(&self) -> PathBuf {
        self.dir.join("s")
    }
    pub fn config(&self) -> Config {
        self.cfg
    }
    fn label(&self) -> String {
        hex(&self.session)
    }
    pub fn pending_approvals(&self) -> usize {
        self.table.pending()
    }

    /// Start the trusted worker. The secret goes only into its stdin pipe. The worker's stdin is
    /// never the human's terminal, and its output is discarded.
    pub fn launch(
        &self,
        exe: &Path,
        db: &Path,
        job: i64,
    ) -> Result<(Child, Expected), ReviewError> {
        let secret: [u8; 32] = random()?;
        let mut child = Command::new(exe)
            .arg("worker-session")
            .arg(db)
            .arg(job.to_string())
            .stdin(Stdio::piped())
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .spawn()?;
        let lease_ms = (self.cfg.ttl + self.cfg.lease_slack).as_millis() as u64;
        let boot = json!({
            "endpoint": self.endpoint().to_str().ok_or(ReviewError::Io("endpoint path".into()))?,
            "secret": hex(&secret),
            "ttl_ms": self.cfg.ttl.as_millis() as u64,
            "lease_ms": lease_ms,
        });
        let sent = child
            .stdin
            .take()
            .ok_or(ReviewError::Io("worker stdin".into()))
            .and_then(|mut pipe| write_frame(&mut pipe, &boot));
        if let Err(e) = sent {
            let _ = child.kill();
            let _ = child.wait();
            return Err(e);
        }
        let pid = child.id();
        Ok((child, Expected { pid, secret }))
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

    /// Wait for the expected peer. Wrong-identity and wrong-secret connections are dropped and
    /// counted, never served. Gives up at the deadline or after too many rejections.
    fn accept(&self, expected: &Expected) -> Result<UnixStream, ReviewError> {
        let end = Instant::now() + self.cfg.accept_deadline;
        let mut rejected = 0;
        loop {
            match self.listener.accept() {
                Ok((mut stream, _)) => {
                    stream.set_nonblocking(false)?;
                    stream.set_read_timeout(Some(self.cfg.io_deadline))?;
                    stream.set_write_timeout(Some(self.cfg.io_deadline))?;
                    if Self::peer_ok(&stream, expected.pid)
                        && self.authenticate(&mut stream, &expected.secret).is_ok()
                    {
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
    fn authenticate(&self, stream: &mut UnixStream, secret: &[u8; 32]) -> Result<(), ReviewError> {
        let nonce: [u8; 16] = random()?;
        write_frame(stream, &json!({"t": "challenge", "nonce": hex(&nonce)}))?;
        let frame = read_frame(stream)?;
        let frame = exact(&frame, &["t", "mac"])?;
        let mac: [u8; 32] = unhex(text(frame, "mac")?).ok_or(ReviewError::Protocol("mac"))?;
        let mut check = Mac256::new_from_slice(secret).map_err(|_| ReviewError::Protocol("key"))?;
        check.update(AUTH_TAG);
        check.update(&nonce);
        check
            .verify_slice(&mac)
            .map_err(|_| ReviewError::Protocol("authentication"))?;
        write_frame(stream, &json!({"t": "ok"}))
    }

    /// Serve the one expected worker until it finishes or fails. Whatever happens, every
    /// approval still held is discarded: nothing outlives the session.
    pub fn serve(
        &mut self,
        expected: &Expected,
        decider: &mut dyn Decider,
    ) -> Result<Summary, ReviewError> {
        let result = self.serve_session(expected, decider);
        self.table.clear();
        result
    }
    fn serve_session(
        &mut self,
        expected: &Expected,
        decider: &mut dyn Decider,
    ) -> Result<Summary, ReviewError> {
        let mut stream = self.accept(expected)?;
        let mut summary = Summary::default();
        loop {
            let frame = match read_frame(&mut stream) {
                Ok(f) => f,
                Err(ReviewError::Closed) => return Ok(summary),
                Err(e) => {
                    let _ =
                        write_frame(&mut stream, &json!({"t": "refused", "reason": "protocol"}));
                    return Err(e);
                }
            };
            let outcome = match text(&frame, "t") {
                Ok("request") => self.request(&frame, decider, &mut stream, &mut summary),
                Ok("execute") => self.execute(&frame, &mut stream, &mut summary),
                _ => Err(ReviewError::Protocol("message type")),
            };
            if let Err(e) = outcome {
                let _ = write_frame(&mut stream, &json!({"t": "refused", "reason": "protocol"}));
                return Err(e);
            }
        }
    }

    fn note(&mut self, job: Option<u64>, event: &'static str) -> Result<(), ReviewError> {
        let label = self.label();
        self.store
            .note(&label, job.map(|j| j as i64), event)
            .map_err(|e| ReviewError::Store(e.to_string()))
    }

    fn request(
        &mut self,
        frame: &Map<String, Value>,
        decider: &mut dyn Decider,
        stream: &mut UnixStream,
        summary: &mut Summary,
    ) -> Result<(), ReviewError> {
        let mut keys = vec!["t"];
        keys.extend(FIELD_KEYS);
        let fields = Fields::parse(exact(frame, &keys)?)?;
        let deny = |this: &mut Self,
                    stream: &mut UnixStream,
                    summary: &mut Summary,
                    reason: &str,
                    event: &'static str| {
            summary.denied += 1;
            this.note(Some(fields.job), event)?;
            write_frame(
                stream,
                &json!({"t": "decision", "granted": false, "reason": reason}),
            )
        };
        let snapshot = i64::try_from(fields.job)
            .ok()
            .and_then(|j| self.store.snapshot(j).ok());
        let valid = fields.operation == OPERATION
            && snapshot.as_ref().is_some_and(|s| {
                s.state == State::AwaitingApproval
                    && s.lease_live
                    && s.fence as u64 == fields.fence
                    && s.revision as u64 == fields.revision
                    && s.owner == Some(fields.owner)
            });
        let Some(snapshot) = snapshot.filter(|_| valid) else {
            return deny(self, stream, summary, "invalid", "review.denied");
        };
        self.note(Some(fields.job), "review.requested")?;
        let approval: [u8; 16] = random()?;
        let expires_ms = self.clock.now_ms() + self.cfg.ttl.as_millis() as u64;
        let binding = Binding {
            session: self.session,
            job: fields.job,
            owner: fields.owner,
            fence: fields.fence,
            revision: fields.revision,
            operation: fields.operation.clone(),
            payload: payload_digest(&fields.payload),
            policy: POLICY_VERSION,
            expires_ms,
            approval,
        };
        let view = View {
            job: fields.job,
            state: snapshot.state.label(),
            fence: fields.fence,
            revision: fields.revision,
            operation: fields.operation.clone(),
            payload: escape(&fields.payload),
            payload_digest: hex(&binding.payload),
            policy: POLICY_VERSION,
            expires_in_s: self.cfg.ttl.as_secs(),
            confirm: hex(&approval[..4]),
        };
        let verdict = decider.decide(&view);
        if self.clock.now_ms() > expires_ms {
            summary.expired += 1;
            self.note(Some(fields.job), "review.expired")?;
            return write_frame(
                stream,
                &json!({"t": "decision", "granted": false, "reason": "expired"}),
            );
        }
        if matches!(verdict, Verdict::Deny) {
            return deny(self, stream, summary, "denied", "review.denied");
        }
        if self.table.issue(&binding).is_err() {
            return deny(self, stream, summary, "busy", "review.denied");
        }
        summary.approved += 1;
        write_frame(
            stream,
            &json!({"t": "decision", "granted": true, "id": hex(&approval)}),
        )
    }

    fn execute(
        &mut self,
        frame: &Map<String, Value>,
        stream: &mut UnixStream,
        summary: &mut Summary,
    ) -> Result<(), ReviewError> {
        let mut keys = vec!["t", "id"];
        keys.extend(FIELD_KEYS);
        let frame = exact(frame, &keys)?;
        let id: [u8; 16] = unhex(text(frame, "id")?).ok_or(ReviewError::Protocol("approval id"))?;
        let fields = Fields::parse(frame)?;
        let session = self.session;
        let now = self.clock.now_ms();
        // Atomic and single use: the entry is removed before anything is compared.
        let taken = self.table.consume(id, now, |expires_ms| {
            Binding {
                session,
                job: fields.job,
                owner: fields.owner,
                fence: fields.fence,
                revision: fields.revision,
                operation: fields.operation.clone(),
                payload: payload_digest(&fields.payload),
                policy: POLICY_VERSION,
                expires_ms,
                approval: id,
            }
            .digest()
        });
        let job = Some(fields.job);
        let refusal = match taken {
            Ok(()) => None,
            Err(Refusal::Expired) => Some(("expired", "review.expired")),
            Err(_) => Some(("denied", "review.denied")),
        };
        if let Some((reason, event)) = refusal {
            summary.refused += 1;
            self.note(job, event)?;
            return write_frame(stream, &json!({"t": "refused", "reason": reason}));
        }
        // The worker may have lost the job meanwhile. The transition revalidates everything
        // in one transaction. Any failure discards the authorization for good.
        let label = self.label();
        let moved = i64::try_from(fields.job)
            .map_err(|_| JobError::Missing)
            .and_then(|j| {
                self.store.approve_resume(
                    &label,
                    j,
                    fields.fence as i64,
                    fields.revision as i64,
                    fields.owner,
                )
            });
        match moved {
            Ok(revision) => {
                summary.executed += 1;
                write_frame(stream, &json!({"t": "executed", "revision": revision}))
            }
            Err(_) => {
                summary.refused += 1;
                self.note(job, "review.failed")?;
                write_frame(stream, &json!({"t": "refused", "reason": "stale"}))
            }
        }
    }
}

fn escape(payload: &str) -> String {
    let mut out: String = payload
        .chars()
        .take(200)
        .flat_map(|c| {
            if c.is_ascii_graphic() || c == ' ' {
                vec![c]
            } else {
                c.escape_default().collect()
            }
        })
        .collect();
    if payload.chars().count() > 200 {
        out.push_str("...[truncated]");
    }
    out
}

/// The worker's side of the protocol. Real workers and tests use the same client.
pub struct Client {
    stream: UnixStream,
}
impl Client {
    /// `wait` bounds every read, so it must cover the human decision window.
    pub fn connect(
        endpoint: &Path,
        secret: &[u8; 32],
        wait: Duration,
    ) -> Result<Self, ReviewError> {
        let mut stream = UnixStream::connect(endpoint)?;
        stream.set_read_timeout(Some(wait))?;
        stream.set_write_timeout(Some(wait))?;
        let challenge = read_frame(&mut stream)?;
        let challenge = exact(&challenge, &["t", "nonce"])?;
        let nonce: [u8; 16] =
            unhex(text(challenge, "nonce")?).ok_or(ReviewError::Protocol("nonce"))?;
        let mut mac = Mac256::new_from_slice(secret).map_err(|_| ReviewError::Protocol("key"))?;
        mac.update(AUTH_TAG);
        mac.update(&nonce);
        let mac: [u8; 32] = mac.finalize().into_bytes().into();
        write_frame(&mut stream, &json!({"t": "auth", "mac": hex(&mac)}))?;
        let reply = read_frame(&mut stream)?;
        match text(&reply, "t") {
            Ok("ok") => Ok(Self { stream }),
            _ => Err(ReviewError::Refused("authentication".into())),
        }
    }
    /// Ok(Some(id)) when approved, Ok(None) when the reviewer did not grant it.
    pub fn request(&mut self, fields: &Fields) -> Result<Option<[u8; 16]>, ReviewError> {
        write_frame(&mut self.stream, &fields.to_json("request", None))?;
        let reply = read_frame(&mut self.stream)?;
        match (
            text(&reply, "t")?,
            reply.get("granted").and_then(Value::as_bool),
        ) {
            ("decision", Some(true)) => Ok(Some(
                unhex(text(&reply, "id")?).ok_or(ReviewError::Protocol("approval id"))?,
            )),
            ("decision", Some(false)) => Ok(None),
            _ => Err(ReviewError::Protocol("decision")),
        }
    }
    /// Present an approval. Returns the job revision after the reviewer moved it to running.
    pub fn execute(&mut self, id: [u8; 16], fields: &Fields) -> Result<u64, ReviewError> {
        write_frame(&mut self.stream, &fields.to_json("execute", Some(id)))?;
        let reply = read_frame(&mut self.stream)?;
        match text(&reply, "t")? {
            "executed" => number(&reply, "revision"),
            "refused" => Err(ReviewError::Refused(text(&reply, "reason")?.to_owned())),
            _ => Err(ReviewError::Protocol("execute reply")),
        }
    }
    /// For tests that must send malformed bytes.
    pub fn stream(&mut self) -> &mut UnixStream {
        &mut self.stream
    }
}

pub const EXIT_COMPLETED: i32 = 0;
pub const EXIT_DENIED: i32 = 4;
pub const EXIT_REVIEWER_GONE: i32 = 5;

/// The trusted worker. Bootstrap arrives on stdin, which must be a pipe from the reviewer, never
/// a terminal. It claims the job into awaiting_approval, asks for review, and only acts if the
/// reviewer moved the job to running. On any trouble it releases the job as interrupted.
pub fn worker_main(db: &Path, job: i64) -> i32 {
    match worker(db, job) {
        Ok(code) => code,
        Err(e) => {
            eprintln!("Worker stopped: {e}");
            1
        }
    }
}
fn worker(db: &Path, job: i64) -> Result<i32, Box<dyn std::error::Error>> {
    if std::io::stdin().is_terminal() {
        return Err("bootstrap must arrive on a private pipe".into());
    }
    let boot = read_frame(&mut std::io::stdin().lock())?;
    let boot = exact(&boot, &["endpoint", "secret", "ttl_ms", "lease_ms"])?;
    let secret: [u8; 32] = unhex(text(boot, "secret")?).ok_or("secret")?;
    let endpoint = PathBuf::from(text(boot, "endpoint")?);
    let wait = Duration::from_millis(number(boot, "ttl_ms")? + 5_000);
    let lease_ms = number(boot, "lease_ms")?.min(i64::MAX as u64) as i64;

    let mut store = Store::open(db)?;
    let session = store.session_label()?;
    let mut lease: Lease = store.claim_awaiting(&session, job, lease_ms)?;
    let release = |store: &mut Store, lease: &Lease| {
        let _ = store.finish(&session, lease, State::Interrupted);
    };
    let mut client = match Client::connect(&endpoint, &secret, wait) {
        Ok(c) => c,
        Err(_) => {
            release(&mut store, &lease);
            return Ok(EXIT_REVIEWER_GONE);
        }
    };
    let fields = Fields {
        job: job as u64,
        fence: lease.fence as u64,
        revision: lease.revision as u64,
        owner: lease.owner_digest(),
        operation: OPERATION.into(),
        payload: FIXTURE_PAYLOAD.into(),
    };
    let id = match client.request(&fields) {
        Ok(Some(id)) => id,
        Ok(None) => {
            release(&mut store, &lease);
            return Ok(EXIT_DENIED);
        }
        Err(_) => {
            release(&mut store, &lease);
            return Ok(EXIT_REVIEWER_GONE);
        }
    };
    match client.execute(id, &fields) {
        Ok(revision) => {
            lease.adopt_revision(revision as i64);
            store.finish(&session, &lease, State::Completed)?;
            Ok(EXIT_COMPLETED)
        }
        Err(ReviewError::Refused(_)) => {
            release(&mut store, &lease);
            Ok(EXIT_DENIED)
        }
        Err(_) => {
            release(&mut store, &lease);
            Ok(EXIT_REVIEWER_GONE)
        }
    }
}

/// Reads one confirmation line from the terminal, with a deadline. Anything except the exact
/// phrase, including silence, end of input and a timeout, is a denial.
pub struct TtyDecider {
    lines: mpsc::Receiver<String>,
}
impl TtyDecider {
    /// Fails closed unless both stdin and stderr are terminals.
    pub fn new() -> Result<Self, ReviewError> {
        if !(std::io::stdin().is_terminal() && std::io::stderr().is_terminal()) {
            return Err(ReviewError::Io(
                "review needs an interactive terminal".into(),
            ));
        }
        let (tx, lines) = mpsc::channel();
        std::thread::spawn(move || {
            let mut line = String::new();
            while std::io::stdin().read_line(&mut line).is_ok_and(|n| n > 0) {
                if tx.send(std::mem::take(&mut line)).is_err() {
                    return;
                }
            }
        });
        Ok(Self { lines })
    }
}
impl Decider for TtyDecider {
    fn decide(&mut self, v: &View) -> Verdict {
        eprintln!("\nReview request for synthetic job {}", v.job);
        eprintln!("  state       {}", v.state);
        eprintln!("  fence       {}  revision {}", v.fence, v.revision);
        eprintln!("  operation   {}", v.operation);
        eprintln!("  payload     {}", v.payload);
        eprintln!("  payload sha256 {}", v.payload_digest);
        eprintln!("  policy      {}", v.policy);
        eprintln!("  valid for   {} s, one use", v.expires_in_s);
        eprintln!(
            "Type `approve {}` to allow. Anything else denies.",
            v.confirm
        );
        match self.lines.recv_timeout(Duration::from_secs(v.expires_in_s)) {
            Ok(line) if line.trim() == format!("approve {}", v.confirm) => Verdict::Approve,
            _ => Verdict::Deny,
        }
    }
}

/// `ridge review DB JOB [--ttl SECONDS]`
pub fn run_review(db: &Path, job: i64, args: &[String]) -> Result<(), ReviewError> {
    let mut cfg = Config::default();
    match args {
        [] => {}
        [flag, secs] if flag == "--ttl" => {
            let secs: u64 = secs.parse().map_err(|_| ReviewError::Protocol("ttl"))?;
            if !(5..=600).contains(&secs) {
                return Err(ReviewError::Protocol("ttl must be 5 to 600 seconds"));
            }
            cfg.ttl = Duration::from_secs(secs);
        }
        _ => return Err(ReviewError::Protocol("expected [--ttl SECONDS]")),
    }
    let mut decider = TtyDecider::new()?;
    let store = Store::open(db).map_err(|e| ReviewError::Store(e.to_string()))?;
    let state = store
        .snapshot(job)
        .map_err(|e| ReviewError::Store(e.to_string()))?
        .state;
    if !matches!(state, State::Queued | State::Interrupted) {
        return Err(ReviewError::Refused(format!("job is {}", state.label())));
    }
    let mut reviewer = Reviewer::bind(store, Arc::new(SystemClock), cfg)?;
    let exe = std::env::current_exe()?;
    let (mut child, expected) = reviewer.launch(&exe, db, job)?;
    let served = reviewer.serve(&expected, &mut decider);
    let end = Instant::now() + Duration::from_secs(10);
    let status = loop {
        match child.try_wait()? {
            Some(status) => break status.code(),
            None if Instant::now() >= end => {
                let _ = child.kill();
                let _ = child.wait();
                break None;
            }
            None => std::thread::sleep(Duration::from_millis(20)),
        }
    };
    match served {
        Ok(s) => {
            println!(
                "Review finished: approved {}, denied {}, expired {}, refused {}, executed {}. Worker exit {}.",
                s.approved, s.denied, s.expired, s.refused, s.executed,
                status.map_or("none".into(), |c| c.to_string())
            );
            Ok(())
        }
        Err(e) => {
            let _ = child.kill();
            let _ = child.wait();
            Err(e)
        }
    }
}
