//! Process-local capability model with a synthetic document. No OS authentication.
#![forbid(unsafe_code)]
pub mod assistant;
pub mod review;
pub mod store;
use std::sync::{Arc, Mutex, MutexGuard, Weak};
use std::time::{Duration, Instant};
pub const APPROVAL_TTL: Duration = Duration::from_secs(60);

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Role {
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
    Revoked,
    Invalid,
    Unknown,
    Pending,
    Expired,
    Stale,
    Busy,
    Exhausted,
}

// Retaining a handle keeps its unique allocation live. Never serialize pointers.
#[derive(Clone, Debug)]
pub struct Handle(Arc<()>);
impl PartialEq for Handle {
    fn eq(&self, other: &Self) -> bool {
        Arc::ptr_eq(&self.0, &other.0)
    }
}
impl Eq for Handle {}
#[derive(Clone, Debug)]
pub struct Proposal {
    pub base: u64,
    pub text: String,
}
struct Session {
    role: Role,
    revoked: std::sync::atomic::AtomicBool,
}
struct Entry {
    id: Handle,
    owner: Weak<Session>,
    request: Proposal,
    deadline: Option<Instant>,
}
#[derive(Default)]
struct State {
    stopped: bool,
    revision: u64,
    pending: Vec<Entry>,
    document: String,
}
type Shared = Arc<Mutex<State>>;
fn active(inner: &Shared) -> Result<MutexGuard<'_, State>, Error> {
    let state = inner.lock().map_err(|_| Error::Stopped)?;
    if state.stopped {
        return Err(Error::Stopped);
    }
    Ok(state)
}
impl State {
    fn index(&self, id: &Handle) -> Result<usize, Error> {
        self.pending
            .iter()
            .position(|e| e.id == *id)
            .ok_or(Error::Unknown)
    }
    fn owned(&self, id: &Handle, who: &Arc<Session>) -> Result<usize, Error> {
        let i = self.index(id)?;
        if !self.pending[i].owner.ptr_eq(&Arc::downgrade(who)) {
            return Err(Error::Forbidden);
        }
        Ok(i)
    }
}
pub struct Broker(Shared);
pub struct Reviewer(Shared);
/// Only the host retains the enrollment and reviewer capabilities.
/// An agent cannot approve its own request.
/// ```compile_fail
/// use ridge_policy::{Broker,Role};
/// let (broker,_) = Broker::new();
/// let a = broker.session(Role::Editor);
/// a.decide(&a.propose("x").unwrap(),true);
/// ```
/// ```compile_fail
/// use ridge_policy::{Agent,Reviewer};
/// fn elevate(agent:Agent)->Reviewer { Reviewer(agent.inner) }
/// ```
pub struct Agent {
    inner: Shared,
    who: Arc<Session>,
}
impl Broker {
    pub fn new() -> (Self, Reviewer) {
        let inner = Shared::default();
        (Self(inner.clone()), Reviewer(inner))
    }
    pub fn session(&self, role: Role) -> Agent {
        Agent {
            inner: self.0.clone(),
            who: Arc::new(Session {
                role,
                revoked: false.into(),
            }),
        }
    }
}
impl Agent {
    fn state(&self) -> Result<MutexGuard<'_, State>, Error> {
        let state = active(&self.inner)?;
        if self.who.revoked.load(std::sync::atomic::Ordering::Relaxed) {
            return Err(Error::Revoked);
        }
        Ok(state)
    }
    pub fn read(&self, resource: Resource) -> Result<&'static str, Error> {
        let _guard = self.state()?;
        match resource {
            Resource::PublicGuide => Ok("Ridge fixture guide"),
            Resource::PrivateProfile => Err(Error::Forbidden),
        }
    }
    pub fn propose(&self, text: &str) -> Result<Handle, Error> {
        let mut state = self.state()?;
        if self.who.role != Role::Editor {
            return Err(Error::Forbidden);
        }
        if text.len() > 4096 || text.trim().is_empty() || text.chars().any(char::is_control) {
            return Err(Error::Invalid);
        }
        let now = Instant::now();
        state
            .pending
            .retain(|e| e.owner.strong_count() > 0 && e.deadline.is_none_or(|end| end > now));
        if state.pending.len() >= 32 {
            return Err(Error::Busy);
        }
        let id = Handle(Arc::new(()));
        let request = Proposal {
            base: state.revision,
            text: text.to_owned(),
        };
        state.pending.push(Entry {
            id: id.clone(),
            owner: Arc::downgrade(&self.who),
            request,
            deadline: None,
        });
        Ok(id)
    }
    pub fn cancel(&self, id: &Handle) -> Result<(), Error> {
        let mut s = self.state()?;
        let i = s.owned(id, &self.who)?;
        s.pending.swap_remove(i);
        Ok(())
    }
    pub fn execute(&self, id: &Handle) -> Result<u64, Error> {
        self.execute_with(id, Instant::now)
    }
    fn execute_with(&self, id: &Handle, clock: impl FnOnce() -> Instant) -> Result<u64, Error> {
        let mut s = self.state()?;
        let i = s.owned(id, &self.who)?;
        let end = s.pending[i].deadline.ok_or(Error::Pending)?;
        // Consume under the lock, before applying the stored payload.
        let req = s.pending.swap_remove(i).request;
        if clock() >= end {
            return Err(Error::Expired);
        }
        if req.base != s.revision {
            return Err(Error::Stale);
        }
        s.revision = s.revision.checked_add(1).ok_or(Error::Exhausted)?;
        s.document = req.text;
        Ok(s.revision)
    }
}
impl Reviewer {
    pub fn review(&self, id: &Handle) -> Result<Proposal, Error> {
        let s = active(&self.0)?;
        Ok(s.pending[s.index(id)?].request.clone())
    }
    pub fn decide(&self, id: &Handle, allow: bool) -> Result<(), Error> {
        let mut s = active(&self.0)?;
        let i = s.index(id)?;
        if !allow {
            s.pending.swap_remove(i);
            return Ok(());
        }
        let entry = &mut s.pending[i];
        if entry.deadline.is_some() {
            return Err(Error::Invalid);
        }
        if entry.owner.strong_count() == 0 {
            return Err(Error::Unknown);
        }
        entry.deadline = Some(Instant::now() + APPROVAL_TTL);
        Ok(())
    }
    pub fn revoke(&self, a: &Agent) -> Result<(), Error> {
        let mut s = active(&self.0)?;
        if !Arc::ptr_eq(&self.0, &a.inner) {
            return Err(Error::Forbidden);
        }
        a.who
            .revoked
            .store(true, std::sync::atomic::Ordering::Relaxed);
        s.pending
            .retain(|e| !e.owner.ptr_eq(&Arc::downgrade(&a.who)));
        Ok(())
    }
    pub fn fixture(&self) -> (String, u64) {
        let s = self.0.lock().expect("fixture poisoned");
        (s.document.clone(), s.revision)
    }
    pub fn stop(&self) {
        if let Ok(mut s) = self.0.lock() {
            s.stopped = true;
            s.pending.clear();
        }
    }
}
#[test]
fn deadline_is_exclusive() {
    let (b, r) = Broker::new();
    let a = b.session(Role::Editor);
    let h = a.propose("late").unwrap();
    r.decide(&h, true).unwrap();
    let end = r.0.lock().unwrap().pending[0].deadline.unwrap();
    assert_eq!(a.execute_with(&h, || end), Err(Error::Expired));
    assert_eq!(a.execute(&h), Err(Error::Unknown));
    assert_eq!(r.fixture().1, 0);
}
