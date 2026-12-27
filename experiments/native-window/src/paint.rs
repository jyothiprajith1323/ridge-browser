//! Drawing with GDI, into memory first so that nothing flickers. All positions come from chrome.rs.
use crate::{
    chrome::{scale, Area, Element, Layout},
    shell::wide,
};
use windows::{
    core::PCWSTR,
    Win32::{
        Foundation::*,
        Graphics::Gdi::*,
        UI::{
            Accessibility::{HCF_HIGHCONTRASTON, HIGHCONTRASTW},
            WindowsAndMessaging::*,
        },
    },
};

pub const LABEL: &str = "LOCAL PROTOTYPE · NOT A BROWSER";

#[derive(Clone, Copy)]
pub struct Palette {
    back: COLORREF,
    surface: COLORREF,
    line: COLORREF,
    ink: COLORREF,
    muted: COLORREF,
    alert: COLORREF,
    /// The selected tab.
    chosen: COLORREF,
    on_chosen: COLORREF,
}

impl Palette {
    /// The colours of ShellWindow.xaml, or the person's own when high contrast is on.
    pub fn current() -> Self {
        let size = std::mem::size_of::<HIGHCONTRASTW>() as u32;
        let mut wanted = HIGHCONTRASTW { cbSize: size, ..Default::default() };
        let read = unsafe {
            SystemParametersInfoW(
                SPI_GETHIGHCONTRAST,
                size,
                Some(&mut wanted as *mut _ as *mut _),
                SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(0),
            )
        };
        if read.is_ok() && wanted.dwFlags.contains(HCF_HIGHCONTRASTON) {
            let system = |index| COLORREF(unsafe { GetSysColor(index) });
            let text = system(COLOR_WINDOWTEXT);
            return Palette {
                back: system(COLOR_WINDOW),
                surface: system(COLOR_WINDOW),
                line: text,
                ink: text,
                muted: text,
                alert: text,
                chosen: system(COLOR_HIGHLIGHT),
                on_chosen: system(COLOR_HIGHLIGHTTEXT),
            };
        }
        // Written as red, green, blue; Windows stores the reverse.
        let rgb = |c: u32| COLORREF((c & 0xFF) << 16 | (c & 0xFF00) | c >> 16);
        Palette {
            back: rgb(0x111113),
            surface: rgb(0x18181B),
            line: rgb(0x6A6A72),
            ink: rgb(0xF5F5F5),
            muted: rgb(0xA7A7AD),
            alert: rgb(0xFF6B63),
            chosen: rgb(0x232326),
            on_chosen: rgb(0xF5F5F5),
        }
    }
}

pub struct Scene {
    pub layout: Layout,
    pub palette: Palette,
    pub names: Vec<String>,
    pub selected: usize,
    /// The control with the keyboard, or None while the page or another program has it.
    pub focus: Option<Element>,
    pub hover: Option<Element>,
    pub origin: String,
    pub notice: &'static str,
    pub status: String,
    pub alert: bool,
}

pub fn paint(window: HWND, scene: &Scene) {
    unsafe {
        let mut job = PAINTSTRUCT::default();
        let screen = BeginPaint(window, &mut job);
        let mut client = RECT::default();
        let _ = GetClientRect(window, &mut client);
        let dc = CreateCompatibleDC(Some(screen));
        let picture = CreateCompatibleBitmap(screen, client.right.max(1), client.bottom.max(1));
        let before = SelectObject(dc, picture.into());
        Pen { dc, scene }.everything(client);
        let _ = BitBlt(screen, 0, 0, client.right, client.bottom, Some(dc), 0, 0, SRCCOPY);
        SelectObject(dc, before);
        let _ = DeleteObject(picture.into());
        let _ = DeleteDC(dc);
        let _ = EndPaint(window, &job);
    }
}

struct Pen<'a> {
    dc: HDC,
    scene: &'a Scene,
}

impl Pen<'_> {
    fn px(&self, units: i32) -> i32 {
        scale(units, self.scene.layout.dpi)
    }

    fn everything(&self, client: RECT) {
        let (scene, colours, layout) = (self.scene, &self.scene.palette, &self.scene.layout);
        unsafe {
            let back = CreateSolidBrush(colours.back);
            FillRect(self.dc, &client, back);
            let _ = DeleteObject(back.into());
            SetBkMode(self.dc, TRANSPARENT);
        }
        let (body, mono) = (windows::core::w!("Segoe UI"), windows::core::w!("Consolas"));
        let left = DT_LEFT | DT_END_ELLIPSIS;

        let label = layout.label;
        let split = (label.left + self.px(76)).min(label.right);
        self.text("RIDGE", Area { right: split, ..label }, mono, 18, colours.ink, left);
        self.text(LABEL, Area { left: split, ..label }, mono, 12, colours.alert, left);

        for (element, sign) in [(Element::Minimise, "—"), (Element::Maximise, "□"), (Element::Close, "✕")] {
            let area = layout.area(element);
            self.control(element, None, None);
            self.text(sign, area, body, 14, colours.ink, DT_CENTER);
        }
        for (n, name) in scene.names.iter().enumerate() {
            let (element, chosen) = (Element::Tab(n), n == scene.selected);
            let (fill, ink) = if chosen { (colours.chosen, colours.on_chosen) } else { (colours.surface, colours.ink) };
            self.control(element, Some(fill), Some(if chosen { colours.ink } else { colours.line }));
            self.text(name, layout.area(element).inset(self.px(3)), body, 14, ink, DT_CENTER | DT_END_ELLIPSIS);
        }
        self.shape(layout.origin, 6, 1, Some(colours.surface), Some(colours.surface));
        let origin = Area { left: layout.origin.left + self.px(12), right: layout.origin.right - self.px(12), ..layout.origin };
        self.text(&scene.origin, origin, mono, 14, colours.ink, left);
        self.text(scene.notice, layout.page, body, 14, colours.muted, DT_CENTER | DT_END_ELLIPSIS);
        self.text(&scene.status, layout.status, body, 12, if scene.alert { colours.alert } else { colours.muted }, left);
    }

    /// The face of a button or tab, with a thick ring around it while it has the keyboard.
    fn control(&self, element: Element, fill: Option<COLORREF>, line: Option<COLORREF>) {
        let (area, ink) = (self.scene.layout.area(element), self.scene.palette.ink);
        let line = if self.scene.hover == Some(element) { Some(ink) } else { line };
        if fill.is_some() || line.is_some() {
            self.shape(area.inset(self.px(2)), 6, 1, fill, line);
        }
        if self.scene.focus == Some(element) {
            self.shape(area.inset(self.px(1)), 8, 2, None, Some(ink));
        }
    }

    fn shape(&self, area: Area, corner: i32, thick: i32, fill: Option<COLORREF>, line: Option<COLORREF>) {
        unsafe {
            let pen = match line {
                Some(colour) => CreatePen(PS_SOLID, self.px(thick).max(1), colour),
                None => CreatePen(PS_NULL, 0, COLORREF(0)),
            };
            let brush = fill.map(|colour| CreateSolidBrush(colour));
            let inside = brush.map_or_else(|| GetStockObject(NULL_BRUSH), |b| b.into());
            let (old_pen, old_brush) = (SelectObject(self.dc, pen.into()), SelectObject(self.dc, inside));
            let round = self.px(2 * corner);
            let _ = RoundRect(self.dc, area.left, area.top, area.right, area.bottom, round, round);
            SelectObject(self.dc, old_pen);
            SelectObject(self.dc, old_brush);
            let _ = DeleteObject(pen.into());
            if let Some(brush) = brush {
                let _ = DeleteObject(brush.into());
            }
        }
    }

    /// One line of text, in the middle of the area's height.
    fn text(&self, text: &str, area: Area, face: PCWSTR, size: i32, colour: COLORREF, how: DRAW_TEXT_FORMAT) {
        if text.is_empty() {
            return; // an empty slice has no valid address to pass on
        }
        let mut letters = wide(text).to_vec();
        let mut place = RECT { left: area.left, top: area.top, right: area.right, bottom: area.bottom };
        unsafe {
            let font = CreateFontW(
                -self.px(size), 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                CLEARTYPE_QUALITY, 0, face,
            );
            let before = SelectObject(self.dc, font.into());
            SetTextColor(self.dc, colour);
            DrawTextW(self.dc, &mut letters, &mut place, how | DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX);
            SelectObject(self.dc, before);
            let _ = DeleteObject(font.into());
        }
    }
}
