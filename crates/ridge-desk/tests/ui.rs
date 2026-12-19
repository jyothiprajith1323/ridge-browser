//! Headless egui frames with simulated events. These check state and layout logic. They are not
//! evidence about real human input, and no window or display is involved.
mod common;

use common::{Temp, SESSION};
use eframe::egui::{self, Event, Key, Modifiers, Pos2, Rect};
use ridge_desk::{
    review::{draw, Request, Screen},
    theme, trust,
    viewer::ViewerApp,
};
use ridge_policy::store::viewer::{Tab, ViewError, PAGE_SIZE};

struct Ui {
    ctx: egui::Context,
    size: egui::Vec2,
}
struct Frame {
    /// Visible text with where it was drawn.
    text: Vec<(String, Rect)>,
}
impl Frame {
    fn has(&self, part: &str) -> bool {
        self.text.iter().any(|(t, _)| t.contains(part))
    }
    fn all(&self) -> String {
        self.text
            .iter()
            .map(|(t, _)| t.as_str())
            .collect::<Vec<_>>()
            .join("\n")
    }
}
fn collect(shape: &egui::Shape, clip: Rect, out: &mut Vec<(String, Rect)>) {
    match shape {
        egui::Shape::Vec(v) => v.iter().for_each(|s| collect(s, clip, out)),
        egui::Shape::Text(t) => {
            let rect = t.visual_bounding_rect();
            if clip.intersects(rect) {
                out.push((t.galley.text().to_owned(), rect));
            }
        }
        _ => {}
    }
}
impl Ui {
    fn new(width: f32, height: f32) -> Self {
        let ctx = egui::Context::default();
        theme::apply(&ctx);
        Self {
            ctx,
            size: egui::vec2(width, height),
        }
    }
    fn frame(&self, keys: &[Key], add: impl FnMut(&mut egui::Ui)) -> Frame {
        let events = keys
            .iter()
            .flat_map(|&key| {
                [true, false].map(|pressed| Event::Key {
                    key,
                    physical_key: None,
                    pressed,
                    repeat: false,
                    modifiers: Modifiers::NONE,
                })
            })
            .collect();
        let input = egui::RawInput {
            screen_rect: Some(Rect::from_min_size(Pos2::ZERO, self.size)),
            events,
            focused: true,
            ..Default::default()
        };
        let mut output = self.ctx.run_ui(input, add);
        // There is no renderer here to apply texture uploads.
        output.textures_delta.clear();
        let mut text = Vec::new();
        for s in &output.shapes {
            collect(&s.shape, s.clip_rect, &mut text);
        }
        Frame { text }
    }
    /// Draw until the background load has arrived and been shown.
    fn settle(&self, app: &mut ViewerApp) -> Frame {
        for _ in 0..500 {
            self.frame(&[], |ui| app.draw(ui));
            if !app.is_loading() {
                self.frame(&[], |ui| app.draw(ui));
                return self.frame(&[], |ui| app.draw(ui));
            }
            std::thread::sleep(std::time::Duration::from_millis(10));
        }
        panic!("the viewer never finished loading");
    }
    fn press(&self, app: &mut ViewerApp, key: Key) -> Frame {
        self.frame(&[key], |ui| app.draw(ui));
        self.settle(app)
    }
}

fn populated() -> Temp {
    let t = Temp::new();
    let mut s = t.store();
    let cancelled = s.create_job(SESSION).unwrap();
    s.cancel(SESSION, cancelled).unwrap();
    for _ in 0..PAGE_SIZE + 2 {
        s.create_job(SESSION).unwrap();
    }
    t
}

#[test]
fn the_keyboard_reaches_tabs_rows_details_and_pages() {
    let t = populated();
    let ui = Ui::new(1366.0, 768.0);
    let mut app = ViewerApp::new(t.db(), &ui.ctx);
    let first = ui.settle(&mut app);
    assert!(first.has("Pending  52") && first.has("History  1"));
    assert!(first.has("Page 1 of 2") && first.has("QUEUED"));
    assert!(first.has("Local, unauthenticated history"));

    let selected = ui.press(&mut app, Key::ArrowDown);
    assert_eq!(app.query.selected, Some(53));
    assert!(selected.has("Job 53") && selected.has("job.created"));
    ui.press(&mut app, Key::ArrowDown);
    assert_eq!(app.query.selected, Some(52));
    ui.press(&mut app, Key::ArrowUp);
    assert_eq!(app.query.selected, Some(53));

    assert!(ui.press(&mut app, Key::PageDown).has("Page 2 of 2"));
    assert!(ui.press(&mut app, Key::PageDown).has("Page 2 of 2"));
    assert!(ui.press(&mut app, Key::PageUp).has("Page 1 of 2"));

    let history = ui.press(&mut app, Key::Num2);
    assert_eq!(app.query.tab, Tab::History);
    assert!(history.has("CANCELLED"));
    let activity = ui.press(&mut app, Key::Num3);
    assert!(activity.has("job.created") && activity.has("Page 1 of 2"));
    // The cancellation is among the oldest events, so it is on the second page.
    assert!(ui.press(&mut app, Key::PageDown).has("job.cancelled"));
    ui.press(&mut app, Key::ArrowDown);
    assert!(app.query.selected.is_some());
}

#[test]
fn empty_missing_and_stale_states_are_shown_without_paths() {
    let empty = Temp::new();
    let ui = Ui::new(1366.0, 768.0);
    let mut app = ViewerApp::new(empty.db(), &ui.ctx);
    assert!(ui.settle(&mut app).has("Nothing pending"));
    assert!(ui.press(&mut app, Key::Num3).has("No activity yet"));

    let missing = empty.0.join("absent.db");
    let mut app = ViewerApp::new(missing.clone(), &ui.ctx);
    let frame = ui.settle(&mut app);
    assert_eq!(app.error(), Some(ViewError::Missing));
    assert!(frame.has("never creates one") && !missing.exists());
    assert!(!frame.all().contains(empty.0.to_str().unwrap()));

    let t = populated();
    let mut app = ViewerApp::new(t.db(), &ui.ctx);
    ui.settle(&mut app);
    let writer = rusqlite::Connection::open(t.db()).unwrap();
    writer.execute_batch("BEGIN EXCLUSIVE").unwrap();
    let busy = ui.press(&mut app, Key::F5);
    assert_eq!(app.error(), Some(ViewError::Busy));
    assert!(busy.has("STALE") && busy.has("busy") && busy.has("QUEUED"));
    writer.execute_batch("ROLLBACK").unwrap();
    assert!(!ui.press(&mut app, Key::F5).has("STALE"));
}

fn request() -> Screen {
    Screen::Request {
        request: Request {
            job: 7,
            state: "awaiting approval".into(),
            fence: 1,
            revision: 2,
            operation: "synthetic.step".into(),
            payload: "long ".repeat(200),
            payload_digest: "ab".repeat(32),
            policy: 1,
        },
        seconds_left: 42,
    }
}

/// Draw the review screen with `keys` on the third frame. Returns whether Deny was chosen.
fn review(screen: &Screen, keys: &[Key], width: f32, height: f32) -> (bool, Frame) {
    let ui = Ui::new(width, height);
    let blocked = trust::classify(false, true, false, false, true);
    for _ in 0..2 {
        ui.frame(&[], |u| {
            assert!(!draw(u, screen, blocked), "denied without any input");
        });
    }
    let mut denied = false;
    let frame = ui.frame(keys, |u| denied |= draw(u, screen, blocked));
    (denied, frame)
}

#[test]
fn enter_space_and_escape_can_only_deny() {
    for keys in [
        &[Key::Enter][..],
        &[Key::Space],
        &[Key::Escape],
        &[Key::Tab, Key::Enter],
    ] {
        let (denied, frame) = review(&request(), keys, 1366.0, 768.0);
        if keys.len() == 1 {
            assert!(denied, "{keys:?}");
        }
        assert!(frame.has("Approval is not available"));
        assert!(!frame.text.iter().any(|(t, _)| t.trim() == "Approve"));
    }
    assert!(!review(&request(), &[Key::Y, Key::A], 1366.0, 768.0).0);
    let ended = Screen::Ended {
        title: "Denied",
        detail: "Nothing ran.",
    };
    let (denied, frame) = review(&ended, &[Key::Enter, Key::Escape], 1366.0, 768.0);
    assert!(!denied && !frame.has("Expires in"));
}

#[test]
fn the_request_and_deny_stay_on_screen_at_both_sizes_and_scaling() {
    // Logical sizes: 1366x768 and 1920x1080 at 100%, and 1366x768 at 125% and 150%.
    for (w, h) in [
        (1366.0, 768.0),
        (1920.0, 1080.0),
        (1093.0, 614.0),
        (911.0, 512.0),
    ] {
        let (_, frame) = review(&request(), &[], w, h);
        let screen = Rect::from_min_size(Pos2::ZERO, egui::vec2(w, h));
        for part in [
            "Deny",
            "Expires in 42 s",
            "payload, inert text",
            "long long",
        ] {
            let found = frame
                .text
                .iter()
                .find(|(t, _)| t.contains(part))
                .unwrap_or_else(|| panic!("{part} missing at {w}x{h}"));
            assert!(screen.contains(found.1.min), "{part} off screen at {w}x{h}");
        }
    }
}

#[test]
fn tab_focus_runs_refresh_tabs_paging_then_rows() {
    let t = populated();
    let ui = Ui::new(1366.0, 768.0);
    // Tab `n` times from a fresh window, then press Enter.
    let activate = |n: usize| {
        let ui = Ui::new(ui.size.x, ui.size.y);
        let mut app = ViewerApp::new(t.db(), &ui.ctx);
        ui.settle(&mut app);
        for _ in 0..n {
            ui.frame(&[Key::Tab], |u| app.draw(u));
        }
        ui.frame(&[Key::Enter], |u| app.draw(u));
        let loading = app.is_loading();
        ui.settle(&mut app);
        (app.query.tab, app.query.selected, loading)
    };
    assert_eq!(activate(1), (Tab::Pending, None, true), "Refresh is first");
    assert_eq!(activate(3).0, Tab::History);
    assert_eq!(activate(4).0, Tab::Activity);
    assert_eq!(activate(5), (Tab::Pending, None, true), "then Next page");
    assert_eq!(
        activate(6),
        (Tab::Pending, Some(53), true),
        "then the first row"
    );
}
