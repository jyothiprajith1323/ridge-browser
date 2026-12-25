//! Local human review of one synthetic job, in a separate process.
//!
//! The portable core lives here: the exact-operation binding, the in-memory single-use
//! approval table, an injectable clock and bounded framing. The endpoint and peer checks are
//! platform specific and live in `linux.rs`. Other platforms get a stub that refuses to review,
//! because no peer verification exists there yet. Nothing here is persisted: an approval exists
//! only in the reviewer's memory and dies with it.
use serde_json::{Map, Value};
use sha2::{Digest, Sha256};
use std::{
    collections::HashMap,
    io::{self, Read, Write},
    sync::Mutex,
    time::{SystemTime, UNIX_EPOCH},
};

#[cfg(target_os = "linux")]
mod linux;
#[cfg(target_os = "linux")]
pub use linux::*;
#[cfg(not(target_os = "linux"))]
mod other;
#[cfg(not(target_os = "linux"))]
pub use other::*;

pub const POLICY_VERSION: u32 = 1;
pub const MAX_FRAME: usize = 4096;
pub const MAX_PAYLOAD: usize = 1024;
pub const OPERATION: &str = "synthetic.step";
/// The fixed synthetic operation the demonstration worker asks to run.
pub const FIXTURE_PAYLOAD: &str = "Synthetic review fixture step";
const MAX_PENDING: usize = 8;

pub trait Clock: Send + Sync {
    fn now_ms(&self) -> u64;
}
pub struct SystemClock;
impl Clock for SystemClock {
    fn now_ms(&self) -> u64 {
        SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_or(0, |d| d.as_millis() as u64)
    }
}

/// Everything an approval is bound to. Encoded deterministically, then hashed with SHA-256.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Binding {
    pub session: [u8; 16],
    pub job: u64,
    pub owner: [u8; 32],
    pub fence: u64,
    pub revision: u64,
    pub operation: String,
    pub payload: [u8; 32],
    pub policy: u32,
    pub expires_ms: u64,
    pub approval: [u8; 16],
}
impl Binding {
    /// Domain tag, then each field as a 4-byte big-endian length and its bytes, in a fixed order.
    pub fn digest(&self) -> [u8; 32] {
        fn put(h: &mut Sha256, bytes: &[u8]) {
            h.update((bytes.len() as u32).to_be_bytes());
            h.update(bytes);
        }
        let mut h = Sha256::new();
        h.update(b"ridge.review.binding.v1\0");
        put(&mut h, &self.session);
        put(&mut h, &self.job.to_be_bytes());
        put(&mut h, &self.owner);
        put(&mut h, &self.fence.to_be_bytes());
        put(&mut h, &self.revision.to_be_bytes());
        put(&mut h, self.operation.as_bytes());
        put(&mut h, &self.payload);
        put(&mut h, &self.policy.to_be_bytes());
        put(&mut h, &self.expires_ms.to_be_bytes());
        put(&mut h, &self.approval);
        h.finalize().into()
    }
}
pub fn payload_digest(payload: &str) -> [u8; 32] {
    Sha256::digest(payload.as_bytes()).into()
}

#[derive(Debug, PartialEq, Eq, Clone, Copy)]
pub enum Refusal {
    Unknown,
    Expired,
    Mismatch,
    Full,
}
struct Entry {
    digest: [u8; 32],
    expires_ms: u64,
}
/// Single-use approvals. Presenting an id removes it whatever the outcome, so a wrong, late or
/// replayed presentation also burns the approval and a fresh review is required.
#[derive(Default)]
pub struct ApprovalTable(Mutex<HashMap<[u8; 16], Entry>>);
impl ApprovalTable {
    pub fn issue(&self, binding: &Binding) -> Result<(), Refusal> {
        let mut map = self.0.lock().unwrap_or_else(|e| e.into_inner());
        if map.len() >= MAX_PENDING {
            return Err(Refusal::Full);
        }
        map.insert(
            binding.approval,
            Entry {
                digest: binding.digest(),
                expires_ms: binding.expires_ms,
            },
        );
        Ok(())
    }
    /// `rebuild` receives the stored expiry and returns the digest of what is being presented now.
    pub fn consume(
        &self,
        id: [u8; 16],
        now_ms: u64,
        rebuild: impl FnOnce(u64) -> [u8; 32],
    ) -> Result<(), Refusal> {
        let entry = self
            .0
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .remove(&id)
            .ok_or(Refusal::Unknown)?;
        if now_ms > entry.expires_ms {
            return Err(Refusal::Expired);
        }
        if rebuild(entry.expires_ms) != entry.digest {
            return Err(Refusal::Mismatch);
        }
        Ok(())
    }
    pub fn clear(&self) {
        self.0.lock().unwrap_or_else(|e| e.into_inner()).clear();
    }
    pub fn pending(&self) -> usize {
        self.0.lock().unwrap_or_else(|e| e.into_inner()).len()
    }
}

#[derive(Debug)]
pub enum ReviewError {
    /// No acceptable peer, frame or decision arrived in time.
    Timeout,
    /// The peer closed the connection.
    Closed,
    /// Too many unauthenticated or wrong-identity connection attempts.
    Rejected,
    Protocol(&'static str),
    /// The reviewer refused the request. The reason is a fixed label.
    Refused(String),
    Io(String),
    Store(String),
    Unsupported,
}
impl std::fmt::Display for ReviewError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::Timeout => f.write_str("timed out"),
            Self::Closed => f.write_str("peer closed the connection"),
            Self::Rejected => f.write_str("too many rejected connections"),
            Self::Protocol(m) => write!(f, "protocol error: {m}"),
            Self::Refused(m) => write!(f, "refused: {m}"),
            Self::Io(m) => write!(f, "I/O error: {m}"),
            Self::Store(m) => write!(f, "store error: {m}"),
            Self::Unsupported => f.write_str("review is not available on this platform"),
        }
    }
}
impl std::error::Error for ReviewError {}
impl From<io::Error> for ReviewError {
    fn from(e: io::Error) -> Self {
        match e.kind() {
            io::ErrorKind::WouldBlock | io::ErrorKind::TimedOut => Self::Timeout,
            io::ErrorKind::UnexpectedEof
            | io::ErrorKind::BrokenPipe
            | io::ErrorKind::ConnectionReset => Self::Closed,
            _ => Self::Io(e.kind().to_string()),
        }
    }
}

/// One frame: 4-byte big-endian length (1 to MAX_FRAME) then a JSON object. A bad length is
/// rejected before any body is read.
pub fn read_frame(r: &mut impl Read) -> Result<Map<String, Value>, ReviewError> {
    let mut len = [0u8; 4];
    r.read_exact(&mut len)?;
    let len = u32::from_be_bytes(len) as usize;
    if len == 0 || len > MAX_FRAME {
        return Err(ReviewError::Protocol("frame length"));
    }
    let mut body = vec![0u8; len];
    r.read_exact(&mut body)?;
    match serde_json::from_slice::<Value>(&body) {
        Ok(Value::Object(map)) => Ok(map),
        _ => Err(ReviewError::Protocol("malformed frame")),
    }
}
pub fn write_frame(w: &mut impl Write, value: &Value) -> Result<(), ReviewError> {
    let body = serde_json::to_vec(value).map_err(|_| ReviewError::Protocol("encode"))?;
    if body.len() > MAX_FRAME {
        return Err(ReviewError::Protocol("frame length"));
    }
    w.write_all(&(body.len() as u32).to_be_bytes())?;
    w.write_all(&body)?;
    w.flush()?;
    Ok(())
}
/// The object must hold exactly these keys. Unknown or missing keys are protocol errors.
pub fn exact<'a>(
    map: &'a Map<String, Value>,
    keys: &[&str],
) -> Result<&'a Map<String, Value>, ReviewError> {
    if map.len() == keys.len() && keys.iter().all(|k| map.contains_key(*k)) {
        Ok(map)
    } else {
        Err(ReviewError::Protocol("unexpected fields"))
    }
}
pub fn text<'a>(map: &'a Map<String, Value>, key: &str) -> Result<&'a str, ReviewError> {
    map.get(key)
        .and_then(Value::as_str)
        .ok_or(ReviewError::Protocol("field type"))
}
pub fn number(map: &Map<String, Value>, key: &str) -> Result<u64, ReviewError> {
    map.get(key)
        .and_then(Value::as_u64)
        .ok_or(ReviewError::Protocol("field type"))
}
pub fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}
pub fn unhex<const N: usize>(text: &str) -> Option<[u8; N]> {
    if text.len() != N * 2 || !text.is_ascii() {
        return None;
    }
    let mut out = [0u8; N];
    for (i, byte) in out.iter_mut().enumerate() {
        *byte = u8::from_str_radix(&text[i * 2..i * 2 + 2], 16).ok()?;
    }
    Some(out)
}
pub fn random<const N: usize>() -> Result<[u8; N], ReviewError> {
    let mut out = [0u8; N];
    getrandom::fill(&mut out).map_err(|_| ReviewError::Io("random".into()))?;
    Ok(out)
}

/// What the worker claims. Every field is rechecked against the database and the binding.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Fields {
    pub job: u64,
    pub fence: u64,
    pub revision: u64,
    pub owner: [u8; 32],
    pub operation: String,
    pub payload: String,
}
pub const FIELD_KEYS: [&str; 6] = ["job", "fence", "revision", "owner", "op", "payload"];
impl Fields {
    pub fn to_json(&self, tag: &str, id: Option<[u8; 16]>) -> Value {
        let mut v = serde_json::json!({
            "t": tag, "job": self.job, "fence": self.fence, "revision": self.revision,
            "owner": hex(&self.owner), "op": self.operation, "payload": self.payload,
        });
        if let Some(id) = id {
            v["id"] = hex(&id).into();
        }
        v
    }
    pub fn parse(map: &Map<String, Value>) -> Result<Self, ReviewError> {
        let payload = text(map, "payload")?.to_owned();
        if payload.len() > MAX_PAYLOAD {
            return Err(ReviewError::Protocol("payload too large"));
        }
        Ok(Self {
            job: number(map, "job")?,
            fence: number(map, "fence")?,
            revision: number(map, "revision")?,
            owner: unhex(text(map, "owner")?).ok_or(ReviewError::Protocol("owner digest"))?,
            operation: text(map, "op")?.to_owned(),
            payload,
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::{
        atomic::{AtomicU64, Ordering},
        Arc,
    };

    pub struct FakeClock(pub AtomicU64);
    impl Clock for FakeClock {
        fn now_ms(&self) -> u64 {
            self.0.load(Ordering::SeqCst)
        }
    }
    fn binding() -> Binding {
        Binding {
            session: [1; 16],
            job: 7,
            owner: [2; 32],
            fence: 3,
            revision: 4,
            operation: OPERATION.into(),
            payload: payload_digest("p"),
            policy: POLICY_VERSION,
            expires_ms: 1000,
            approval: [9; 16],
        }
    }

    #[test]
    fn every_bound_field_changes_the_digest() {
        let base = binding();
        let d = base.digest();
        assert_eq!(d, binding().digest(), "deterministic");
        let mutations: Vec<Binding> = vec![
            Binding {
                session: [2; 16],
                ..base.clone()
            },
            Binding {
                job: 8,
                ..base.clone()
            },
            Binding {
                owner: [3; 32],
                ..base.clone()
            },
            Binding {
                fence: 4,
                ..base.clone()
            },
            Binding {
                revision: 5,
                ..base.clone()
            },
            Binding {
                operation: "other".into(),
                ..base.clone()
            },
            Binding {
                payload: payload_digest("q"),
                ..base.clone()
            },
            Binding {
                policy: 2,
                ..base.clone()
            },
            Binding {
                expires_ms: 1001,
                ..base.clone()
            },
            Binding {
                approval: [8; 16],
                ..base.clone()
            },
        ];
        for m in mutations {
            assert_ne!(m.digest(), d, "{m:?}");
        }
        // Length prefixes keep field boundaries unambiguous.
        let a = Binding {
            operation: "ab".into(),
            ..base.clone()
        };
        let b = Binding {
            operation: "a".into(),
            ..base
        };
        assert_ne!(a.digest(), b.digest());
    }

    #[test]
    fn approvals_are_single_use_and_expire_by_the_injected_clock() {
        let clock = Arc::new(FakeClock(AtomicU64::new(0)));
        let table = ApprovalTable::default();
        let b = binding();
        table.issue(&b).unwrap();
        assert_eq!(
            table.consume(b.approval, clock.now_ms(), |_| b.digest()),
            Ok(())
        );
        assert_eq!(
            table.consume(b.approval, 0, |_| b.digest()),
            Err(Refusal::Unknown)
        );
        table.issue(&b).unwrap();
        // Exactly at the deadline is still valid. One millisecond later is not.
        assert_eq!(table.consume(b.approval, 1000, |_| b.digest()), Ok(()));
        table.issue(&b).unwrap();
        clock.0.store(1001, Ordering::SeqCst);
        assert_eq!(
            table.consume(b.approval, clock.now_ms(), |_| b.digest()),
            Err(Refusal::Expired)
        );
        assert_eq!(table.pending(), 0);
    }

    #[test]
    fn a_wrong_presentation_burns_the_approval() {
        let table = ApprovalTable::default();
        let b = binding();
        table.issue(&b).unwrap();
        let wrong = Binding {
            job: 8,
            ..b.clone()
        };
        assert_eq!(
            table.consume(b.approval, 0, |_| wrong.digest()),
            Err(Refusal::Mismatch)
        );
        assert_eq!(
            table.consume(b.approval, 0, |_| b.digest()),
            Err(Refusal::Unknown)
        );
    }

    #[test]
    fn concurrent_consumption_succeeds_exactly_once() {
        let table = Arc::new(ApprovalTable::default());
        let b = binding();
        for _ in 0..50 {
            table.issue(&b).unwrap();
            let wins: usize = std::thread::scope(|s| {
                let handles: Vec<_> = (0..16)
                    .map(|_| {
                        let (t, b) = (table.clone(), b.clone());
                        s.spawn(move || t.consume(b.approval, 0, |_| b.digest()).is_ok())
                    })
                    .collect();
                handles
                    .into_iter()
                    .map(|h| h.join().unwrap() as usize)
                    .sum()
            });
            assert_eq!(wins, 1);
        }
    }

    #[test]
    fn the_table_is_bounded() {
        let table = ApprovalTable::default();
        for i in 0..MAX_PENDING as u8 {
            table
                .issue(&Binding {
                    approval: [i; 16],
                    ..binding()
                })
                .unwrap();
        }
        assert_eq!(table.issue(&binding()), Err(Refusal::Full));
    }

    #[test]
    fn frames_are_bounded_and_strict() {
        let mut ok = Vec::new();
        write_frame(&mut ok, &serde_json::json!({"t":"x"})).unwrap();
        assert!(read_frame(&mut &ok[..]).is_ok());
        for (name, bytes) in [
            ("zero", vec![0, 0, 0, 0]),
            ("oversized", ((MAX_FRAME + 1) as u32).to_be_bytes().to_vec()),
            ("huge", u32::MAX.to_be_bytes().to_vec()),
        ] {
            assert!(
                matches!(read_frame(&mut &bytes[..]), Err(ReviewError::Protocol(_))),
                "{name}"
            );
        }
        let mut short = 10u32.to_be_bytes().to_vec();
        short.extend_from_slice(b"{\"a\"");
        assert!(matches!(
            read_frame(&mut &short[..]),
            Err(ReviewError::Closed)
        ));
        assert!(matches!(read_frame(&mut &[][..]), Err(ReviewError::Closed)));
        for body in [&b"[1]"[..], b"not json", b"\"s\"", b"{"] {
            let mut f = (body.len() as u32).to_be_bytes().to_vec();
            f.extend_from_slice(body);
            assert!(matches!(
                read_frame(&mut &f[..]),
                Err(ReviewError::Protocol(_))
            ));
        }
        let big = serde_json::json!({"t": "x".repeat(MAX_FRAME)});
        assert!(write_frame(&mut Vec::new(), &big).is_err());
    }

    #[test]
    fn fields_reject_extra_missing_and_oversized_values() {
        let good = Fields {
            job: 1,
            fence: 2,
            revision: 3,
            owner: [4; 32],
            operation: OPERATION.into(),
            payload: "p".into(),
        };
        let v = good.to_json("request", None);
        let map = v.as_object().unwrap();
        let mut keys = vec!["t"];
        keys.extend(FIELD_KEYS);
        assert!(exact(map, &keys).is_ok());
        assert_eq!(Fields::parse(map).unwrap(), good);
        let mut extra = map.clone();
        extra.insert("x".into(), 1.into());
        assert!(exact(&extra, &keys).is_err());
        let mut missing = map.clone();
        missing.remove("job");
        assert!(exact(&missing, &keys).is_err());
        let mut big = map.clone();
        big.insert("payload".into(), "x".repeat(MAX_PAYLOAD + 1).into());
        assert!(Fields::parse(&big).is_err());
        let mut bad_owner = map.clone();
        bad_owner.insert("owner".into(), "zz".into());
        assert!(Fields::parse(&bad_owner).is_err());
        assert_eq!(unhex::<2>("0aFf"), Some([10, 255]));
        assert_eq!(unhex::<2>("0aF"), None);
    }
}
