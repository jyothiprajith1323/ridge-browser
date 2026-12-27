//! `ridge assistant`: what the owner types. Assistants have no tool for any of it.
use ridge_policy::assistant::{for_review, printable, Group, Outcome, Refusal, Workspace};
use std::io::{self, IsTerminal, Write};
use std::path::PathBuf;

const USAGE: &str = "usage: ridge assistant [--workspace /absolute/folder] COMMAND
  status                                     switch, permissions, use today, tasks due
  drafts | show ID | delete ID | delete all
  history [NAME]
  off [NAME] | on [NAME]
  requests | review ID | refuse ID | send ID
  settle ID sent|failed                      after you have looked at the destination
  allow | deny NAME PROFILE drafts|tasks|pages|requests|research|mail|calendar|files
  limit NAME PROFILE calls|drafts|pages|requests|research|mail|calendar|files NUMBER
  site add | remove PROFILE HOST             websites that may be read
  site list PROFILE
  folder add | remove PROFILE ID             Drive folders whose files may be read
  folder list PROFILE
  task add NAME PROFILE once|daily|weekdays|weekly TIME TITLE INSTRUCTION
  task list | task remove ID
  enroll NAME PROFILE                        used by setup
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
    if r.destination != "practice" {
        let account = asked(&format!("Number of the {} account: ", r.destination))?;
        let image = match r.destination.as_str() {
            "instagram" => Some(asked("Web address of the picture (https, JPEG): ")?),
            _ => None,
        };
        space.aim(id, &account, image.as_deref())?;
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
        eprint!("Account and picture:\n{}", for_review(&r.details));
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
        ["folder", "add", profile, id] => {
            confirm(&format!(
                "Assistants of {profile} that may use files can then read what lies in folder {}.",
                printable(id, false)
            ))?;
            space.choose(profile, "folder", id, true)?;
            println!("Added.");
        }
        ["folder", "remove", profile, id] => {
            space.choose(profile, "folder", id, false)?;
            println!("Removed.");
        }
        ["folder", "list", profile] => {
            for id in space.choices(profile, "folder")? {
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
        // The next five are for the tools that run as separate programs.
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
    let result = match args {
        ["enroll", name, profile] => Workspace::create(&place)
            .and_then(|()| Workspace::open(&place))
            .and_then(|mut space| space.enroll(name, profile))
            .map(|()| println!("Ready."))
            .map_err(Into::into),
        _ => Workspace::open(&place)
            .map_err(Into::into)
            .and_then(|mut space| command(&mut space, args)),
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
