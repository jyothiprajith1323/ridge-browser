//! The life of one request as the review window sees it. Pure: no clock, I/O or UI.
//!
//! There is deliberately no approve event. Every path ends in a state that denies or has
//! already lost the request.
use ridge_policy::store::State;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Outcome {
    Denied,
    Closed,
    Expired,
    Cancelled,
    Stale,
    WorkerLost,
    Failed,
}
impl Outcome {
    pub fn title(self) -> &'static str {
        match self {
            Self::Denied => "Denied",
            Self::Closed => "Closed without approval",
            Self::Expired => "Expired",
            Self::Cancelled => "Job cancelled",
            Self::Stale => "Request is stale",
            Self::WorkerLost => "Worker exited",
            Self::Failed => "Review could not continue",
        }
    }
    pub fn explanation(self) -> &'static str {
        match self {
            Self::Denied => {
                "Nothing ran. The job is released as interrupted and needs a fresh review."
            }
            Self::Closed => "Closing the window denies. Nothing ran.",
            Self::Expired => "The decision window ran out. Silence denies. Nothing ran.",
            Self::Cancelled => "The job was cancelled while waiting. Nothing ran.",
            Self::Stale => "The stored job no longer matches this request, so it was refused.",
            Self::WorkerLost => "The worker process ended while waiting. Nothing ran.",
            Self::Failed => "The reviewer stopped before a decision. Nothing was approved.",
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Phase {
    Connecting,
    Waiting {
        deadline_ms: u64,
        fence: u64,
        revision: u64,
    },
    Ended(Outcome),
}

#[derive(Debug, Clone, Copy)]
pub enum Event {
    Requested {
        deadline_ms: u64,
        fence: u64,
        revision: u64,
    },
    Deny,
    Close,
    Tick {
        now_ms: u64,
    },
    Observed {
        state: State,
        fence: u64,
        revision: u64,
    },
    WorkerExited,
    ReviewerStopped,
}

#[derive(Debug, Clone, Copy)]
pub struct Decision {
    phase: Phase,
}
impl Default for Decision {
    fn default() -> Self {
        Self {
            phase: Phase::Connecting,
        }
    }
}
impl Decision {
    pub fn phase(&self) -> Phase {
        self.phase
    }
    /// Returns true exactly once, when the request ends. Everything after that is discarded.
    pub fn apply(&mut self, event: Event) -> bool {
        use Phase::*;
        let next = match (self.phase, event) {
            (Ended(_), _) => return false,
            (
                Connecting,
                Event::Requested {
                    deadline_ms,
                    fence,
                    revision,
                },
            ) => Waiting {
                deadline_ms,
                fence,
                revision,
            },
            // A second request never replaces the one on screen.
            (_, Event::Requested { .. }) => return false,
            (_, Event::Deny) => Ended(Outcome::Denied),
            (_, Event::Close) => Ended(Outcome::Closed),
            (Waiting { deadline_ms, .. }, Event::Tick { now_ms }) if now_ms >= deadline_ms => {
                Ended(Outcome::Expired)
            }
            (_, Event::Tick { .. }) => return false,
            (
                _,
                Event::Observed {
                    state: State::Cancelled,
                    ..
                },
            ) => Ended(Outcome::Cancelled),
            (
                Waiting {
                    fence, revision, ..
                },
                Event::Observed {
                    state,
                    fence: f,
                    revision: r,
                },
            ) if state != State::AwaitingApproval || f != fence || r != revision => {
                Ended(Outcome::Stale)
            }
            (_, Event::Observed { .. }) => return false,
            (_, Event::WorkerExited) => Ended(Outcome::WorkerLost),
            (_, Event::ReviewerStopped) => Ended(Outcome::Failed),
        };
        self.phase = next;
        matches!(next, Ended(_))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn waiting() -> Decision {
        let mut d = Decision::default();
        assert!(!d.apply(Event::Requested {
            deadline_ms: 1_000,
            fence: 2,
            revision: 3,
        }));
        d
    }
    fn ends(event: Event) -> Outcome {
        let mut d = waiting();
        assert!(d.apply(event));
        match d.phase() {
            Phase::Ended(o) => o,
            other => panic!("{other:?}"),
        }
    }
    fn observed(state: State, fence: u64, revision: u64) -> Event {
        Event::Observed {
            state,
            fence,
            revision,
        }
    }

    #[test]
    fn deny_close_cancel_stale_and_worker_loss_end_the_request() {
        assert_eq!(ends(Event::Deny), Outcome::Denied);
        assert_eq!(ends(Event::Close), Outcome::Closed);
        assert_eq!(ends(observed(State::Cancelled, 2, 4)), Outcome::Cancelled);
        assert_eq!(
            ends(observed(State::AwaitingApproval, 2, 4)),
            Outcome::Stale
        );
        assert_eq!(
            ends(observed(State::AwaitingApproval, 3, 3)),
            Outcome::Stale
        );
        assert_eq!(ends(observed(State::Interrupted, 2, 3)), Outcome::Stale);
        assert_eq!(ends(Event::WorkerExited), Outcome::WorkerLost);
        assert_eq!(ends(Event::ReviewerStopped), Outcome::Failed);
    }

    #[test]
    fn expiry_is_exact_and_an_unchanged_job_keeps_waiting() {
        let mut d = waiting();
        assert!(!d.apply(Event::Tick { now_ms: 999 }));
        assert!(!d.apply(observed(State::AwaitingApproval, 2, 3)));
        assert!(d.apply(Event::Tick { now_ms: 1_000 }));
        assert_eq!(d.phase(), Phase::Ended(Outcome::Expired));
    }

    #[test]
    fn late_and_duplicate_events_are_discarded() {
        let mut d = waiting();
        assert!(!d.apply(Event::Requested {
            deadline_ms: 9_999,
            fence: 9,
            revision: 9,
        }));
        assert!(d.apply(Event::Deny));
        for late in [
            Event::Deny,
            Event::Close,
            Event::WorkerExited,
            Event::Tick { now_ms: u64::MAX },
            Event::Requested {
                deadline_ms: 9_999,
                fence: 2,
                revision: 3,
            },
        ] {
            assert!(!d.apply(late));
            assert_eq!(d.phase(), Phase::Ended(Outcome::Denied));
        }
    }
}
