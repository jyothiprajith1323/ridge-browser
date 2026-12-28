//! `ridge assistant`: what the owner types. Assistants have no tool for any of it.
use ridge_policy::assistant::{
    check_client, for_review, one_call, printable, Group, Outcome, Picture, Refusal, Workspace,
};
use sha2::{Digest, Sha256};
use std::io::{self, IsTerminal, Read, Write};
use std::path::{Path, PathBuf};

const USAGE: &str = "usage: ridge assistant [--workspace /absolute/folder] COMMAND
  status                                     switch, permissions, use today, tasks due
  drafts | show ID | delete ID | delete all
  history [NAME]
  off [NAME] | on [NAME]
  stop                                       everything off, and every session ended
  disconnect ID | disconnect NAME PROFILE    end running sessions; drafts stay
  read-only NAME PROFILE on|off
  tool NAME PROFILE TOOL on|off              one tool, such as draft.create
  page | page history [NAME]                 the same facts for a program, as JSON
  requests | review ID | refuse ID | send ID
  settle ID sent|failed                      after you have looked at the destination
  allow | deny NAME PROFILE drafts|tasks|pages|requests|research|mail|calendar|files
  limit NAME PROFILE calls|drafts|pages|requests|research|mail|calendar|files NUMBER
  site add | remove PROFILE HOST             websites that may be read
  site list PROFILE
  folder add | remove PROFILE ID             Drive folders whose files may be read
  tree add | remove PROFILE ID               the same, with every folder below
  folder list | tree list PROFILE
  task add NAME PROFILE once|daily|weekdays|weekly TIME TITLE INSTRUCTION
  task list | task remove ID
  enroll NAME PROFILE                        used by setup
  step-back 1|2                              used by a rollback to an earlier Ridge
PROFILE is personal, development, research or company. TIME is 09:00 or \"2027-01-31 09:00\".";

/// Where setup keeps Ridge's data for this user.
fn folder() -> Option<PathBuf> {
    let var = |name| {
        std::env::var_os(name)
            .filter(|v| !v.is_empty())
            .map(PathBuf::from)
    };
    let home = var("RIDGE_HOME").or_else(|| {
        if cfg!(windows) {
            var("LOCALAPPDATA").map(|d| d.join("Ridge"))
        } else {
            var("HOME").map(|d| d.join(".local/share/ridge"))
        }
    })?;
    Some(home.join("assistant"))
}

/// Stops a mistake, and a program that has no terminal. It does not stop a determined one.
fn confirm(what: &str) -> Result<(), String> {
    terminal()?;
    typed(&format!("{what}\nType yes to go on: "), "yes")
}
fn terminal() -> Result<(), String> {
    if io::stdin().is_terminal() && io::stderr().is_terminal() {
        return Ok(());
    }
    Err("This needs your confirmation in a terminal. Nothing was changed.".into())
}
fn asked(question: &str) -> Result<String, String> {
    eprint!("{question}");
    let _ = io::stderr().flush();
    let mut answer = String::new();
    io::stdin()
        .read_line(&mut answer)
        .map_err(|e| e.to_string())?;
    Ok(answer.trim().to_owned())
}
fn typed(question: &str, expected: &str) -> Result<(), String> {
    if asked(question)? == expected {
        Ok(())
    } else {
        Err("Nothing was changed.".into())
    }
}
/// Six characters without look-alikes, new for each question.
fn code() -> Result<String, String> {
    const SIGNS: &[u8; 32] = b"abcdefghijkmnpqrstuvwxyz23456789";
    let mut bytes = [0; 6];
    getrandom::fill(&mut bytes).map_err(|_| "No random numbers.".to_owned())?;
    Ok(bytes
        .iter()
        .map(|b| char::from(SIGNS[usize::from(b % 32)]))
        .collect())
}

/// The file that the owner chose, by its SHA-256. The service must later find the same bytes.
fn picture_sum(path: &str) -> Result<[u8; 32], Box<dyn std::error::Error>> {
    const MOST: u64 = 8 * 1024 * 1024;
    let file = std::fs::File::open(path).map_err(|_| "The file cannot be opened.")?;
    let mut bytes = Vec::new();
    file.take(MOST + 1).read_to_end(&mut bytes)?;
    if bytes.len() as u64 > MOST || !bytes.starts_with(&[0xff, 0xd8, 0xff]) {
        return Err("It must be a JPEG picture of at most 8 MB.".into());
    }
    Ok(Sha256::digest(&bytes).into())
}

/// Shows the whole request and approves it if the owner types the code.
fn review(space: &mut Workspace, id: i64) -> Result<(), Box<dyn std::error::Error>> {
    let mut r = space.request(id)?;
    if r.state != "waiting" {
        return Err(Refusal::Changed.into());
    }
    if !space.destinations().contains(&r.destination.as_str()) {
        return Err(Refusal::RealOff.into());
    }
    terminal()?;
    if ["linkedin", "instagram"].contains(&r.destination.as_str()) {
        let account = asked(&format!("Number of the {} account: ", r.destination))?;
        let image = match r.destination.as_str() {
            "instagram" => Some((
                asked("Web address of the picture (https, JPEG): ")?,
                picture_sum(&asked("The same picture on this computer (full path): ")?)?,
            )),
            _ => None,
        };
        let image = image.as_ref().map(|(address, sha256)| Picture {
            address,
            sha256: *sha256,
        });
        space.aim(id, &account, image)?;
        r = space.request(id)?;
    }
    eprintln!(
        "Request {} by {} / {}: draft {}, revision {}\nTo:    {}\nKind:  {}\nTitle:",
        r.id, r.name, r.profile, r.draft, r.revision, r.destination, r.kind
    );
    eprint!("{}Text:\n{}", for_review(&r.title), for_review(&r.text));
    let other = r.text.chars().filter(|c| !c.is_ascii()).count();
    eprintln!(
        "\n{} lines, {} characters, {other} outside plain English letters and signs.",
        r.text.split('\n').count(),
        r.text.chars().count()
    );
    if r.destination == "practice" {
        eprintln!("This is practice: nothing leaves this computer.");
    } else {
        eprint!("Details:\n{}", for_review(&r.details));
        if r.destination == "calendar" && r.details.contains("\"change\"") {
            eprintln!("This replaces the title and the notes that the event has now.");
        }
    }
    let code = code()?;
    typed(
        &format!("Read all of it. To approve exactly this, type {code}: "),
        &code,
    )?;
    space.approve(id, &r.digest)?;
    println!("Approved for ten minutes. To let it go: ridge assistant send {id}");
    Ok(())
}

fn number(word: &str) -> Outcome<i64> {
    word.parse().map_err(|_| Refusal::Invalid)
}
fn yes_no(yes: bool) -> &'static str {
    if yes {
        "yes"
    } else {
        "no"
    }
}

fn status(space: &mut Workspace) -> Outcome<()> {
    println!("Assistants: {}", if space.is_off()? { "OFF" } else { "on" });
    let all = space.clients()?;
    if all.is_empty() {
        println!("None is set up.");
    }
    for c in all {
        println!(
            "\n{} / {}{}",
            c.name,
            c.profile,
            if c.off { "  OFF" } else { "" }
        );
        println!(
            "  allowed   {}",
            Group::ALL
                .map(|g| format!("{} {}", g.word(), yes_no(c.allowed.contains(&g))))
                .join(", ")
        );
        let today = c
            .today
            .iter()
            .map(|(w, used, most)| format!("{w} {used}/{most}"));
        println!("  today     {}", today.collect::<Vec<_>>().join(", "));
    }
    let waiting = space.requests()?;
    let waiting = waiting.iter().filter(|r| r.state == "waiting").count();
    println!(
        "\nTasks due: {}. Requests waiting: {waiting}.",
        space.tasks_due()?
    );
    Ok(())
}

fn command(space: &mut Workspace, args: &[&str]) -> Result<(), Box<dyn std::error::Error>> {
    match args {
        ["status"] => status(space)?,
        ["drafts"] => {
            for d in space.drafts()? {
                let first = d.text.lines().next().unwrap_or("");
                let label = if d.title.is_empty() { first } else { &d.title };
                let label: String = printable(label, false).chars().take(60).collect();
                println!(
                    "{:>5}  {:<8}  {} / {}  {label}",
                    d.id, d.kind, d.name, d.profile
                );
            }
        }
        ["show", id] => {
            let d = space.draft(number(id)?)?;
            println!(
                "{} by {} / {}, revision {}",
                d.kind, d.name, d.profile, d.revision
            );
            if !d.title.is_empty() {
                println!("{}", printable(&d.title, false));
            }
            println!("\n{}", printable(&d.text, true));
        }
        ["delete", "all"] => {
            confirm("This deletes every draft of every assistant, and ends every open request.")?;
            println!("Deleted {}.", space.delete(None)?);
        }
        ["delete", id] => println!("Deleted {}.", space.delete(Some(number(id)?))?),
        ["history"] | ["history", _] => {
            for r in space.history(args.get(1).copied(), 200)? {
                let item = r.item.map_or(String::new(), |i| format!(" {i}"));
                println!(
                    "{}  {:<9}  {} {}  {}{item}  {}",
                    r.time, r.who, r.name, r.profile, r.action, r.outcome
                );
            }
        }
        ["off"] | ["off", _] => {
            space.switch(args.get(1).copied(), true)?;
            println!("Off. Open sessions are refused from their next call.");
        }
        ["on"] | ["on", _] => {
            confirm("This lets assistants use Ridge again.")?;
            space.switch(args.get(1).copied(), false)?;
            println!("On.");
        }
        ["stop"] => {
            let told = space.stop()?;
            println!("Everything is off. {told} running sessions end within about two seconds.");
        }
        ["disconnect", id] => {
            space.disconnect(number(id)?)?;
            println!("It ends within about two seconds. Its drafts stay.");
        }
        ["disconnect", name, profile] => {
            let told = space.disconnect_all(name, profile)?;
            println!("{told} sessions end within about two seconds. The drafts stay.");
        }
        ["read-only", name, profile, "on"] => {
            space.set_read_only(name, profile, true)?;
            println!("Read-only from the next call.");
        }
        ["read-only", name, profile, "off"] => {
            confirm(&format!(
                "This lets {name} / {profile} change things again."
            ))?;
            space.set_read_only(name, profile, false)?;
            println!("No longer read-only.");
        }
        ["tool", name, profile, tool, "off"] => {
            space.set_tool(name, profile, tool, false)?;
            println!("Off from the next call.");
        }
        ["tool", name, profile, tool, "on"] => {
            confirm(&format!("This lets {name} / {profile} use {tool} again."))?;
            space.set_tool(name, profile, tool, true)?;
            println!("On, as far as the permission and read-only allow it.");
        }
        ["page"] => println!("{}", space.page()?),
        ["page", "history"] | ["page", "history", _] => {
            println!("{}", space.page_history(args.get(2).copied())?);
        }
        ["requests"] => {
            for r in space.requests()? {
                let label: String = for_review(&r.title).chars().skip(2).take(60).collect();
                println!(
                    "{:>5}  {:<9}  {:<9}  {} / {}  {}",
                    r.id,
                    r.state,
                    r.destination,
                    r.name,
                    r.profile,
                    label.trim_end()
                );
            }
        }
        ["review", id] => review(space, number(id)?)?,
        ["refuse", id] => {
            space.refuse(number(id)?)?;
            println!("Refused.");
        }
        ["send", id] => {
            let id = number(id)?;
            // No sending program is connected yet, so nothing else may be reported as sent.
            if space.request(id)?.destination != "practice" {
                return Err(Refusal::RealOff.into());
            }
            // Only an approved request can be claimed, and only once.
            space.claim(id)?;
            space.finish(id, "sent")?;
            println!("Practice: request {id} went nowhere, as intended.");
        }
        ["settle", id, outcome] => {
            space.settle(number(id)?, outcome)?;
            println!("Recorded.");
        }
        ["allow", name, profile, group] => {
            let group = Group::parse(group)?;
            confirm(&format!(
                "This allows {name} / {profile} to use {}.",
                group.word()
            ))?;
            space.allow(name, profile, group, true)?;
            println!("Allowed. Start a new session to see the tools.");
        }
        ["deny", name, profile, group] => {
            space.allow(name, profile, Group::parse(group)?, false)?;
            println!("Denied from the next call.");
        }
        ["limit", name, profile, what, most] => {
            let most = number(most)?;
            let now = space
                .clients()?
                .into_iter()
                .find(|c| c.name == *name && c.profile == *profile)
                .ok_or(Refusal::NotFound)?;
            let now = now.count(what)?.1;
            if most > now {
                confirm(&format!(
                    "This raises the daily limit from {now} to {most}."
                ))?;
            }
            space.limit(name, profile, what, most)?;
            println!("The daily limit is {most}.");
        }
        ["task", "add", name, profile, repeats, at, title, instruction] => {
            confirm(&format!(
                "{name} / {profile} will be told, {repeats} at {at}:\n  {}\n  {}",
                printable(title, false),
                printable(instruction, true)
            ))?;
            let task = space.add_task((name, profile), repeats, at, title, instruction)?;
            println!(
                "Task {}. First due {}.",
                task.id,
                task.due.unwrap_or_default()
            );
        }
        ["site", "add", profile, host] => {
            confirm(&format!(
                "Assistants of {profile} that may use research can then read {}.",
                printable(host, false)
            ))?;
            space.choose(profile, "site", host, true)?;
            println!("Added.");
        }
        ["site", "remove", profile, host] => {
            space.choose(profile, "site", host, false)?;
            println!("Removed.");
        }
        [what @ ("folder" | "tree"), "add", profile, id] => {
            let depth = match *what {
                "tree" => "what lies in it and in every folder below",
                _ => "what lies directly in it",
            };
            confirm(&format!(
                "Folder {}: assistants of {profile} that may use files can then read {depth}.",
                printable(id, false)
            ))?;
            space.choose(profile, what, id, true)?;
            println!("Added.");
        }
        [what @ ("folder" | "tree"), "remove", profile, id] => {
            space.choose(profile, what, id, false)?;
            println!("Removed.");
        }
        [what @ ("folder" | "tree"), "list", profile] => {
            for id in space.choices(profile, what)? {
                println!("{id}");
            }
        }
        ["site", "list", profile] => {
            for host in space.choices(profile, "site")? {
                println!("{host}");
            }
        }
        ["task", "list"] => {
            for t in space.tasks()? {
                println!(
                    "{:>5}  {:<8}  {}  {} / {}  {}",
                    t.id,
                    t.repeats,
                    t.due.as_deref().unwrap_or("finished        "),
                    t.name,
                    t.profile,
                    printable(&t.title, false)
                );
            }
        }
        ["task", "remove", id] => {
            space.remove_task(number(id)?)?;
            println!("Removed.");
        }
        // The next eight are for the tools that run as separate programs, and for the sender.
        ["claim", id] => {
            println!("{}", space.claim(number(id)?)?.for_sender()?);
        }
        ["still", id] => {
            space.still(number(id)?)?;
            println!("ok");
        }
        ["finish", id, outcome] => {
            space.finish(number(id)?, outcome)?;
            println!("ok");
        }
        ["offered", name, profile] => {
            for tool in reopen(space)?.session(name, profile)?.offered()? {
                println!("{tool}");
            }
        }
        ["attend", name, profile, kind] => attend(space, name, profile, kind)?,
        ["allowed", name, profile, group] => {
            let session = reopen(space)?.session(name, profile)?;
            println!(
                "{}",
                yes_no(session.allowed()?.contains(&Group::parse(group)?))
            );
        }
        ["choices", name, profile, what] => {
            for value in reopen(space)?.session(name, profile)?.choices(what)? {
                println!("{value}");
            }
        }
        ["permit", name, profile, tool] => {
            let mut session = reopen(space)?.session(name, profile)?;
            session.permit(tool)?;
            println!("ok");
        }
        ["result", name, profile, outcome] => {
            reopen(space)?.session(name, profile)?.result(outcome)?;
            println!("ok");
        }
        ["pages", name, profile] => {
            let session = reopen(space)?.session(name, profile)?;
            println!("{}", yes_no(session.allowed()?.contains(&Group::Pages)));
        }
        _ => {
            eprintln!("{USAGE}");
            std::process::exit(2)
        }
    }
    Ok(())
}
/// Shows as connected for as long as standard input stays open. Ends with 3 when the owner ends it.
fn attend(space: &Workspace, name: &str, profile: &str, kind: &str) -> Outcome<()> {
    let mut session = reopen(space)?.session(name, profile)?;
    println!("{}", session.join(kind)?);
    let _ = io::stdout().flush();
    let (sender, closed) = std::sync::mpsc::channel::<()>();
    std::thread::spawn(move || {
        let _ = io::copy(&mut io::stdin().lock(), &mut io::sink());
        drop(sender);
    });
    let second = std::time::Duration::from_secs(1);
    while closed.recv_timeout(second) == Err(std::sync::mpsc::RecvTimeoutError::Timeout) {
        if session.ended() {
            return Err(Refusal::Ended);
        }
    }
    Ok(())
}
fn reopen(space: &Workspace) -> Outcome<Workspace> {
    Workspace::open(space.folder())
}

/// The exit code. 3 is a refusal, with its fixed word alone on standard output.
pub fn main(args: &[String]) -> i32 {
    let args: Vec<&str> = args.iter().map(String::as_str).collect();
    let (place, args) = match args.as_slice() {
        ["--workspace", place, rest @ ..] => (Some(PathBuf::from(place)), rest),
        rest => (folder(), rest),
    };
    let Some(place) = place else {
        eprintln!("Ridge's data folder is not known.");
        return 1;
    };
    let work = || run(&place, args);
    let result = if one_answer(args) {
        one_call(work)
    } else {
        work()
    };
    let Err(error) = result else { return 0 };
    if let Some(refusal) = error.downcast_ref::<Refusal>() {
        println!("{}", refusal.code());
        eprintln!("{refusal}");
        return 3;
    }
    eprintln!("{error}");
    1
}
/// What other programs start and wait for. None of these asks a person.
const ONE_ANSWER: [&str; 13] = [
    "page",
    "stop",
    "enroll",
    "step-back",
    "offered",
    "allowed",
    "choices",
    "permit",
    "result",
    "pages",
    "claim",
    "still",
    "finish",
];
/// Taking something away asks nobody, so the window can wait for it like a program. Giving it back asks
/// a person, who may take longer than the limit.
fn one_answer(args: &[&str]) -> bool {
    match args {
        ["off" | "disconnect" | "deny", ..]
        | ["read-only", _, _, "on"]
        | ["tool", _, _, _, "off"] => true,
        [first, ..] => ONE_ANSWER.contains(first),
        [] => false,
    }
}
fn run(place: &Path, args: &[&str]) -> Result<(), Box<dyn std::error::Error>> {
    match args {
        ["enroll", name, profile] => check_client(name, profile)
            .and_then(|()| Workspace::create(place))
            .and_then(|()| Workspace::open(place))
            .and_then(|mut space| space.enroll(name, profile))
            .map(|()| println!("Ready."))
            .map_err(Into::into),
        ["step-back", version] => number(version)
            .and_then(|n| Workspace::step_back(place, n))
            .map(|narrow| {
                println!("ok");
                if narrow {
                    eprintln!(
                        "Everything is switched off now: the earlier Ridge does not know read-only \
                         or single tools. Look at the permissions, then: ridge assistant on"
                    );
                }
            })
            .map_err(Into::into),
        // It has to work whatever Ridge set this up.
        ["stop"] if Workspace::open(place).err() == Some(Refusal::Older) => {
            Workspace::stop_older(place)
                .map(|()| println!("Everything is off."))
                .map_err(Into::into)
        }
        _ => Workspace::open(place)
            .map_err(Into::into)
            .and_then(|mut space| command(&mut space, args)),
    }
}
