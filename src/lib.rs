//! In-memory model only. The test harness supplies identities and simulates review.
//! Never expose the reviewer interface to an agent.
#![forbid(unsafe_code)]
use std::time::{Duration, Instant};

pub const PROTOCOL_VERSION: u8 = 1;
pub const APPROVAL_TTL: Duration = Duration::from_secs(60);

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Actor {
    Researcher,
    Editor,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Resource {
    PublicGuide,
    PrivateProfile,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Error {
    Stopped,
    Forbidden,
    Invalid,
    Unknown,
    Pending,
    Expired,
    Stale,
    Busy,
    Exhausted,
}

/// A handle is meaningful only inside a single broker lifetime. It is not a credential.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Handle(u64);
#[derive(Debug)]
pub struct Proposal {
    pub owner: Actor,
    pub base: u64,
    pub text: String,
}
struct Entry {
    id: Handle,
    request: Proposal,
    approved_until: Option<Instant>,
}

/// Single-writer broker and fake document. Use a single owner or hold one lock
/// for each call. This makes no durability or distributed delivery guarantees.
#[derive(Default)]
pub struct Broker {
    stopped: bool,
    serial: u64,
    revision: u64,
    pending: Vec<Entry>,
    document: String,
}
impl Broker {
    fn active(&self) -> Result<(), Error> {
        if self.stopped {
            Err(Error::Stopped)
        } else {
            Ok(())
        }
    }
    pub fn read(&self, resource: Resource) -> Result<&'static str, Error> {
        self.active()?;
        match resource {
            Resource::PublicGuide => Ok("Ridge fixture guide"),
            Resource::PrivateProfile => Err(Error::Forbidden),
        }
    }
    pub fn propose(&mut self, owner: Actor, text: &str) -> Result<Handle, Error> {
        self.active()?;
        if owner != Actor::Editor {
            return Err(Error::Forbidden);
        }
        if text.trim().is_empty() || text.len() > 4096 || text.chars().any(char::is_control) {
            return Err(Error::Invalid);
        }
        if self.pending.len() >= 32 {
            return Err(Error::Busy);
        }
        self.serial = self.serial.checked_add(1).ok_or(Error::Exhausted)?;
        let id = Handle(self.serial);
        self.pending.push(Entry {
            id,
            request: Proposal {
                owner,
                base: self.revision,
                text: text.into(),
            },
            approved_until: None,
        });
        Ok(id)
    }
    fn index(&self, id: Handle) -> Result<usize, Error> {
        self.active()?;
        self.pending
            .iter()
            .position(|p| p.id == id)
            .ok_or(Error::Unknown)
    }
    /// Harness-only view of exactly what would be changed.
    pub fn review(&self, id: Handle) -> Result<&Proposal, Error> {
        Ok(&self.pending[self.index(id)?].request)
    }
    /// Harness-only decision. A denial invalidates even a previous approval.
    pub fn decide(&mut self, id: Handle, allow: bool) -> Result<(), Error> {
        self.decide_at(id, allow, Instant::now())
    }
    fn decide_at(&mut self, id: Handle, allow: bool, now: Instant) -> Result<(), Error> {
        let i = self.index(id)?;
        if !allow {
            self.pending.swap_remove(i);
            return Ok(());
        }
        let entry = &mut self.pending[i];
        if entry.approved_until.is_some() {
            return Err(Error::Invalid);
        }
        entry.approved_until = Some(now + APPROVAL_TTL);
        Ok(())
    }
    pub fn execute(&mut self, actor: Actor, id: Handle) -> Result<u64, Error> {
        self.execute_at(actor, id, Instant::now())
    }
    fn execute_at(&mut self, actor: Actor, id: Handle, now: Instant) -> Result<u64, Error> {
        let i = self.index(id)?;
        if self.pending[i].request.owner != actor {
            return Err(Error::Forbidden);
        }
        let until = self.pending[i].approved_until.ok_or(Error::Pending)?;
        // Consume first. No caller-supplied replacement payload is accepted.
        let request = self.pending.swap_remove(i).request;
        if now >= until {
            return Err(Error::Expired);
        }
        if request.base != self.revision {
            return Err(Error::Stale);
        }
        self.revision = self.revision.checked_add(1).ok_or(Error::Exhausted)?;
        self.document = request.text;
        Ok(self.revision)
    }
    pub fn fixture(&self) -> (&str, u64) {
        (&self.document, self.revision)
    }
    pub fn stop(&mut self) {
        self.pending.clear();
        self.stopped = true;
    }
}
#[test]
fn expiry_is_inclusive_and_consumes_the_handle() {
    let mut b = Broker::default();
    let t = Instant::now();
    let id = b.propose(Actor::Editor, "test").unwrap();
    b.decide_at(id, true, t).unwrap();
    assert_eq!(
        b.execute_at(Actor::Editor, id, t + APPROVAL_TTL),
        Err(Error::Expired)
    );
    assert_eq!(b.execute(Actor::Editor, id), Err(Error::Unknown));
    assert_eq!(b.fixture(), ("", 0));
}
