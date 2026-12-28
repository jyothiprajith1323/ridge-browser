//! Requests and approvals as a library, with a clock that the test sets.
use ridge_policy::assistant::*;
use std::cell::Cell;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU32, Ordering};

const ME: (&str, &str) = ("claude-code", "personal");
const MARK: &str = "canary-93be";
thread_local!(static TIME: Cell<i64> = const { Cell::new(1_798_000_000) });
fn clock() -> i64 {
    TIME.get()
}
fn pass(seconds: i64) {
    TIME.set(TIME.get() + seconds)
}

/// The file itself, as another program would open it. Ridge keeps the journal open, so on Windows it
/// can be emptied but not deleted.
fn raw(file: &std::path::Path) -> rusqlite::Connection {
    let db = rusqlite::Connection::open(file).unwrap();
    db.execute_batch("PRAGMA journal_mode=TRUNCATE").unwrap();
    db
}

struct Place(PathBuf);
impl Place {
    fn empty() -> Self {
        static NEXT: AtomicU32 = AtomicU32::new(0);
        let n = NEXT.fetch_add(1, Ordering::Relaxed);
        Self(std::env::temp_dir().join(format!("ridge-requests-{}-{n}", std::process::id())))
    }
    fn new() -> Self {
        let place = Self::empty();
        Workspace::create(&place.folder()).unwrap();
        let mut owner = place.owner();
        owner.enroll(ME.0, ME.1).unwrap();
        owner.allow(ME.0, ME.1, Group::Requests, true).unwrap();
        place
    }
    fn folder(&self) -> PathBuf {
        self.0.join("w")
    }
    fn file(&self) -> PathBuf {
        self.folder().join("assistant.db")
    }
    fn owner(&self) -> Workspace {
        Workspace::open_at(&self.folder(), clock).unwrap()
    }
    fn session(&self) -> Session {
        self.owner().session(ME.0, ME.1).unwrap()
    }
    /// A new draft and a request for it.
    fn ask(&self) -> Request {
        let mut s = self.session();
        let id = s.create("post", MARK, MARK).unwrap().id;
        s.request(id, 1, "practice", None).unwrap()
    }
    fn approved(&self) -> i64 {
        let r = self.ask();
        self.owner().approve(r.id, &r.digest).unwrap();
        r.id
    }
    fn state(&self, id: i64) -> String {
        self.owner().request(id).unwrap().state
    }
    fn holds(&self, text: &str) -> bool {
        let data = std::fs::read(self.file()).unwrap();
        data.windows(text.len()).any(|w| w == text.as_bytes())
    }
}
impl Drop for Place {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

#[test]
fn an_approved_request_goes_once() {
    let place = Place::new();
    let mut s = place.session();
    let draft = s.create("post", "News", "The first text").unwrap().id;
    assert_eq!(s.request(draft, 2, "practice", None), Err(Refusal::Changed));
    assert_eq!(s.request(draft, 1, "linkedin", None), Err(Refusal::RealOff));
    assert_eq!(
        s.request(draft, 1, "elsewhere", None),
        Err(Refusal::Invalid)
    );
    let asked = s.request(draft, 1, "practice", None).unwrap();
    // What the owner is shown stays as it was asked for.
    let edit = Edit {
        text: Some("Another text"),
        ..Edit::default()
    };
    s.update(draft, 1, edit).unwrap();
    let mut owner = place.owner();
    let shown = owner.request(asked.id).unwrap();
    assert_eq!(shown, asked);
    assert_eq!(shown.text, "The first text");
    assert_eq!(owner.claim(asked.id), Err(Refusal::Changed), "no yes yet");
    assert_eq!(owner.approve(asked.id, &[0; 32]), Err(Refusal::Changed));
    owner.approve(asked.id, &shown.digest).unwrap();
    assert_eq!(owner.claim(asked.id).unwrap().text, "The first text");
    assert_eq!(owner.claim(asked.id), Err(Refusal::Changed), "only once");
    assert_eq!(owner.finish(asked.id, "perhaps"), Err(Refusal::Invalid));
    owner.finish(asked.id, "sent").unwrap();
    assert_eq!(owner.finish(asked.id, "failed"), Err(Refusal::Changed));
    let after = s.requests().unwrap().pop().unwrap();
    assert_eq!((after.state.as_str(), after.text.as_str()), ("sent", ""));
    assert_eq!(after.digest, asked.digest);
    assert!(!place.holds("The first text"));
    let rows = format!("{:?}", owner.history(None, 100).unwrap());
    assert!(rows.contains("request.approve") && !rows.contains("News"));
}

#[test]
fn an_approval_ends_with_time_switch_and_permission() {
    let place = Place::new();
    let id = place.approved();
    pass(599);
    assert_eq!(place.state(id), "approved");
    pass(1);
    assert_eq!(place.owner().claim(id), Err(Refusal::Changed));
    assert_eq!(place.state(id), "expired");
    for stop in 0..3 {
        let (id, waiting) = (place.approved(), place.ask());
        let mut owner = place.owner();
        match stop {
            0 => owner.switch(None, true).unwrap(),
            1 => owner.switch(Some(ME.0), true).unwrap(),
            _ => owner.allow(ME.0, ME.1, Group::Requests, false).unwrap(),
        }
        assert_eq!(place.state(id), "expired", "{stop}");
        let no = owner.approve(waiting.id, &waiting.digest).unwrap_err();
        assert!([Refusal::Off, Refusal::NotAllowed].contains(&no));
        owner.switch(None, false).unwrap();
        owner.switch(Some(ME.0), false).unwrap();
        owner.allow(ME.0, ME.1, Group::Requests, true).unwrap();
        assert_eq!(owner.claim(id), Err(Refusal::Changed), "not alive again");
    }
    // A clock that was set back does not make an approval last longer.
    let id = place.approved();
    pass(-3600);
    assert_eq!(place.state(id), "expired");
    let waiting = place.ask().id;
    pass(7 * 86_400);
    assert_eq!(place.state(waiting), "expired");
}

#[test]
fn a_claim_without_a_report_is_doubtful_and_never_repeated() {
    let place = Place::new();
    let id = place.approved();
    place.owner().claim(id).unwrap(); // and the program ends here
    pass(300);
    let mut owner = place.owner();
    let r = owner.request(id).unwrap();
    // The text stays, so that the owner can compare.
    assert_eq!((r.state.as_str(), r.text.as_str()), ("unknown", MARK));
    assert_eq!(owner.claim(id), Err(Refusal::Changed));
    assert_eq!(owner.finish(id, "sent"), Err(Refusal::Changed), "too late");
    assert_eq!(owner.refuse(id), Err(Refusal::Changed));
    owner.settle(id, "failed").unwrap();
    let r = owner.request(id).unwrap();
    assert_eq!((r.state.as_str(), r.text.as_str()), ("failed", ""));
    let id = place.approved();
    assert_eq!(owner.settle(id, "sent"), Err(Refusal::Changed));
}

#[test]
fn two_programs_cannot_take_the_same_approval() {
    let place = Place::new();
    for _ in 0..5 {
        let id = place.approved();
        let folder = place.folder();
        let taken = std::thread::scope(|scope| {
            let all: Vec<_> = (0..4)
                .map(|_| {
                    let folder = &folder;
                    scope.spawn(move || {
                        let mut owner = Workspace::open_at(folder, clock).unwrap();
                        match owner.claim(id) {
                            Ok(_) => 1,
                            Err(Refusal::Changed) => 0,
                            Err(other) => panic!("{other:?}"),
                        }
                    })
                })
                .collect();
            all.into_iter().map(|t| t.join().unwrap()).sum::<i32>()
        });
        assert_eq!(taken, 1);
    }
}

#[test]
fn requests_are_off_at_first_bounded_and_private() {
    let place = Place::new();
    let mut owner = place.owner();
    owner.enroll("codex", "personal").unwrap();
    let mut codex = place.owner().session("codex", "personal").unwrap();
    let theirs = codex.create("note", "", "x").unwrap().id;
    assert_eq!(
        codex.request(theirs, 1, "practice", None),
        Err(Refusal::NotAllowed)
    );
    owner
        .allow("codex", "personal", Group::Requests, true)
        .unwrap();
    let mine = place.ask();
    assert!(codex.requests().unwrap().is_empty());
    assert_eq!(codex.withdraw(mine.id), Err(Refusal::NotFound));
    assert_eq!(
        codex.request(mine.draft, 1, "practice", None),
        Err(Refusal::NotFound)
    );
    let mut s = place.session();
    assert_eq!(
        s.request(mine.draft, 1, "practice", None),
        Err(Refusal::Already)
    );
    s.withdraw(mine.id).unwrap();
    assert_eq!(s.withdraw(mine.id), Err(Refusal::Changed));
    let late = owner.approve(mine.id, &mine.digest);
    assert_eq!(late, Err(Refusal::Changed), "taken back");
    owner.limit(ME.0, ME.1, "requests", 22).unwrap();
    let first = place.ask().id;
    for _ in 1..20 {
        place.ask();
    }
    let id = s.create("note", "", "x").unwrap().id;
    assert_eq!(s.request(id, 1, "practice", None), Err(Refusal::Full));
    owner.refuse(first).unwrap();
    s.request(id, 1, "practice", None).unwrap();
    s.withdraw(first + 1).unwrap();
    let id = s.create("note", "", "x").unwrap().id;
    assert_eq!(s.request(id, 1, "practice", None), Err(Refusal::Limit));
}

#[test]
fn delete_all_leaves_no_text_in_requests() {
    let place = Place::new();
    let (waiting, approved, doubtful) = (place.ask().id, place.approved(), place.approved());
    let mut owner = place.owner();
    owner.claim(doubtful).unwrap();
    owner.finish(doubtful, "unknown").unwrap();
    assert!(place.holds(MARK));
    assert_eq!(owner.delete(None), Ok(3));
    assert!(!place.holds(MARK));
    assert_eq!(place.state(waiting), "refused");
    assert_eq!(place.state(approved), "refused");
    assert_eq!(place.state(doubtful), "unknown", "still to be settled");
}

#[test]
fn a_request_changed_in_the_file_is_not_let_go() {
    let place = Place::new();
    let db = raw(&place.file());
    let change = |id: i64| {
        let sql = "UPDATE request SET text = 'something else' WHERE id = ?1";
        assert_eq!(db.execute(sql, [id]).unwrap(), 1);
    };
    let asked = place.ask();
    change(asked.id);
    let mut owner = place.owner();
    let refused = owner.approve(asked.id, &asked.digest);
    assert_eq!(refused, Err(Refusal::Changed));
    let approved = place.approved();
    change(approved);
    assert_eq!(owner.claim(approved), Err(Refusal::Changed));
}

#[test]
fn the_account_and_picture_are_the_owners_and_part_of_the_approval() {
    let place = Place::new();
    let pretend = || place.owner().with_pretend_services();
    let mut s = pretend().session(ME.0, ME.1).unwrap();
    let draft = s.create("post", "News", "Text").unwrap().id;
    let post = s.request(draft, 1, "linkedin", None).unwrap();
    let photo = s.request(draft, 1, "instagram", None).unwrap();
    // Too long is refused before anyone is asked. Characters count, not bytes.
    for (place, most) in [("linkedin", 3000), ("instagram", 2200)] {
        let fits = s.create("post", "", &"é".repeat(most)).unwrap().id;
        let long = s.create("post", "", &"é".repeat(most + 1)).unwrap().id;
        assert!(s.request(fits, 1, place, None).is_ok());
        assert_eq!(s.request(long, 1, place, None), Err(Refusal::Invalid));
    }
    let mut owner = pretend();
    assert_eq!(owner.approve(post.id, &post.digest), Err(Refusal::Invalid));
    let good = "https://pictures.example/a.jpg";
    let sha256 = [7; 32];
    let at = |address| Some(Picture { address, sha256 });
    for (id, account, image) in [
        (post.id, "", None),
        (post.id, "42/../43", None),
        (post.id, "42", at(good)),
        (photo.id, "43", None),
        (photo.id, "43", at("http://pictures.example/a.jpg")),
        (photo.id, "43", at("https://127.0.0.1/a.jpg")),
        (photo.id, "43", at("https://pictures.example/")),
        (photo.id, "43", at("https://me@pictures.example/a.jpg")),
        (photo.id, "43", at("https://pictures.example/a b.jpg")),
    ] {
        assert_eq!(owner.aim(id, account, image), Err(Refusal::Invalid));
    }
    owner.aim(post.id, "42", None).unwrap();
    owner.aim(photo.id, "43", at(good)).unwrap();
    let shown = owner.request(post.id).unwrap();
    assert_eq!(shown.details, r#"{"account":"42"}"#);
    // A yes to another account does not count.
    owner.aim(post.id, "44", None).unwrap();
    assert_eq!(owner.approve(post.id, &shown.digest), Err(Refusal::Changed));
    let shown = owner.request(post.id).unwrap();
    owner.approve(post.id, &shown.digest).unwrap();
    assert_eq!(owner.aim(post.id, "42", None), Err(Refusal::NotFound));
    // This version of Ridge lets neither go, whatever the file says.
    let mut real = place.owner();
    assert_eq!(real.destinations(), ["practice"]);
    assert_eq!(real.claim(post.id), Err(Refusal::RealOff));
    let photo = owner.request(photo.id).unwrap();
    assert!(photo.details.contains(good) && photo.details.contains(&hex(&sha256)));
    assert_eq!(real.aim(photo.id, "43", at(good)), Err(Refusal::RealOff));
    assert_eq!(real.approve(photo.id, &photo.digest), Err(Refusal::RealOff));
    assert_eq!(owner.claim(post.id).unwrap().details, shown.details);
}

#[test]
fn the_review_shows_what_is_hidden() {
    let text = "Hi\u{200b} there\u{202e}\nTo: \u{1b}[2Jyou\u{a0}\u{e0041}";
    assert_eq!(
        for_review(text),
        "| Hi<U+200B> there<U+202E>\n| To: <U+001B>[2Jyou<U+00A0><U+E0041>\n"
    );
    assert_eq!(for_review("నమస్తే é 漢"), "| నమస్తే é 漢\n");
}

#[test]
fn an_event_is_checked_and_approved_as_a_whole() {
    let place = Place::new();
    let pretend = || place.owner().with_pretend_services();
    let mut s = pretend().session(ME.0, ME.1).unwrap();
    let draft = s.create("note", "Lunch", "Bring the plan").unwrap().id;
    let bare = s.create("note", "", "No title").unwrap().id;
    let html = s.create("note", "T", "<b>Bold</b>").unwrap().id;
    let event = |start, end| Event {
        start,
        end,
        place: Some(MARK),
        change: None,
    };
    let day = event("2027-02-28", "2027-03-01");
    for (id, destination, wrong) in [
        (draft, "calendar", None),
        (draft, "practice", Some(day)),
        (bare, "calendar", Some(day)),
        (html, "calendar", Some(day)),
        (
            draft,
            "calendar",
            Some(Event {
                change: Some(("abc123", "W/\"1\"")),
                ..day
            }),
        ),
        (draft, "calendar", Some(event("2027-02-28", "2027-02-28"))),
        (draft, "calendar", Some(event("2027-02-29", "2027-03-01"))),
        (
            draft,
            "calendar",
            Some(event("2027-02-28", "2027-02-28T10:00:00Z")),
        ),
        (
            draft,
            "calendar",
            Some(event("2027-02-28T09:00:00", "2027-02-28T10:00:00")),
        ),
        // Later on the clock, but earlier in time.
        (
            draft,
            "calendar",
            Some(event("2027-02-28T09:00:00Z", "2027-02-28T10:00:00+05:30")),
        ),
        (
            draft,
            "calendar",
            Some(Event {
                change: Some(("../other", "\"1\"")),
                ..day
            }),
        ),
    ] {
        assert_eq!(s.request(id, 1, destination, wrong), Err(Refusal::Invalid));
    }
    let moment = Event {
        change: Some(("abc123_20270228", "\"33\"")),
        ..event("2027-02-28T09:00:00-08:00", "2027-02-28T10:00:00-08:00")
    };
    let asked = s.request(draft, 1, "calendar", Some(moment)).unwrap();
    let details: serde_json::Value = serde_json::from_str(&asked.details).unwrap();
    assert_eq!(details["change"]["etag"], "\"33\"");
    assert_eq!(details["start"], "2027-02-28T09:00:00-08:00");
    let mut owner = pretend();
    // There is no account to choose, and changed details do not go out.
    assert_eq!(owner.aim(asked.id, "42", None), Err(Refusal::Invalid));
    owner.approve(asked.id, &asked.digest).unwrap();
    let db = raw(&place.file());
    let set = "UPDATE request SET details = replace(details, 'T10', ?1)";
    db.execute(set, ["T11"]).unwrap();
    assert_eq!(owner.claim(asked.id), Err(Refusal::Changed));
    let back = "UPDATE request SET details = replace(details, 'T11', ?1)";
    db.execute(back, ["T10"]).unwrap();
    owner.claim(asked.id).unwrap();
    owner.finish(asked.id, "sent").unwrap();
    assert_eq!(owner.request(asked.id).unwrap().details, "{}");
    assert!(!place.holds(MARK), "nothing of it is left in the file");
}

#[test]
fn a_stop_reaches_what_is_approved_and_what_is_being_sent() {
    let place = Place::new();
    let mut owner = place.owner();
    // Read-only and the switch of the one tool end an approval and prevent a new one.
    for narrow in [0, 1] {
        let set = |owner: &mut Workspace, yes: bool| match narrow {
            0 => owner.set_read_only(ME.0, ME.1, yes),
            _ => owner.set_tool(ME.0, ME.1, "request.create", !yes),
        };
        let approved = place.approved();
        let waiting = place.ask();
        set(&mut owner, true).unwrap();
        assert_eq!(place.state(approved), "expired");
        let no = owner.approve(waiting.id, &waiting.digest).unwrap_err();
        assert!([Refusal::ReadOnly, Refusal::NotAllowed].contains(&no));
        assert!(place.session().request(1, 1, "practice", None).is_err());
        set(&mut owner, false).unwrap();
        owner.approve(waiting.id, &waiting.digest).unwrap();
        // Between the claim and the last step.
        owner.claim(waiting.id).unwrap();
        owner.still(waiting.id).unwrap();
        set(&mut owner, true).unwrap();
        assert_eq!(owner.still(waiting.id), Err(no));
        set(&mut owner, false).unwrap();
        owner.still(waiting.id).unwrap();
        owner.stop().unwrap();
        assert_eq!(owner.still(waiting.id), Err(Refusal::Off));
        owner.switch(None, false).unwrap();
        pass(300);
        assert_eq!(owner.still(waiting.id), Err(Refusal::Changed));
        assert_eq!(place.state(waiting.id), "unknown");
    }
}

#[test]
fn a_workspace_of_the_first_version_is_upgraded() {
    let place = Place::empty();
    let mut builder = std::fs::DirBuilder::new();
    builder.recursive(true);
    #[cfg(unix)]
    std::os::unix::fs::DirBuilderExt::mode(&mut builder, 0o700);
    builder.create(place.folder()).unwrap();
    let old = |extra: &str| {
        let _ = std::fs::remove_file(place.file());
        let db = raw(&place.file());
        db.execute_batch(include_str!("../src/sql/assistant_v1.sql"))
            .unwrap();
        db.execute_batch(
            "INSERT INTO client(name, profile, off, tasks, pages, max_calls)
                 VALUES ('claude-code', 'personal', 0, 0, 1, 7),
                        ('codex', 'company', 1, 1, 0, 1000);
             INSERT INTO usage(name, profile, day, calls, drafts)
                 VALUES ('claude-code', 'personal', 20810, 5, 2);
             INSERT INTO draft(name, profile, kind, title, text, updated)
                 VALUES ('claude-code', 'personal', 'post', 'T', 'kept', 1),
                        ('claude-code', 'personal', 'note', '', 'gone', 1);
             DELETE FROM draft WHERE id = 2;
             INSERT INTO task(name, profile, title, instruction, repeats, due)
                 VALUES ('codex', 'company', 'T', 'Do it', 'daily', '2027-01-01 09:00');
             INSERT INTO history(created, who, name, profile, action, outcome)
                 VALUES (1798000000, 'owner', 'codex', 'company', 'enroll', 'ok');
             PRAGMA application_id = 1380533313;
             PRAGMA user_version = 1;",
        )
        .unwrap();
        db.execute_batch(extra).unwrap();
    };
    old("");
    assert_eq!(Workspace::open(&place.folder()).err(), Some(Refusal::Older));
    Workspace::create(&place.folder()).unwrap();
    let space = place.owner();
    let all = space.clients().unwrap();
    assert_eq!(all[0].allowed, [Group::Drafts, Group::Pages]);
    assert_eq!(all[1].allowed, [Group::Drafts, Group::Tasks]);
    assert!(!all[0].off && all[1].off);
    assert_eq!(all[0].count("calls"), Ok((5, 7)));
    assert_eq!(space.drafts().unwrap()[0].text, "kept");
    assert_eq!(space.tasks().unwrap()[0].instruction, "Do it");
    assert_eq!(space.history(None, 10).unwrap().len(), 1);
    let next = place.session().create("note", "", "x").unwrap();
    assert_eq!(next.id, 3, "a deleted number is not used again");
    let mut space = space;
    space.limit(ME.0, ME.1, "calls", 100).unwrap();
    for (group, tool) in [
        (Group::Mail, "mail.read"),
        (Group::Research, "research.read"),
        (Group::Files, "files.read"),
    ] {
        assert_eq!(place.session().permit(tool), Err(Refusal::NotAllowed));
        space.allow(ME.0, ME.1, group, true).unwrap();
        place.session().permit(tool).unwrap();
    }
    drop(space);
    // One that is not quite the first version is left alone.
    old("CREATE TABLE extra(x);");
    let before = std::fs::read(place.file()).unwrap();
    assert!(Workspace::open(&place.folder()).is_err());
    assert!(Workspace::create(&place.folder()).is_err());
    assert!(before == std::fs::read(place.file()).unwrap());
}
