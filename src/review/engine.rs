//! The reviewer, the worker's client and the worker itself, written once for every platform
//! that supplies a transport (`imp`).
//!
//! Ownership: only the reviewer opens SQLite on the reviewed route. It claims the job, holds
//! the owner token, makes the one transition into running and finishes or releases the job.
//! The worker has no database path, handle or token. It can send `request`, `execute` and
//! `finish`, and learns the job's id, fence and revision from the reviewer.
//!
//! Trust model, in order: a verified peer (platform check against the child the reviewer
//! launched), then mutual HMAC-SHA256 proof of a fresh 256-bit session secret that traveled
//! once over the worker's private stdin pipe. Same-user processes can still attack the
//! reviewer by other means. docs/review.md lists what is and is not enforced per platform.
use super::*;
use crate::store::{Lease, State, Store};
use hmac::{Hmac, Mac};
use serde_json::json;
use std::{
    io::IsTerminal,
    path::Path,
    process::Child,
    sync::{mpsc, Arc},
    time::{Duration, Instant},
};

#[cfg(target_os = "linux")]
use super::linux as imp;
#[cfg(all(windows, feature = "windows-review"))]
use super::windows as imp;

pub use imp::{Hold, Isolation};

type Mac256 = Hmac<Sha256>;
const AUTH_TAG: &[u8] = b"ridge.review.v1.auth";
const SERVER_TAG: &[u8] = b"ridge.review.v1.server";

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
    /// Keeps the launched child's identity alive so its pid cannot be recycled.
    pub hold: Hold,
}
impl Expected {
    /// For a process the caller launched some other way, or for an in-process test client.
    pub fn for_pid(pid: u32, secret: [u8; 32]) -> Self {
        Self {
            pid,
            secret,
            hold: Hold::none(),
        }
    }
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
    /// The whole payload, escaped so that it is inert and unambiguous. For windows that can
    /// scroll. The terminal shows the shortened `payload`.
    pub payload_full: String,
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
    pub finished: u32,
}

pub struct Reviewer {
    store: Store,
    clock: Arc<dyn Clock>,
    cfg: Config,
    table: ApprovalTable,
    listener: imp::Listener,
    session: [u8; 16],
    /// The reviewer's claim on the job. The worker never sees it.
    lease: Option<Lease>,
    running: bool,
}

impl Reviewer {
    pub fn bind(store: Store, clock: Arc<dyn Clock>, cfg: Config) -> Result<Self, ReviewError> {
        imp::harden_reviewer()?;
        Ok(Self {
            store,
            clock,
            cfg,
            table: ApprovalTable::default(),
            listener: imp::Listener::bind()?,
            session: random()?,
            lease: None,
            running: false,
        })
    }
    pub fn endpoint(&self) -> String {
        self.listener.name()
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

    /// Claim the job into awaiting_approval for this reviewer. It never commits `running`.
    pub fn begin_with_lease(&mut self, job: i64, lease_ms: i64) -> Result<(), ReviewError> {
        let label = self.label();
        let lease = self
            .store
            .claim_awaiting(&label, job, lease_ms)
            .map_err(|e| ReviewError::Store(e.to_string()))?;
        self.lease = Some(lease);
        self.running = false;
        Ok(())
    }
    pub fn begin(&mut self, job: i64) -> Result<(), ReviewError> {
        let ms = (self.cfg.ttl + self.cfg.lease_slack).as_millis() as i64;
        self.begin_with_lease(job, ms)
    }
    /// Release the claim as interrupted, best effort. Nothing is retried.
    fn release(&mut self) {
        if let Some(lease) = self.lease.take() {
            let label = self.label();
            let _ = self.store.finish(&label, &lease, State::Interrupted);
        }
    }

    /// Claim the job and start the trusted worker. The secret goes only into the worker's
    /// stdin pipe. The worker is given no database path and never the human's terminal.
    pub fn launch(&mut self, exe: &Path, job: i64) -> Result<(Child, Expected), ReviewError> {
        self.begin(job)?;
        let started = self.start_worker(exe);
        if started.is_err() {
            self.release();
        }
        started
    }
    fn start_worker(&self, exe: &Path) -> Result<(Child, Expected), ReviewError> {
        let secret: [u8; 32] = random()?;
        let mut child = imp::spawn_worker(exe, &["worker-session".as_ref()])?;
        let boot = json!({
            "endpoint": self.endpoint(),
            "secret": hex(&secret),
            "ttl_ms": self.cfg.ttl.as_millis() as u64,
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
        let expected = Expected {
            pid: child.id(),
            secret,
            hold: imp::hold(&child),
        };
        Ok((child, expected))
    }

    /// Reviewer side of the mutual proof. Runs after the platform verified the peer.
    fn handshake(&self, stream: &mut imp::Stream, secret: &[u8; 32]) -> Result<(), ReviewError> {
        let lease = self
            .lease
            .as_ref()
            .ok_or(ReviewError::Store("no job claimed".into()))?;
        let nonce: [u8; 16] = random()?;
        stream.send(&json!({"t": "challenge", "nonce": hex(&nonce)}))?;
        let frame = stream.recv()?;
        let frame = exact(&frame, &["t", "mac", "cn"])?;
        let mac: [u8; 32] = unhex(text(frame, "mac")?).ok_or(ReviewError::Protocol("mac"))?;
        let client_nonce: [u8; 16] =
            unhex(text(frame, "cn")?).ok_or(ReviewError::Protocol("nonce"))?;
        let mut check = Mac256::new_from_slice(secret).map_err(|_| ReviewError::Protocol("key"))?;
        check.update(AUTH_TAG);
        check.update(&nonce);
        check.update(&client_nonce);
        check
            .verify_slice(&mac)
            .map_err(|_| ReviewError::Protocol("authentication"))?;
        let mut proof = Mac256::new_from_slice(secret).map_err(|_| ReviewError::Protocol("key"))?;
        proof.update(SERVER_TAG);
        proof.update(&nonce);
        proof.update(&client_nonce);
        let proof: [u8; 32] = proof.finalize().into_bytes().into();
        stream.send(&json!({
            "t": "ok", "proof": hex(&proof),
            "job": lease.job, "fence": lease.fence, "revision": lease.revision,
        }))
    }

    /// Serve the one expected worker until it finishes or fails. Whatever happens, every
    /// approval still held is discarded and an unfinished job is released as interrupted.
    pub fn serve(
        &mut self,
        expected: &Expected,
        decider: &mut dyn Decider,
    ) -> Result<Summary, ReviewError> {
        let result = self.serve_session(expected, decider);
        self.table.clear();
        self.release();
        result
    }
    fn serve_session(
        &mut self,
        expected: &Expected,
        decider: &mut dyn Decider,
    ) -> Result<Summary, ReviewError> {
        let secret = expected.secret;
        let mut stream = {
            let this = &*self;
            this.listener.accept(
                expected,
                this.cfg.accept_deadline,
                this.cfg.io_deadline,
                |s| this.handshake(s, &secret),
            )?
        };
        let mut summary = Summary::default();
        loop {
            let frame = match stream.recv() {
                Ok(f) => f,
                Err(ReviewError::Closed) => return Ok(summary),
                Err(e) => {
                    let _ = stream.send(&json!({"t": "refused", "reason": "protocol"}));
                    return Err(e);
                }
            };
            let outcome = match text(&frame, "t") {
                Ok("request") if self.lease.is_some() => {
                    self.request(&frame, decider, &mut stream, &mut summary)
                }
                Ok("execute") if self.lease.is_some() => {
                    self.execute(&frame, &mut stream, &mut summary)
                }
                Ok("finish") if self.lease.is_some() => {
                    self.finish(&frame, &mut stream, &mut summary)
                }
                _ => Err(ReviewError::Protocol("message type")),
            };
            if let Err(e) = outcome {
                let _ = stream.send(&json!({"t": "refused", "reason": "protocol"}));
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
        stream: &mut imp::Stream,
        summary: &mut Summary,
    ) -> Result<(), ReviewError> {
        let mut keys = vec!["t"];
        keys.extend(FIELD_KEYS);
        let fields = Fields::parse(exact(frame, &keys)?)?;
        let lease = self.lease.clone().ok_or(ReviewError::Protocol("no job"))?;
        let owner = lease.owner_digest();
        let deny = |this: &mut Self,
                    stream: &mut imp::Stream,
                    summary: &mut Summary,
                    reason: &str,
                    event: &'static str| {
            summary.denied += 1;
            this.note(Some(lease.job as u64), event)?;
            stream.send(&json!({"t": "decision", "granted": false, "reason": reason}))
        };
        // The worker must repeat exactly what the reviewer told it, and the database must
        // still agree with the reviewer's own claim.
        let snapshot = self.store.snapshot(lease.job).ok();
        let valid = fields.operation == OPERATION
            && fields.job == lease.job as u64
            && fields.fence == lease.fence as u64
            && fields.revision == lease.revision as u64
            && snapshot.as_ref().is_some_and(|s| {
                s.state == State::AwaitingApproval
                    && s.lease_live
                    && s.fence == lease.fence
                    && s.revision == lease.revision
                    && s.owner == Some(owner)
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
            owner,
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
            payload_full: escape_full(&fields.payload),
            payload_digest: hex(&binding.payload),
            policy: POLICY_VERSION,
            expires_in_s: self.cfg.ttl.as_secs(),
            confirm: hex(&approval[..4]),
        };
        let verdict = decider.decide(&view);
        if self.clock.now_ms() > expires_ms {
            summary.expired += 1;
            self.note(Some(fields.job), "review.expired")?;
            return stream.send(&json!({"t": "decision", "granted": false, "reason": "expired"}));
        }
        if matches!(verdict, Verdict::Deny) {
            return deny(self, stream, summary, "denied", "review.denied");
        }
        if self.table.issue(&binding).is_err() {
            return deny(self, stream, summary, "busy", "review.denied");
        }
        summary.approved += 1;
        stream.send(&json!({"t": "decision", "granted": true, "id": hex(&approval)}))
    }

    fn execute(
        &mut self,
        frame: &Map<String, Value>,
        stream: &mut imp::Stream,
        summary: &mut Summary,
    ) -> Result<(), ReviewError> {
        let mut keys = vec!["t", "id"];
        keys.extend(FIELD_KEYS);
        let frame = exact(frame, &keys)?;
        let id: [u8; 16] = unhex(text(frame, "id")?).ok_or(ReviewError::Protocol("approval id"))?;
        let fields = Fields::parse(frame)?;
        let lease = self.lease.clone().ok_or(ReviewError::Protocol("no job"))?;
        let owner = lease.owner_digest();
        let session = self.session;
        let now = self.clock.now_ms();
        // Atomic and single use: the entry is removed before anything is compared.
        let taken = self.table.consume(id, now, |expires_ms| {
            Binding {
                session,
                job: fields.job,
                owner,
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
            return stream.send(&json!({"t": "refused", "reason": reason}));
        }
        // One transaction revalidates state, owner digest, fence, revision and a live lease.
        // Any failure discards the authorization for good.
        let label = self.label();
        let moved =
            self.store
                .approve_resume(&label, lease.job, lease.fence, lease.revision, owner);
        match moved {
            Ok(revision) => {
                if let Some(l) = self.lease.as_mut() {
                    l.adopt_revision(revision);
                }
                self.running = true;
                summary.executed += 1;
                stream.send(&json!({"t": "executed", "revision": revision}))
            }
            Err(_) => {
                summary.refused += 1;
                self.note(job, "review.failed")?;
                stream.send(&json!({"t": "refused", "reason": "stale"}))
            }
        }
    }

    fn finish(
        &mut self,
        frame: &Map<String, Value>,
        stream: &mut imp::Stream,
        summary: &mut Summary,
    ) -> Result<(), ReviewError> {
        let frame = exact(frame, &["t", "outcome"])?;
        let to = match text(frame, "outcome")? {
            "complete" => State::Completed,
            "fail" => State::Failed,
            _ => return Err(ReviewError::Protocol("outcome")),
        };
        // Only a job the reviewer itself moved to running can be finished by the worker.
        if !self.running {
            return stream.send(&json!({"t": "refused", "reason": "not running"}));
        }
        let lease = self.lease.take().ok_or(ReviewError::Protocol("no job"))?;
        let label = self.label();
        match self.store.finish(&label, &lease, to) {
            Ok(()) => {
                summary.finished += 1;
                self.running = false;
                stream.send(&json!({"t": "finished"}))
            }
            Err(_) => stream.send(&json!({"t": "refused", "reason": "stale"})),
        }
    }
}

/// Everything outside printable ASCII, and the backslash itself, is written as an escape.
fn escape_full(payload: &str) -> String {
    let mut out = String::new();
    for c in payload.chars() {
        match c {
            '\'' | '"' => out.push(c),
            _ => out.extend(c.escape_default()),
        }
    }
    out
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
    stream: imp::Stream,
    job: u64,
    fence: u64,
    revision: u64,
}
impl Client {
    /// `wait` bounds every read, so it must cover the human decision window.
    pub fn connect(endpoint: &str, secret: &[u8; 32], wait: Duration) -> Result<Self, ReviewError> {
        let mut stream = imp::connect(endpoint, wait)?;
        let challenge = stream.recv()?;
        let challenge = exact(&challenge, &["t", "nonce"])?;
        let nonce: [u8; 16] =
            unhex(text(challenge, "nonce")?).ok_or(ReviewError::Protocol("nonce"))?;
        let client_nonce: [u8; 16] = random()?;
        let mut mac = Mac256::new_from_slice(secret).map_err(|_| ReviewError::Protocol("key"))?;
        mac.update(AUTH_TAG);
        mac.update(&nonce);
        mac.update(&client_nonce);
        let mac: [u8; 32] = mac.finalize().into_bytes().into();
        stream.send(&json!({"t": "auth", "mac": hex(&mac), "cn": hex(&client_nonce)}))?;
        let reply = stream.recv()?;
        let reply = exact(&reply, &["t", "proof", "job", "fence", "revision"])?;
        if text(reply, "t")? != "ok" {
            return Err(ReviewError::Refused("authentication".into()));
        }
        // The reviewer must prove it holds the secret too, so a squatter on the endpoint fails.
        let proof: [u8; 32] = unhex(text(reply, "proof")?).ok_or(ReviewError::Protocol("proof"))?;
        let mut check = Mac256::new_from_slice(secret).map_err(|_| ReviewError::Protocol("key"))?;
        check.update(SERVER_TAG);
        check.update(&nonce);
        check.update(&client_nonce);
        check
            .verify_slice(&proof)
            .map_err(|_| ReviewError::Refused("reviewer authentication".into()))?;
        Ok(Self {
            stream,
            job: number(reply, "job")?,
            fence: number(reply, "fence")?,
            revision: number(reply, "revision")?,
        })
    }
    /// The only job this session may ask about, as the reviewer reported it.
    pub fn fields(&self, operation: &str, payload: &str) -> Fields {
        Fields {
            job: self.job,
            fence: self.fence,
            revision: self.revision,
            operation: operation.into(),
            payload: payload.into(),
        }
    }
    /// Ok(Some(id)) when approved, Ok(None) when the reviewer did not grant it.
    pub fn request(&mut self, fields: &Fields) -> Result<Option<[u8; 16]>, ReviewError> {
        self.stream.send(&fields.to_json("request", None))?;
        let reply = self.stream.recv()?;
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
        self.stream.send(&fields.to_json("execute", Some(id)))?;
        let reply = self.stream.recv()?;
        match text(&reply, "t")? {
            "executed" => number(&reply, "revision"),
            "refused" => Err(ReviewError::Refused(text(&reply, "reason")?.to_owned())),
            _ => Err(ReviewError::Protocol("execute reply")),
        }
    }
    /// Report the outcome. The reviewer finishes the job, the worker cannot.
    pub fn finish(&mut self, success: bool) -> Result<(), ReviewError> {
        let outcome = if success { "complete" } else { "fail" };
        self.stream
            .send(&json!({"t": "finish", "outcome": outcome}))?;
        let reply = self.stream.recv()?;
        match text(&reply, "t")? {
            "finished" => Ok(()),
            "refused" => Err(ReviewError::Refused(text(&reply, "reason")?.to_owned())),
            _ => Err(ReviewError::Protocol("finish reply")),
        }
    }
    /// For tests that must send malformed bytes.
    pub fn stream(&mut self) -> &mut imp::Stream {
        &mut self.stream
    }
}

pub const EXIT_COMPLETED: i32 = 0;
pub const EXIT_DENIED: i32 = 4;
pub const EXIT_REVIEWER_GONE: i32 = 5;
pub const EXIT_NOT_ISOLATED: i32 = 7;

/// The trusted worker. Bootstrap arrives on stdin, which must be a pipe from the reviewer.
/// Order matters: leave the terminal, read the bootstrap, give up the filesystem, then talk.
pub fn worker_main() -> i32 {
    match worker() {
        Ok(code) => code,
        Err(e) => {
            eprintln!("Worker stopped: {e}");
            1
        }
    }
}
fn worker() -> Result<i32, Box<dyn std::error::Error>> {
    imp::harden_worker()?;
    if std::io::stdin().is_terminal() {
        return Err("bootstrap must arrive on a private pipe".into());
    }
    let boot = read_frame(&mut std::io::stdin().lock())?;
    let boot = exact(&boot, &["endpoint", "secret", "ttl_ms"])?;
    let secret: [u8; 32] = unhex(text(boot, "secret")?).ok_or("secret")?;
    let endpoint = text(boot, "endpoint")?.to_owned();
    let wait = Duration::from_millis(number(boot, "ttl_ms")? + 5_000);
    if imp::isolate_worker().is_err() {
        eprintln!("Worker refused to run without OS isolation");
        return Ok(EXIT_NOT_ISOLATED);
    }
    let mut client = match Client::connect(&endpoint, &secret, wait) {
        Ok(c) => c,
        Err(_) => return Ok(EXIT_REVIEWER_GONE),
    };
    let fields = client.fields(OPERATION, FIXTURE_PAYLOAD);
    let id = match client.request(&fields) {
        Ok(Some(id)) => id,
        Ok(None) => return Ok(EXIT_DENIED),
        Err(_) => return Ok(EXIT_REVIEWER_GONE),
    };
    match client.execute(id, &fields) {
        Ok(_) => match client.finish(true) {
            Ok(()) => Ok(EXIT_COMPLETED),
            Err(_) => Ok(EXIT_REVIEWER_GONE),
        },
        Err(ReviewError::Refused(_)) => Ok(EXIT_DENIED),
        Err(_) => Ok(EXIT_REVIEWER_GONE),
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
/// What the terminal reviewer prints. The warning comes first and last so it cannot scroll by
/// unnoticed.
fn terminal_prompt(v: &View) -> String {
    format!(
        "\n!! SYNTHETIC TEST ONLY. NOT A SECURE APPROVAL.\n\
         !! Any program that can type into this terminal can approve. See docs/approval-decision.md.\n\
         \nReview request for synthetic job {}\n  state       {}\n  fence       {}  revision {}\n  \
         operation   {}\n  payload     {}\n  payload sha256 {}\n  policy      {}\n  \
         valid for   {} s, one use\n\
         \nSynthetic only. Type `approve {}` to allow. Anything else denies.",
        v.job,
        v.state,
        v.fence,
        v.revision,
        v.operation,
        v.payload,
        v.payload_digest,
        v.policy,
        v.expires_in_s,
        v.confirm
    )
}
impl Decider for TtyDecider {
    fn decide(&mut self, v: &View) -> Verdict {
        eprintln!("{}", terminal_prompt(v));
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
    let mut reviewer = Reviewer::bind(store, Arc::new(SystemClock), cfg)?;
    let exe = std::env::current_exe()?;
    let (mut child, expected) = reviewer.launch(&exe, job)?;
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

#[cfg(test)]
mod escape_tests {
    use super::*;

    #[test]
    fn the_terminal_prompt_says_it_is_not_secure() {
        let view = View {
            job: 3,
            state: "awaiting_approval",
            fence: 1,
            revision: 2,
            operation: "synthetic.step".into(),
            payload: "p".into(),
            payload_full: "p".into(),
            payload_digest: "d".into(),
            policy: 1,
            expires_in_s: 60,
            confirm: "0a1b2c3d".into(),
        };
        let text = terminal_prompt(&view);
        assert!(text.trim_start().starts_with("!! SYNTHETIC TEST ONLY"));
        assert!(text.contains("can approve") && text.contains("approve 0a1b2c3d"));
    }

    #[test]
    fn the_full_payload_is_inert_complete_and_unambiguous() {
        let hostile = "a\u{202e}b\nc\\u{202e}\u{1b}[31m\u{200b}\"q\"";
        let shown = escape_full(hostile);
        assert!(shown.chars().all(|c| c == ' ' || c.is_ascii_graphic()));
        assert_eq!(shown, r#"a\u{202e}b\nc\\u{202e}\u{1b}[31m\u{200b}"q""#);
        assert_eq!(escape_full(&"x".repeat(1024)).len(), 1024);
    }
}
