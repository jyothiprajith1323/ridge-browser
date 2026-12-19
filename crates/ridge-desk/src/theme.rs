//! Graphite surfaces, off-white type, one restrained red, and a dot-matrix wordmark drawn
//! locally. No external assets.
use eframe::egui::{self, Color32, CornerRadius, Frame, Margin, RichText, Stroke, Ui};
use ridge_policy::store::State;

pub const BG: Color32 = Color32::from_rgb(0x0D, 0x0D, 0x0F);
pub const SURFACE: Color32 = Color32::from_rgb(0x15, 0x15, 0x18);
pub const RAISED: Color32 = Color32::from_rgb(0x1E, 0x1E, 0x22);
pub const BORDER: Color32 = Color32::from_rgb(0x2E, 0x2E, 0x34);
pub const TEXT: Color32 = Color32::from_rgb(0xED, 0xEA, 0xE3);
pub const MUTED: Color32 = Color32::from_rgb(0xA3, 0xA0, 0x98);
pub const RED: Color32 = Color32::from_rgb(0xE5, 0x2B, 0x32);

pub fn apply(ctx: &egui::Context) {
    ctx.set_theme(egui::Theme::Dark);
    ctx.all_styles_mut(|style| {
        let v = &mut style.visuals;
        v.panel_fill = BG;
        v.window_fill = SURFACE;
        v.extreme_bg_color = BG;
        v.override_text_color = Some(TEXT);
        v.selection.bg_fill = Color32::from_rgb(0x3A, 0x17, 0x1A);
        v.selection.stroke = Stroke::new(1.0, TEXT);
        for w in [
            &mut v.widgets.inactive,
            &mut v.widgets.hovered,
            &mut v.widgets.active,
            &mut v.widgets.noninteractive,
        ] {
            w.corner_radius = CornerRadius::same(6);
            w.bg_stroke = Stroke::new(1.0, BORDER);
        }
        v.widgets.inactive.weak_bg_fill = RAISED;
        v.widgets.hovered.weak_bg_fill = BORDER;
        // Keyboard focus uses the hovered and active strokes: keep them bright and thick.
        v.widgets.hovered.bg_stroke = Stroke::new(2.0, TEXT);
        v.widgets.active.bg_stroke = Stroke::new(2.0, RED);
        style.spacing.item_spacing = egui::vec2(10.0, 8.0);
        style.spacing.button_padding = egui::vec2(14.0, 7.0);
    });
}

pub fn card() -> Frame {
    Frame::new()
        .fill(SURFACE)
        .stroke(Stroke::new(1.0, BORDER))
        .corner_radius(CornerRadius::same(8))
        .inner_margin(Margin::same(14))
}

pub fn muted(text: impl Into<String>) -> RichText {
    RichText::new(text).color(MUTED)
}

/// 5x7 dot glyphs, one row per byte, high bit on the left.
const GLYPHS: [[u8; 7]; 5] = [
    [
        0b11110, 0b10001, 0b10001, 0b11110, 0b10100, 0b10010, 0b10001,
    ], // R
    [
        0b11111, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b11111,
    ], // I
    [
        0b11110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b11110,
    ], // D
    [
        0b01110, 0b10001, 0b10000, 0b10111, 0b10001, 0b10001, 0b01110,
    ], // G
    [
        0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b11111,
    ], // E
];

pub fn wordmark(ui: &mut Ui) {
    let pitch = 3.4;
    let size = egui::vec2(pitch * (5.0 * 6.0 + 1.0), pitch * 7.0);
    let (rect, response) = ui.allocate_exact_size(size, egui::Sense::hover());
    for (letter, rows) in GLYPHS.iter().enumerate() {
        for (y, row) in rows.iter().enumerate() {
            for x in 0..5 {
                if row & (0b10000 >> x) != 0 {
                    let at = rect.min
                        + egui::vec2(
                            (letter * 6 + x) as f32 * pitch + pitch / 2.0,
                            y as f32 * pitch + pitch / 2.0,
                        );
                    ui.painter().circle_filled(at, pitch * 0.4, TEXT);
                }
            }
        }
    }
    let dot = egui::pos2(rect.max.x - pitch / 2.0, rect.max.y - pitch / 2.0);
    ui.painter().circle_filled(dot, pitch * 0.45, RED);
    response.widget_info(|| egui::WidgetInfo::labeled(egui::WidgetType::Label, true, "RIDGE"));
}

/// A state is always a word. Color only repeats it.
pub fn state_text(state: State) -> RichText {
    let text = state.label().replace('_', " ").to_uppercase();
    let color = match state {
        State::AwaitingApproval => RED,
        State::Running | State::Completed => TEXT,
        _ => MUTED,
    };
    RichText::new(text).color(color).monospace().size(12.0)
}

/// `YYYY-MM-DD HH:MM:SS UTC` from stored Unix seconds.
pub fn utc(unix: i64) -> String {
    let (days, rest) = (unix.div_euclid(86_400), unix.rem_euclid(86_400));
    // Civil-from-days (H. Hinnant), proleptic Gregorian.
    let z = days + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z - era * 146_097;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = doy - (153 * mp + 2) / 5 + 1;
    let month = if mp < 10 { mp + 3 } else { mp - 9 };
    let year = yoe + era * 400 + i64::from(month <= 2);
    format!(
        "{year:04}-{month:02}-{day:02} {:02}:{:02}:{:02} UTC",
        rest / 3600,
        rest / 60 % 60,
        rest % 60
    )
}

#[cfg(test)]
mod tests {
    #[test]
    fn timestamps_format_as_utc() {
        assert_eq!(super::utc(0), "1970-01-01 00:00:00 UTC");
        assert_eq!(super::utc(1_709_164_799), "2024-02-28 23:59:59 UTC");
        assert_eq!(super::utc(1_709_164_800), "2024-02-29 00:00:00 UTC");
    }
}
