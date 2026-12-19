//! The read-only activity window: pending jobs, finished jobs, the event history and details.
//! It loads only when opened or asked to refresh, and never writes.
use crate::theme::{self, muted, utc};
use eframe::egui::{self, Key, Modifiers, RichText, Ui};
use ridge_policy::store::{
    viewer::{load, Activity, JobSummary, Loaded, Query, Tab, ViewError, PAGE_SIZE},
    State,
};
use std::{path::PathBuf, sync::mpsc};

pub struct ViewerApp {
    path: PathBuf,
    pub query: Query,
    data: Option<(Tab, usize, Loaded)>,
    error: Option<ViewError>,
    pending: Option<mpsc::Receiver<(Query, Result<Loaded, ViewError>)>>,
    scroll_to_selected: bool,
}

impl ViewerApp {
    pub fn new(path: PathBuf, ctx: &egui::Context) -> Self {
        let mut app = Self {
            path,
            query: Query::default(),
            data: None,
            error: None,
            pending: None,
            scroll_to_selected: false,
        };
        app.refresh(ctx);
        app
    }

    pub fn is_loading(&self) -> bool {
        self.pending.is_some()
    }
    pub fn error(&self) -> Option<ViewError> {
        self.error
    }
    /// What is on screen, if it was loaded for the current tab and page.
    pub fn loaded(&self) -> Option<&Loaded> {
        self.data
            .as_ref()
            .filter(|(tab, page, _)| (*tab, *page) == (self.query.tab, self.query.page))
            .map(|(_, _, l)| l)
    }

    /// Read on another thread so a slow disk or a busy writer never freezes the window.
    pub fn refresh(&mut self, ctx: &egui::Context) {
        let (tx, rx) = mpsc::channel();
        let (path, query, ctx) = (self.path.clone(), self.query, ctx.clone());
        std::thread::spawn(move || {
            let _ = tx.send((query, load(&path, query)));
            ctx.request_repaint();
        });
        self.pending = Some(rx);
    }

    fn receive(&mut self) {
        let Some(rx) = &self.pending else { return };
        match rx.try_recv() {
            Ok((query, Ok(loaded))) => {
                self.data = Some((query.tab, query.page, loaded));
                self.error = None;
                self.pending = None;
            }
            Ok((_, Err(e))) => {
                // Keep what was shown and mark it stale.
                self.error = Some(e);
                self.pending = None;
            }
            Err(mpsc::TryRecvError::Disconnected) => self.pending = None,
            Err(mpsc::TryRecvError::Empty) => {}
        }
    }

    fn total(&self) -> usize {
        self.data
            .as_ref()
            .map_or(0, |(_, _, l)| match self.query.tab {
                Tab::Pending => l.counts.pending,
                Tab::History => l.counts.history,
                Tab::Activity => l.counts.activity,
            })
    }
    fn pages(&self) -> usize {
        self.total().div_ceil(PAGE_SIZE).max(1)
    }

    fn show_tab(&mut self, tab: Tab, ctx: &egui::Context) {
        self.query = Query {
            tab,
            page: 0,
            selected: None,
        };
        self.refresh(ctx);
    }
    fn turn(&mut self, forward: bool, ctx: &egui::Context) {
        let page = if forward {
            (self.query.page + 1).min(self.pages() - 1)
        } else {
            self.query.page.saturating_sub(1)
        };
        if page != self.query.page {
            self.query.page = page;
            self.query.selected = None;
            self.refresh(ctx);
        }
    }
    fn select(&mut self, job: i64, ctx: &egui::Context) {
        self.query.selected = Some(job);
        self.refresh(ctx);
    }
    /// The job ids in list order, for arrow keys.
    fn ids(&self) -> Vec<i64> {
        self.loaded().map_or_else(Vec::new, |l| {
            if self.query.tab == Tab::Activity {
                l.activity.iter().filter_map(|a| a.job).collect()
            } else {
                l.jobs.iter().map(|j| j.id).collect()
            }
        })
    }
    fn step(&mut self, down: bool, ctx: &egui::Context) {
        let mut ids = self.ids();
        ids.dedup();
        if ids.is_empty() {
            return;
        }
        let next = match self
            .query
            .selected
            .and_then(|s| ids.iter().position(|id| *id == s))
        {
            Some(i) if down => (i + 1).min(ids.len() - 1),
            Some(i) => i.saturating_sub(1),
            None => 0,
        };
        self.scroll_to_selected = true;
        self.select(ids[next], ctx);
    }

    fn keys(&mut self, ctx: &egui::Context) {
        let pressed = |key| ctx.input_mut(|i| i.consume_key(Modifiers::NONE, key));
        for (key, tab) in [
            (Key::Num1, Tab::Pending),
            (Key::Num2, Tab::History),
            (Key::Num3, Tab::Activity),
        ] {
            if pressed(key) {
                self.show_tab(tab, ctx);
            }
        }
        if pressed(Key::F5) || pressed(Key::R) {
            self.refresh(ctx);
        }
        if pressed(Key::ArrowDown) {
            self.step(true, ctx);
        }
        if pressed(Key::ArrowUp) {
            self.step(false, ctx);
        }
        if pressed(Key::PageDown) {
            self.turn(true, ctx);
        }
        if pressed(Key::PageUp) {
            self.turn(false, ctx);
        }
    }

    pub fn draw(&mut self, ui: &mut Ui) {
        self.receive();
        let ctx = ui.ctx().clone();
        self.keys(&ctx);
        self.header(ui);
        self.footer(ui);
        let width = (ui.available_width() * 0.36).clamp(280.0, 520.0);
        egui::Panel::right("detail")
            .exact_size(width)
            .resizable(false)
            .frame(egui::Frame::new().fill(theme::SURFACE).inner_margin(16))
            .show(ui, |ui| self.detail(ui));
        egui::CentralPanel::default()
            .frame(egui::Frame::new().fill(theme::BG).inner_margin(16))
            .show(ui, |ui| self.list(ui));
    }

    fn header(&mut self, ui: &mut Ui) {
        let ctx = ui.ctx().clone();
        egui::Panel::top("head")
            .frame(egui::Frame::new().fill(theme::BG).inner_margin(16))
            .show(ui, |ui| {
                ui.horizontal(|ui| {
                    theme::wordmark(ui);
                    ui.label(muted("activity · read-only"));
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        if ui.button("Refresh  (F5)").clicked() {
                            self.refresh(&ctx);
                        }
                        if self.is_loading() {
                            ui.spinner();
                        }
                    });
                });
                ui.add_space(8.0);
                ui.horizontal(|ui| {
                    let counts = self.data.as_ref().map(|(_, _, l)| l.counts.clone());
                    for (tab, name, key) in [
                        (Tab::Pending, "Pending", 1),
                        (Tab::History, "History", 2),
                        (Tab::Activity, "Activity", 3),
                    ] {
                        let count = counts.as_ref().map(|c| match tab {
                            Tab::Pending => c.pending,
                            Tab::History => c.history,
                            Tab::Activity => c.activity,
                        });
                        let label = match count {
                            Some(n) => format!("{key}  {name}  {n}"),
                            None => format!("{key}  {name}"),
                        };
                        if ui.selectable_label(self.query.tab == tab, label).clicked() {
                            self.show_tab(tab, &ctx);
                        }
                    }
                });
            });
    }

    fn footer(&mut self, ui: &mut Ui) {
        let ctx = ui.ctx().clone();
        egui::Panel::bottom("foot")
            .frame(egui::Frame::new().fill(theme::SURFACE).inner_margin(10))
            .show(ui, |ui| {
                ui.horizontal(|ui| {
                    let (page, pages) = (self.query.page, self.pages());
                    if ui
                        .add_enabled(page > 0, egui::Button::new("Previous"))
                        .clicked()
                    {
                        self.turn(false, &ctx);
                    }
                    if ui
                        .add_enabled(page + 1 < pages, egui::Button::new("Next"))
                        .clicked()
                    {
                        self.turn(true, &ctx);
                    }
                    ui.label(muted(format!("Page {} of {pages}", page + 1)));
                    if self.data.is_some() {
                        ui.separator();
                    }
                    match (self.error, &self.data) {
                        (Some(_), Some((_, _, l))) => {
                            ui.label(
                                RichText::new(format!("STALE · last read {}", utc(l.read_at)))
                                    .color(theme::RED),
                            );
                        }
                        (None, Some((_, _, l))) => {
                            ui.label(muted(format!("Read {}", utc(l.read_at))));
                        }
                        _ => {}
                    }
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        ui.label(muted("Local, unauthenticated history"));
                    });
                });
            });
    }

    fn list(&mut self, ui: &mut Ui) {
        let ctx = ui.ctx().clone();
        if let Some(e) = self.error {
            theme::card()
                .stroke(egui::Stroke::new(1.0, theme::RED))
                .show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.label(RichText::new("Could not read the database").strong());
                    ui.label(e.message());
                });
        }
        let Some(loaded) = self.loaded().cloned() else {
            if self.is_loading() {
                ui.label(muted("Loading…"));
            }
            return;
        };
        let activity = self.query.tab == Tab::Activity;
        if (activity && loaded.activity.is_empty()) || (!activity && loaded.jobs.is_empty()) {
            ui.add_space(24.0);
            ui.vertical_centered(|ui| {
                ui.heading(match self.query.tab {
                    Tab::Pending => "Nothing pending",
                    Tab::History => "No finished jobs",
                    Tab::Activity => "No activity yet",
                });
                ui.label(muted("Press F5 to read again."));
            });
            return;
        }
        let mut clicked = None;
        let scroll = std::mem::take(&mut self.scroll_to_selected);
        egui::ScrollArea::vertical()
            .auto_shrink(false)
            .show(ui, |ui| {
                ui.spacing_mut().item_spacing.y = 4.0;
                if activity {
                    for a in &loaded.activity {
                        let chosen = a.job.is_some() && a.job == self.query.selected;
                        if row(ui, ("event", a.seq), chosen, scroll, |ui| event_line(ui, a)) {
                            clicked = a.job;
                        }
                    }
                } else {
                    for j in &loaded.jobs {
                        let chosen = Some(j.id) == self.query.selected;
                        if row(ui, ("job", j.id), chosen, scroll, |ui| job_line(ui, j)) {
                            clicked = Some(j.id);
                        }
                    }
                }
            });
        if let Some(job) = clicked {
            self.select(job, &ctx);
        }
    }

    fn detail(&mut self, ui: &mut Ui) {
        let detail = self
            .data
            .as_ref()
            .and_then(|(_, _, l)| l.detail.as_ref())
            .filter(|(j, _)| Some(j.id) == self.query.selected);
        let Some((job, events)) = detail else {
            ui.label(RichText::new("Job details").strong());
            ui.label(muted("Select a row, or press the Down arrow."));
            return;
        };
        egui::ScrollArea::vertical()
            .id_salt("detail")
            .auto_shrink(false)
            .show(ui, |ui| {
                ui.heading(format!("Job {}", job.id));
                ui.label(theme::state_text(job.state));
                ui.add_space(6.0);
                egui::Grid::new("fields").num_columns(2).show(ui, |ui| {
                    for (name, value) in fields(job) {
                        ui.label(muted(name));
                        ui.label(RichText::new(value).monospace().size(12.5));
                        ui.end_row();
                    }
                });
                if job.state == State::Interrupted {
                    ui.label(muted(
                        "Interrupted means unfinished. It does not show that anyone denied it.",
                    ));
                }
                ui.add_space(10.0);
                ui.label(RichText::new("Events, newest first").strong());
                if events.is_empty() {
                    ui.label(muted("No events kept for this job."));
                }
                for e in events {
                    ui.label(RichText::new(e.event).monospace());
                    ui.label(muted(utc(e.at)).size(11.0));
                }
            });
    }
}

fn fields(job: &JobSummary) -> Vec<(&'static str, String)> {
    let mut out = vec![
        ("Created", utc(job.created)),
        ("Updated", utc(job.updated)),
        ("Revision", job.revision.to_string()),
        ("Fence", job.fence.to_string()),
    ];
    match job.lease_left_ms {
        Some(0) => out.push(("Lease", "lapsed".into())),
        Some(ms) => out.push(("Lease", format!("{} s left when read", ms.div_euclid(1000)))),
        None => {}
    }
    out
}

/// A full-width focusable row. Returns true when chosen with the mouse or keyboard.
fn row(
    ui: &mut Ui,
    key: (&str, i64),
    chosen: bool,
    scroll: bool,
    add: impl FnOnce(&mut Ui),
) -> bool {
    let fill = if chosen {
        theme::RAISED
    } else {
        theme::SURFACE
    };
    let inner = egui::Frame::new()
        .fill(fill)
        .corner_radius(6)
        .inner_margin(egui::Margin::symmetric(12, 8))
        .show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal(add);
        });
    // An explicit id so that Tab reaches the row and Enter or Space opens it.
    let response = ui.interact(inner.response.rect, ui.id().with(key), egui::Sense::click());
    if chosen {
        // A bar as well as a fill, so selection does not depend on color.
        let r = response.rect;
        ui.painter().rect_filled(
            egui::Rect::from_min_size(r.min, egui::vec2(3.0, r.height())),
            1,
            theme::RED,
        );
        if scroll {
            response.scroll_to_me(None);
        }
    }
    if response.has_focus() || response.hovered() {
        ui.painter().rect_stroke(
            response.rect,
            6,
            egui::Stroke::new(1.5, theme::TEXT),
            egui::StrokeKind::Inside,
        );
    }
    response.clicked()
}

fn text(ui: &mut Ui, value: RichText) {
    ui.add(egui::Label::new(value).selectable(false).truncate());
}
fn job_line(ui: &mut Ui, j: &JobSummary) {
    text(ui, RichText::new(format!("#{:<5}", j.id)).monospace());
    text(ui, theme::state_text(j.state));
    text(ui, muted(format!("updated {}", utc(j.updated))));
}
fn event_line(ui: &mut Ui, a: &Activity) {
    text(ui, muted(utc(a.at)).monospace().size(12.0));
    text(ui, RichText::new(a.event).monospace());
    if let Some(job) = a.job {
        text(ui, muted(format!("job {job}")));
    }
}

impl eframe::App for ViewerApp {
    fn ui(&mut self, ui: &mut Ui, _: &mut eframe::Frame) {
        self.draw(ui);
    }
}
