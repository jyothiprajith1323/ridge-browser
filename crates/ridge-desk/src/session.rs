//! The reviewer behind the window: the unchanged 0.6 reviewer on a background thread, the
//! separate `ridge` worker it launches, and a watcher for cancellation and worker loss.
//!
//! The decider given to the reviewer can only return `Deny`. This module has no way to approve.
use crate::decision::{Decision, Event, Phase};
use ridge_policy::{
    review::{Config, Reviewer, SystemClock, Verdict, View},
    store::{viewer::Watch, Store},
};
use std::{
    path::PathBuf,
    process::Child,
    sync::{
        atomic::{AtomicBool, Ordering},
        mpsc, Arc,
    },
    time::{Duration, Instant},
};

const WATCH: Duration = Duration::from_millis(250);

enum Message {
    Launched(Child),
    Request(View),
    Observed(Event),
    Finished(Result<(), &'static str>),
}

pub struct Session {
    messages: mpsc::Receiver<Message>,
    deny: mpsc::Sender<()>,
    stop: Arc<AtomicBool>,
    reviewer: Option<std::thread::JoinHandle<()>>,
    child: Option<Child>,
    observed: Option<Event>,
    started: Instant,
    ttl: Duration,
    pub decision: Decision,
    pub view: Option<View>,
    /// A fixed, path-free reason when the review never started.
    pub problem: Option<&'static str>,
    finished: bool,
}

impl Session {
    /// `worker` is the `ridge` binary. `wake` asks the window to repaint.
    pub fn start(
        db: PathBuf,
        job: i64,
        ttl: Duration,
        worker: PathBuf,
        wake: impl Fn() + Send + Clone + 'static,
    ) -> Self {
        let (tx, messages) = mpsc::channel();
        let (deny, denied) = mpsc::channel::<()>();
        let stop = Arc::new(AtomicBool::new(false));

        let watch = (tx.clone(), stop.clone(), db.clone(), wake.clone());
        std::thread::spawn(move || {
            let (tx, stop, db, wake) = watch;
            let mut watch = None;
            let mut last = None;
            while !stop.load(Ordering::Relaxed) {
                if watch.is_none() {
                    watch = Watch::open(&db, job).ok();
                }
                if let Some(Ok(now)) = watch.as_ref().map(Watch::read) {
                    // Wake the window only when something changed.
                    if last != Some(now) {
                        last = Some(now);
                        let (state, fence, revision) = now;
                        let event = Event::Observed {
                            state,
                            fence: fence as u64,
                            revision: revision as u64,
                        };
                        if tx.send(Message::Observed(event)).is_err() {
                            return;
                        }
                        wake();
                    }
                }
                std::thread::sleep(WATCH);
            }
        });

        let reviewer = std::thread::spawn(move || {
            let result = (|| {
                if !worker.is_file() {
                    return Err("The `ridge` binary was not found next to this program.");
                }
                let store = Store::open(&db).map_err(|_| "The database could not be opened.")?;
                let cfg = Config {
                    ttl,
                    ..Config::default()
                };
                let mut reviewer = Reviewer::bind(store, Arc::new(SystemClock), cfg)
                    .map_err(|_| "The private review endpoint could not be created.")?;
                let (child, expected) = reviewer.launch(&worker, job).map_err(|_| {
                    "This job cannot be reviewed now. It may be finished or claimed."
                })?;
                let _ = tx.send(Message::Launched(child));
                wake();
                let mut decider = |view: &View| {
                    let _ = tx.send(Message::Request(view.clone()));
                    wake();
                    // A message, a closed window or silence: all of them deny. Waiting a little
                    // past the window lets the reviewer record silence as expired.
                    let _ = denied.recv_timeout(ttl + Duration::from_millis(100));
                    Verdict::Deny
                };
                reviewer
                    .serve(&expected, &mut decider)
                    .map(|_| ())
                    .map_err(|_| "The review session ended with an error.")
            })();
            let _ = tx.send(Message::Finished(result));
            wake();
        });

        Self {
            messages,
            deny,
            stop,
            reviewer: Some(reviewer),
            child: None,
            observed: None,
            started: Instant::now(),
            ttl,
            decision: Decision::default(),
            view: None,
            problem: None,
            finished: false,
        }
    }

    pub fn now_ms(&self) -> u64 {
        self.started.elapsed().as_millis() as u64
    }
    pub fn remaining(&self) -> Option<Duration> {
        match self.decision.phase() {
            Phase::Waiting { deadline_ms, .. } => Some(Duration::from_millis(
                deadline_ms.saturating_sub(self.now_ms()),
            )),
            _ => None,
        }
    }
    pub fn worker_id(&self) -> Option<u32> {
        self.child.as_ref().map(Child::id)
    }
    pub fn reviewer_done(&self) -> bool {
        self.finished
    }

    fn apply(&mut self, event: Event) {
        if self.decision.apply(event) {
            // Release the decider. It denies.
            let _ = self.deny.send(());
            self.stop.store(true, Ordering::Relaxed);
        }
    }
    pub fn deny(&mut self) {
        self.apply(Event::Deny);
    }

    /// Take in everything that happened since the last call.
    pub fn poll(&mut self) {
        // Look at the worker first so that its queued request is shown before its exit.
        let exited = self
            .child
            .as_mut()
            .is_some_and(|c| matches!(c.try_wait(), Ok(Some(_))));
        loop {
            match self.messages.try_recv() {
                Ok(Message::Launched(child)) => self.child = Some(child),
                Ok(Message::Request(view)) => {
                    let deadline_ms = self.now_ms() + self.ttl.as_millis() as u64;
                    self.apply(Event::Requested {
                        deadline_ms,
                        fence: view.fence,
                        revision: view.revision,
                    });
                    self.view.get_or_insert(view);
                    // A change newer than the request that was seen just before it arrived
                    // still counts. Older observations describe the job before the claim.
                    if let Some(seen @ Event::Observed { revision, .. }) = self.observed {
                        if revision > self.view.as_ref().map_or(u64::MAX, |v| v.revision) {
                            self.apply(seen);
                        }
                    }
                }
                Ok(Message::Observed(event)) => {
                    self.observed = Some(event);
                    self.apply(event);
                }
                Ok(Message::Finished(result)) => {
                    self.finished = true;
                    self.problem = result.err();
                    let now_ms = self.now_ms();
                    self.apply(Event::Tick { now_ms });
                    self.apply(Event::ReviewerStopped);
                }
                Err(_) => break,
            }
        }
        let now_ms = self.now_ms();
        self.apply(Event::Tick { now_ms });
        if exited {
            self.apply(Event::WorkerExited);
        }
    }

    /// Deny, then give the reviewer a moment to record it and release the job. A job it could
    /// not release lapses with its lease and `reconcile` marks it interrupted.
    pub fn close(&mut self) {
        self.apply(Event::Close);
        let _ = self.deny.send(());
        let end = Instant::now() + Duration::from_secs(3);
        while self.reviewer.as_ref().is_some_and(|t| !t.is_finished()) && Instant::now() < end {
            std::thread::sleep(Duration::from_millis(10));
        }
        if let Some(thread) = self.reviewer.take() {
            if thread.is_finished() {
                let _ = thread.join();
                self.finished = true;
            }
        }
        if let Some(mut child) = self.child.take() {
            // Only the worker this session started.
            if !matches!(child.try_wait(), Ok(Some(_))) {
                let _ = child.kill();
            }
            let _ = child.wait();
        }
        self.stop.store(true, Ordering::Relaxed);
    }
}
impl Drop for Session {
    fn drop(&mut self) {
        self.close();
    }
}
