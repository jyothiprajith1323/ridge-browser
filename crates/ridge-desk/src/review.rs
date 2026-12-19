//! The review window: the exact bound request, a countdown and one decision, Deny.
use crate::{
    theme::{self, muted},
    trust,
};
use eframe::egui::{self, Key, Modifiers, RichText, Ui};
use std::path::PathBuf;

/// What the window shows. Built from the reviewer's own view of the request.
#[derive(Debug, Clone, Default)]
pub struct Request {
    pub job: u64,
    pub state: String,
    pub fence: u64,
    pub revision: u64,
    pub operation: String,
    pub payload: String,
    pub payload_digest: String,
    pub policy: u32,
}

#[derive(Debug, Clone)]
pub enum Screen {
    Starting,
    Request {
        request: Request,
        seconds_left: u64,
    },
    Ended {
        title: &'static str,
        detail: &'static str,
    },
    Unavailable {
        detail: &'static str,
    },
}

fn field(ui: &mut Ui, name: &str, value: &str) {
    ui.label(muted(name));
    ui.add(egui::Label::new(RichText::new(value).monospace()).wrap());
    ui.end_row();
}

/// Draw the window body. Returns true when the human asked to deny.
pub fn draw(ui: &mut Ui, screen: &Screen, blocked: trust::Blocked) -> bool {
    let mut deny = false;
    let escape = ui.input_mut(|i| i.consume_key(Modifiers::NONE, Key::Escape));
    egui::Panel::top("head")
        .frame(egui::Frame::new().fill(theme::BG).inner_margin(16))
        .show(ui, |ui| {
            ui.horizontal(|ui| {
                theme::wordmark(ui);
                ui.label(muted("review"));
                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    ui.label(
                        RichText::new("SYNTHETIC PREVIEW")
                            .monospace()
                            .color(theme::RED),
                    );
                });
            });
        });
    if let Screen::Request { seconds_left, .. } = screen {
        egui::Panel::bottom("actions")
            .frame(egui::Frame::new().fill(theme::SURFACE).inner_margin(16))
            .show(ui, |ui| {
                ui.horizontal(|ui| {
                    let button = ui.add(
                        egui::Button::new(RichText::new("Deny").size(18.0).strong())
                            .fill(theme::RED)
                            .min_size(egui::vec2(160.0, 40.0)),
                    );
                    // The only control, focused by default: Enter and Space deny.
                    if ui.memory(|m| m.focused().is_none()) {
                        button.request_focus();
                    }
                    deny |= button.clicked();
                    ui.vertical(|ui| {
                        ui.label(format!("Expires in {seconds_left} s. Silence denies."));
                        ui.label(muted("Esc or closing the window also denies."));
                    });
                });
            });
    }
    egui::CentralPanel::default()
        .frame(egui::Frame::new().fill(theme::BG).inner_margin(16))
        .show(ui, |ui| {
            egui::ScrollArea::vertical()
                .auto_shrink(false)
                .show(ui, |ui| match screen {
                    Screen::Starting => {
                        ui.horizontal(|ui| {
                            ui.label("Starting the worker and waiting for its request…");
                        });
                    }
                    Screen::Unavailable { detail } => {
                        ui.heading("Review unavailable");
                        ui.label(*detail);
                        ui.label(muted("Nothing was approved."));
                    }
                    Screen::Ended { title, detail } => {
                        ui.heading(*title);
                        ui.label(*detail);
                        ui.label(muted("You can close this window."));
                    }
                    Screen::Request { request: r, .. } => {
                        theme::card()
                            .stroke(egui::Stroke::new(1.0, theme::RED))
                            .show(ui, |ui| {
                                ui.set_width(ui.available_width());
                                ui.label(
                                    RichText::new("Approval is not available in this window")
                                        .strong(),
                                );
                                ui.label(format!("{}: {}", blocked.backend, blocked.reason));
                                ui.label(muted(
                                    "You can read the request and deny it. Approval stays with `ridge review` in a terminal, after this window closes.",
                                ));
                            });
                        theme::card().show(ui, |ui| {
                            ui.set_width(ui.available_width());
                            // The payload comes first so that it is on screen at any scaling.
                            ui.label(muted(format!(
                                "{} · payload, inert text with control characters escaped",
                                r.operation
                            )));
                            egui::Frame::new()
                                .fill(theme::BG)
                                .inner_margin(10)
                                .corner_radius(6)
                                .show(ui, |ui| {
                                    ui.set_width(ui.available_width());
                                    egui::ScrollArea::vertical()
                                        .id_salt("payload")
                                        .max_height(140.0)
                                        .show(ui, |ui| {
                                            ui.add(
                                                egui::Label::new(
                                                    RichText::new(&r.payload).monospace(),
                                                )
                                                .wrap(),
                                            );
                                        });
                                });
                            ui.add_space(6.0);
                            egui::Grid::new("request")
                                .num_columns(2)
                                .spacing([24.0, 8.0])
                                .show(ui, |ui| {
                                    field(ui, "Job", &r.job.to_string());
                                    field(ui, "State", &r.state);
                                    field(ui, "Operation", &r.operation);
                                    field(ui, "Effect", "One synthetic step. No external action.");
                                    field(ui, "Revision", &format!("{} (fence {})", r.revision, r.fence));
                                    field(ui, "Policy", &format!("version {}", r.policy));
                                    field(ui, "Payload SHA-256", &r.payload_digest);
                                });
                        });
                    }
                });
        });
    deny || (escape && matches!(screen, Screen::Request { .. } | Screen::Starting))
}

pub struct ReviewApp {
    #[cfg(target_os = "linux")]
    session: crate::session::Session,
    blocked: trust::Blocked,
}

impl ReviewApp {
    #[cfg(target_os = "linux")]
    pub fn start(db: PathBuf, job: i64, ttl: u64, ctx: &egui::Context) -> Self {
        let worker = std::env::current_exe()
            .map(|p| p.with_file_name("ridge"))
            .unwrap_or_default();
        let ctx = ctx.clone();
        Self {
            session: crate::session::Session::start(
                db,
                job,
                std::time::Duration::from_secs(ttl),
                worker,
                move || ctx.request_repaint(),
            ),
            blocked: trust::current(),
        }
    }
    #[cfg(not(target_os = "linux"))]
    pub fn start(_: PathBuf, _: i64, _: u64, _: &egui::Context) -> Self {
        Self {
            blocked: trust::current(),
        }
    }

    #[cfg(target_os = "linux")]
    fn screen(&self) -> Screen {
        use crate::decision::Phase;
        let s = &self.session;
        match (s.decision.phase(), &s.view, s.problem) {
            (_, None, Some(detail)) => Screen::Unavailable { detail },
            (Phase::Ended(o), _, _) => Screen::Ended {
                title: o.title(),
                detail: o.explanation(),
            },
            (Phase::Waiting { .. }, Some(v), _) => Screen::Request {
                request: Request {
                    job: v.job,
                    state: v.state.replace('_', " "),
                    fence: v.fence,
                    revision: v.revision,
                    operation: v.operation.clone(),
                    payload: v.payload_full.clone(),
                    payload_digest: v.payload_digest.clone(),
                    policy: v.policy,
                },
                seconds_left: s
                    .remaining()
                    .map_or(0, |d| d.as_millis().div_ceil(1000) as u64),
            },
            _ => Screen::Starting,
        }
    }
}

impl eframe::App for ReviewApp {
    #[cfg(target_os = "linux")]
    fn ui(&mut self, ui: &mut Ui, _: &mut eframe::Frame) {
        use crate::decision::Phase;
        self.session.poll();
        if draw(ui, &self.screen(), self.blocked) {
            self.session.deny();
        }
        if !matches!(self.session.decision.phase(), Phase::Ended(_)) {
            // Once a second is enough for the countdown and for noticing a lost worker.
            // Wake at the next whole second of the countdown.
            let next = self
                .session
                .remaining()
                .map_or(1000, |left| (left.as_millis() as u64 % 1000).max(20));
            ui.ctx()
                .request_repaint_after(std::time::Duration::from_millis(next));
        }
    }
    #[cfg(not(target_os = "linux"))]
    fn ui(&mut self, ui: &mut Ui, _: &mut eframe::Frame) {
        let screen = Screen::Unavailable {
            detail: "Review is disabled on this platform. `ridge-desk view` still works.",
        };
        draw(ui, &screen, self.blocked);
    }
    #[cfg(target_os = "linux")]
    fn on_exit(&mut self, _: Option<&eframe::glow::Context>) {
        self.session.close();
    }
}
