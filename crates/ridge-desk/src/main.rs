#![forbid(unsafe_code)]
use eframe::egui;
use ridge_desk::{review::ReviewApp, theme, viewer::ViewerApp};
use std::path::PathBuf;

const USAGE: &str = "usage: ridge-desk view DB | ridge-desk review DB JOB [--ttl 5..600]";

enum Command {
    View(PathBuf),
    Review(PathBuf, i64, u64),
}

fn parse(args: &[String]) -> Option<Command> {
    match args {
        [c, db] if c == "view" => Some(Command::View(db.into())),
        [c, db, job, rest @ ..] if c == "review" => {
            let job = job.parse().ok().filter(|j| *j > 0)?;
            let ttl = match rest {
                [] => 60,
                [flag, s] if flag == "--ttl" => s.parse().ok().filter(|s| (5..=600).contains(s))?,
                _ => return None,
            };
            Some(Command::Review(db.into(), job, ttl))
        }
        _ => None,
    }
}

fn options(title: &str, size: [f32; 2]) -> eframe::NativeOptions {
    eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_title(title)
            .with_app_id("ridge-desk")
            .with_inner_size(size)
            .with_min_inner_size([720.0, 480.0]),
        ..Default::default()
    }
}

fn run(command: Command) -> eframe::Result {
    match command {
        Command::View(db) => eframe::run_native(
            "ridge-desk",
            options("Ridge · Activity (read-only)", [1280.0, 720.0]),
            Box::new(move |cc| {
                theme::apply(&cc.egui_ctx);
                Ok(Box::new(ViewerApp::new(db, &cc.egui_ctx)))
            }),
        ),
        Command::Review(db, job, ttl) => eframe::run_native(
            "ridge-desk",
            options("Ridge · Review (deny only)", [960.0, 700.0]),
            Box::new(move |cc| {
                theme::apply(&cc.egui_ctx);
                Ok(Box::new(ReviewApp::start(db, job, ttl, &cc.egui_ctx)))
            }),
        ),
    }
}

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let Some(command) = parse(&args) else {
        eprintln!("{USAGE}");
        std::process::exit(2)
    };
    if let Err(e) = run(command) {
        // No window means no decision: nothing is approved and nothing falls back.
        eprintln!("The window could not be shown: {e}");
        std::process::exit(1)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn p(args: &[&str]) -> Option<Command> {
        parse(&args.iter().map(|s| s.to_string()).collect::<Vec<_>>())
    }

    #[test]
    fn only_view_and_review_exist_and_nothing_approves() {
        assert!(matches!(p(&["view", "a.db"]), Some(Command::View(_))));
        assert!(matches!(
            p(&["review", "a.db", "1"]),
            Some(Command::Review(_, 1, 60))
        ));
        for bad in [
            &["approve", "a.db", "1"][..],
            &["review", "a.db", "0"],
            &["review", "a.db", "1", "--approve"],
            &["review", "a.db", "1", "--yes", "1"],
            &["review", "a.db", "1", "--ttl", "4"],
            &["worker-session"],
            &[],
        ] {
            assert!(p(bad).is_none(), "{bad:?}");
        }
    }
}
