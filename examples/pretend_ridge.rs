//! For tests of the sending program only, never shipped: the owner's side with pretend services.
//! `prepare DESTINATION` makes and approves a request and prints its number. The other commands are
//! those of `ridge assistant`.
use ridge_policy::assistant::*;

const ME: (&str, &str) = ("claude-code", "personal");
/// Of the picture in integrations/connect/pretend.ts.
const PICTURE: [u8; 32] = [
    0xd2, 0x0f, 0x6f, 0xfd, 0x52, 0x3b, 0x78, 0xa8, 0x6c, 0xd2, 0xf9, 0x16, 0xfa, 0x34, 0xaf, 0x5d,
    0x19, 0x18, 0xd7, 0x5f, 0x7b, 0x14, 0x22, 0x37, 0xc7, 0x52, 0xad, 0x6b, 0x25, 0x42, 0x13, 0xab,
];

fn run(args: &[&str]) -> Outcome<String> {
    let ["assistant", "--workspace", folder, command, rest @ ..] = args else {
        return Err(Refusal::Invalid);
    };
    Workspace::create(folder.as_ref())?;
    let open = || Workspace::open(folder.as_ref()).map(Workspace::with_pretend_services);
    let mut owner = open()?;
    let id = || rest[0].parse::<i64>().map_err(|_| Refusal::Invalid);
    match (*command, rest) {
        ("prepare", [destination]) => {
            owner.enroll(ME.0, ME.1)?;
            owner.allow(ME.0, ME.1, Group::Requests, true)?;
            let mut s = open()?.session(ME.0, ME.1)?;
            let draft = s.create("post", "News", "Synthetic text")?.id;
            let event = Event {
                start: "2027-01-31T09:00:00+05:30",
                end: "2027-01-31T10:00:00+05:30",
                place: Some("Room 1"),
                change: None,
            };
            let event = (*destination == "calendar").then_some(event);
            let id = s.request(draft, 1, destination, event)?.id;
            let address = "https://pictures.example/a.jpg";
            let sha256 = PICTURE;
            match *destination {
                "linkedin" => owner.aim(id, "42", None)?,
                "instagram" => owner.aim(id, "43", Some(Picture { address, sha256 }))?,
                _ => {}
            }
            let digest = owner.request(id)?.digest;
            owner.approve(id, &digest)?;
            Ok(id.to_string())
        }
        ("claim", [_]) => Ok(owner.claim(id()?)?.for_sender()?.to_string()),
        ("still", [_]) => owner.still(id()?).map(|()| "ok".into()),
        ("finish", [_, outcome]) => owner.finish(id()?, outcome).map(|()| "ok".into()),
        ("stop", []) => owner.stop().map(|_| "ok".into()),
        ("state", [_]) => Ok(owner.request(id()?)?.state),
        _ => Err(Refusal::Invalid),
    }
}
fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    match run(&args.iter().map(String::as_str).collect::<Vec<_>>()) {
        Ok(text) => println!("{text}"),
        Err(refusal) => {
            println!("{}", refusal.code());
            std::process::exit(3)
        }
    }
}
