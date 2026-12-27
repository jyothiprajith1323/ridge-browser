//! The window: its state, its messages, and what each control does.
//!
//! The state is never borrowed while Windows, WebView2 or UI Automation is called, because each of them
//! can call back into this file before it returns. Read or change the state first, then call.
use crate::{
    access,
    chrome::{scale, Act, Element, Focus, Hit, Key, Layout, Way},
    engine,
    paint::{self, Palette},
    policy::{self, Denied, Gate, Pace, Page, RefusedNavigation, Scenario},
};
use std::{cell::RefCell, fs, io::Write, path::PathBuf};
use webview2_com::Microsoft::Web::WebView2::Win32::*;
use windows::{
    core::{w, Result, HSTRING},
    Win32::{
        Foundation::*,
        Graphics::Gdi::*,
        Security::{GetTokenInformation, TokenElevation, TOKEN_ELEVATION, TOKEN_QUERY},
        System::{
            Com::{CoInitializeEx, COINIT_APARTMENTTHREADED},
            LibraryLoader::GetModuleHandleW,
            SystemInformation::GetSystemTimeAsFileTime,
            Threading::{GetCurrentProcess, GetProcessTimes, OpenProcessToken},
        },
        UI::{Accessibility::UiaRootObjectId, HiDpi::*, Input::KeyboardAndMouse::*, WindowsAndMessaging::*},
    },
};

// Timers.
const EXIT_LIMIT: usize = 1;
const SPEECH_PAUSE: usize = 2;
const LOAD_LIMIT: usize = 3;

// Messages this window sends to itself. WebView2 and UI Automation wait while they call us, so what they
// ask for is done after they have their answer.
/// A key pressed in the page: the key, then 1 for Ctrl and 2 for Shift.
pub const PAGE_KEY: u32 = WM_APP + 1;
/// Tab went past the end (1) or the start (0) of the page.
pub const PAGE_LEFT: u32 = WM_APP + 2;
/// Press the control with this id.
pub const PRESS: u32 = WM_APP + 3;
/// The page was hidden while it had the keyboard.
const TAKE_FOCUS: u32 = WM_APP + 4;
/// The window became active again and the page had the keyboard before.
const GIVE_FOCUS: u32 = WM_APP + 5;

const WM_MOUSELEAVE: u32 = 0x02A3; // windows-rs keeps it in the large Controls feature

pub struct View {
    pub page: Page,
    pub gate: Gate,
    pub refused: RefusedNavigation,
    /// Its engine was asked for. This happens once.
    pub started: bool,
    /// Every rule is in place. Before that nothing of the view may be on screen.
    pub ruled: bool,
    shown: bool,
    pub controller: Option<ICoreWebView2Controller>,
}

pub struct State {
    pub fixtures: PathBuf,
    pub scenario: Scenario,
    pub env: Option<ICoreWebView2Environment>,
    pub views: Vec<View>,
    pub focus: Focus,
    pub layout: Layout,
    palette: Palette,
    hover: Option<Element>,
    pressed: Option<Element>,
    status: String,
    alert: bool,
    pace: Pace,
    origin: String,
    /// The first page has been asked for.
    pub ready: bool,
    /// The engine was refused or has gone. No view may start again.
    pub stopped: bool,
    pub closing: bool,
    /// The browser process has ended, so closing has nothing to wait for.
    pub exited: bool,
    /// The benchmark has its last line.
    finished: bool,
    broken: bool,
}

impl State {
    pub fn page_on_screen(&self) -> bool {
        let view = &self.views[self.focus.selected];
        !self.closing && view.ruled && view.gate.visible()
    }

    pub fn notice(&self) -> &'static str {
        self.views[self.focus.selected].gate.notice()
    }

    /// What a screen reader calls each element.
    pub fn name(&self, element: Element) -> String {
        match element {
            Element::Label => format!("Ridge. {}", paint::LABEL),
            Element::Minimise => "Minimise".into(),
            Element::Maximise => "Maximise or restore".into(),
            Element::Close => "Close".into(),
            Element::Strip => "Tabs".into(),
            Element::Tab(n) => self.views[n].page.name.clone(),
            Element::Origin => self.origin.clone(),
            Element::Notice => self.notice().into(),
            Element::Status => self.status.clone(),
        }
    }
}

thread_local!(static STATE: RefCell<Option<State>> = const { RefCell::new(None) });

pub fn with<T>(f: impl FnOnce(&mut State) -> T) -> T {
    STATE.with(|s| f(s.borrow_mut().as_mut().expect("state is set before the window exists")))
}

/// For screen readers, which may call at any moment: None instead of a crash.
pub fn peek<T>(f: impl FnOnce(&State) -> T) -> Option<T> {
    STATE.with(|s| s.try_borrow().ok()?.as_ref().map(f))
}

/// Milliseconds since the process was created, in the form bench.ps1 reads.
pub fn mark(name: &str) {
    let ticks = |t: FILETIME| ((t.dwHighDateTime as u64) << 32) | t.dwLowDateTime as u64;
    let (mut made, mut a, mut b, mut c) = Default::default();
    let ms = unsafe {
        let _ = GetProcessTimes(GetCurrentProcess(), &mut made, &mut a, &mut b, &mut c);
        ticks(GetSystemTimeAsFileTime()).saturating_sub(ticks(made)) / 10_000
    };
    let mut out = std::io::stdout();
    let _ = writeln!(out, "ridge-bench {name}={ms}");
    let _ = out.flush();
}

fn elevated() -> bool {
    unsafe {
        let mut token = HANDLE::default();
        if OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token).is_err() {
            return true; // unknown counts as elevated
        }
        let (mut facts, mut size) = (TOKEN_ELEVATION::default(), 0u32);
        let read = GetTokenInformation(
            token,
            TokenElevation,
            Some(&mut facts as *mut _ as *mut _),
            std::mem::size_of::<TOKEN_ELEVATION>() as u32,
            &mut size,
        );
        let _ = CloseHandle(token);
        read.is_err() || facts.TokenIsElevated != 0
    }
}

pub fn main() {
    let args: Vec<_> = std::env::args_os().skip(1).collect();
    let words: Vec<_> = args.iter().skip(1).map(|a| a.to_string_lossy().into_owned()).collect();
    let fixtures = args.first().map(PathBuf::from).unwrap_or_default();
    let scenario = policy::scenario(&words)
        .filter(|s| (1..=s.tabs).all(|n| fixtures.join(format!("tab{n}")).join("index.html").is_file()));
    let Some(scenario) = scenario else {
        mark("badarguments");
        std::process::exit(2);
    };
    if elevated() {
        mark("refused");
        std::process::exit(10);
    }
    // These variables can change engine flags. They are removed from this process only.
    for (name, _) in std::env::vars_os() {
        if name.to_string_lossy().to_ascii_uppercase().starts_with("WEBVIEW2_") {
            std::env::remove_var(name);
        }
    }
    match run(fixtures, scenario) {
        Ok(()) if !with(|s| s.broken) => {}
        Ok(()) => std::process::exit(13), // already said, by its mark or in the window
        Err(_) => {
            mark("failed");
            std::process::exit(13);
        }
    }
}

fn run(fixtures: PathBuf, scenario: Scenario) -> Result<()> {
    unsafe {
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok()?;
    }
    let root = std::env::temp_dir().join("ridge-native-window");
    fs::create_dir_all(&root)?;
    let stamp = unsafe { GetSystemTimeAsFileTime() };
    let data = root.join(format!(
        "session-{}-{:x}{:08x}",
        std::process::id(),
        stamp.dwHighDateTime,
        stamp.dwLowDateTime
    ));
    fs::create_dir(&data)?; // must be new
    let views = (0..scenario.tabs).map(|n| View {
        page: Page::new(n),
        gate: Gate::default(),
        refused: RefusedNavigation::default(),
        started: false,
        ruled: false,
        shown: false,
        controller: None,
    });
    let state = State {
        fixtures,
        scenario,
        env: None,
        views: views.collect(),
        focus: Focus::new(scenario.tabs),
        layout: Layout::new(1100, 720, 96, scenario.tabs),
        palette: Palette::current(),
        hover: None,
        pressed: None,
        status: "Starting. Temporary data is removed on close.".into(),
        alert: false,
        pace: Pace::default(),
        origin: "BLOCKED".into(),
        ready: false,
        stopped: false,
        closing: false,
        exited: false,
        finished: false,
        broken: false,
    };
    STATE.with(|s| *s.borrow_mut() = Some(state));

    unsafe {
        let module = GetModuleHandleW(None)?;
        let class = WNDCLASSW {
            lpfnWndProc: Some(window_proc),
            hInstance: module.into(),
            hCursor: LoadCursorW(None, IDC_ARROW)?,
            lpszClassName: w!("RidgeNativeWindow"),
            ..Default::default()
        };
        RegisterClassW(&class);
        // The usual frame style, so that Windows keeps its own snapping, shadow and animation. The
        // visible title bar is removed in WM_NCCALCSIZE.
        let window = CreateWindowExW(
            WINDOW_EX_STYLE::default(),
            class.lpszClassName,
            w!("Ridge native window experiment"),
            WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN,
            CW_USEDEFAULT,
            CW_USEDEFAULT,
            1100,
            720,
            None,
            None,
            Some(module.into()),
            None,
        )?;
        first_place(window)?;
        engine::start(window, &data)?;
        let _ = ShowWindow(window, SW_SHOWNORMAL);
        let _ = UpdateWindow(window);
    }
    mark("window");

    let mut message = MSG::default();
    unsafe {
        while GetMessageW(&mut message, None, 0, 0).as_bool() {
            let _ = TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
    // The browser has exited or its time is up. A folder still in use is left and said so.
    if fs::remove_dir_all(&data).is_err() {
        mark("leftbehind");
    }
    Ok(())
}

// ---- Size and position ----

fn dpi(window: HWND) -> i32 {
    unsafe { GetDpiForWindow(window) }.max(96) as i32
}

/// The width of the invisible resize border that Windows keeps left, right and below.
fn border(window: HWND) -> i32 {
    let dpi = dpi(window) as u32;
    unsafe { GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi) }
}

/// A monitor's area without the taskbar.
fn work_area(monitor: HMONITOR) -> Option<RECT> {
    let mut info = MONITORINFO { cbSize: std::mem::size_of::<MONITORINFO>() as u32, ..Default::default() };
    unsafe { GetMonitorInfoW(monitor, &mut info) }.as_bool().then_some(info.rcWork)
}

fn work_area_of(window: HWND) -> Option<RECT> {
    work_area(unsafe { MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST) })
}

/// 1100 by 720 units, smaller if the screen is, in the middle of the free area. On a small or scaled
/// screen the preferred size would put the status line, which says what was blocked, below the edge.
fn first_place(window: HWND) -> Result<()> {
    let (dpi, border) = (dpi(window), border(window));
    let (mut width, mut height, mut x, mut y) = (scale(1100, dpi), scale(720, dpi), 0, 0);
    if let Some(work) = work_area_of(window) {
        width = width.min(work.right - work.left);
        height = height.min(work.bottom - work.top);
        x = work.left + (work.right - work.left - width) / 2;
        y = work.top + (work.bottom - work.top - height) / 2;
    }
    unsafe {
        SetWindowPos(
            window,
            None,
            x - border,
            y,
            width + 2 * border,
            height + border,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED,
        )?;
    }
    place_all(window);
    Ok(())
}

fn place_all(window: HWND) {
    let mut client = RECT::default();
    if unsafe { GetClientRect(window, &mut client) }.is_err() || client.right <= 0 || client.bottom <= 0 {
        return; // minimised: everything keeps its place
    }
    let dpi = dpi(window);
    let (controllers, page) = with(|s| {
        s.layout = Layout::new(client.right, client.bottom, dpi, s.views.len());
        (controllers(s), s.layout.page)
    });
    for controller in controllers {
        let _ = engine::place(&controller, page);
    }
    redraw(window);
}

fn controllers(s: &State) -> Vec<ICoreWebView2Controller> {
    s.views.iter().filter_map(|v| v.controller.clone()).collect()
}

pub fn redraw(window: HWND) {
    let _ = unsafe { InvalidateRect(Some(window), None, false) };
}

pub fn post(window: HWND, message: u32, first: usize, second: isize) {
    let _ = unsafe { PostMessageW(Some(window), message, WPARAM(first), LPARAM(second)) };
}

// ---- What the person sees and hears ----

/// The one place that shows or hides a view. Every change of a gate, a tab or the engine ends here.
pub fn update(window: HWND) {
    let step = with(|s| {
        if s.closing {
            return None;
        }
        let (selected, on) = (s.focus.selected, s.page_on_screen());
        let mut hide = Vec::new();
        for (n, view) in s.views.iter_mut().enumerate() {
            if view.shown && !(on && n == selected) {
                view.shown = false;
                hide.extend(view.controller.clone());
            }
        }
        let origin = s.views[selected].gate.origin(&s.views[selected].page);
        let before = std::mem::replace(&mut s.origin, origin.clone());
        let lost = s.focus.in_page && !on;
        if lost {
            s.focus.to(Element::Tab(selected));
        }
        Some((hide, (before != origin).then_some((before, origin)), lost))
    });
    let Some((hide, renamed, lost)) = step else { return };
    // Hide first, so that two views are never on screen together.
    for controller in hide {
        unsafe {
            if controller.SetIsVisible(false).is_err() {
                let _ = controller.Close(); // it must not stay on screen
            }
        }
    }
    // Decided again: hiding may have let another event in.
    let show = with(|s| {
        if !s.page_on_screen() {
            return None;
        }
        let view = &mut s.views[s.focus.selected];
        if std::mem::replace(&mut view.shown, true) { None } else { view.controller.clone() }
    });
    if show.is_some_and(|c| unsafe { c.SetIsVisible(true) }.is_err()) {
        with(|s| s.views[s.focus.selected].gate.fail());
        fail_benchmark();
        return update(window);
    }
    if lost {
        post(window, TAKE_FOCUS, 0, 0);
    }
    if let Some((before, after)) = renamed {
        access::renamed(window, Element::Origin, &before, &after);
    }
    redraw(window);
    let loaded = with(|s| {
        let loaded = !s.finished && s.views.iter().take(s.scenario.load).all(|v| v.gate.visible());
        s.finished |= loaded;
        loaded
    });
    if loaded {
        let _ = unsafe { KillTimer(Some(window), LOAD_LIMIT) };
        mark("allloaded");
        mark("done");
    }
}

/// The benchmark learns of a failure once, and only while it is still waiting.
pub fn fail_benchmark() {
    let waiting = with(|s| {
        s.broken = true;
        !std::mem::replace(&mut s.finished, true)
    });
    if waiting {
        mark("failed");
    }
}

pub fn show(window: HWND, text: String, alert: bool) {
    with(|s| {
        s.status = text;
        s.alert = alert;
    });
    redraw(window);
}

/// Show and speak something the person must know now.
pub fn say(window: HWND, text: String, alert: bool) {
    show(window, text, alert);
    speak(window);
}

fn speak(window: HWND) {
    let (text, alert, closing) = with(|s| (s.status.clone(), s.alert, s.closing));
    if !closing {
        access::announce(window, &text, alert);
    }
}

/// Something was refused. The refusal itself has already happened.
pub fn deny(window: HWND, tab: usize, kind: Denied) {
    let (text, now) = with(|s| (policy::describe(&s.views[tab].page.name, kind), s.pace.offer()));
    show(window, text, true);
    if now {
        speak(window);
        unsafe { SetTimer(Some(window), SPEECH_PAUSE, 3_000, None) };
    }
}

/// The engine cannot be used safely: hide every tab, start no more, and say so.
pub fn stop_everything(window: HWND, why: &str) {
    if with(|s| {
        s.stopped = true;
        s.views.iter_mut().for_each(|v| v.gate.fail());
        s.closing
    }) {
        return;
    }
    fail_benchmark();
    update(window);
    say(window, why.into(), true);
}

// ---- What the controls do ----

pub fn press(window: HWND, element: Element) {
    unsafe {
        match element {
            Element::Minimise => _ = ShowWindow(window, SW_MINIMIZE),
            Element::Maximise => {
                let how = if IsZoomed(window).as_bool() { SW_RESTORE } else { SW_MAXIMIZE };
                _ = ShowWindow(window, how);
            }
            Element::Close => post(window, WM_CLOSE, 0, 0),
            Element::Tab(n) => select(window, n),
            _ => {}
        }
    }
}

/// Show a tab. Its engine starts the first time, and only then.
fn select(window: HWND, tab: usize) {
    let Some((was_in_page, before)) = with(|s| {
        let before = s.focus.selected;
        s.focus.select(tab);
        (!s.closing).then_some((s.focus.in_page, before))
    }) else {
        return;
    };
    update(window);
    engine::start_tab(window, tab);
    if before != tab {
        access::selected(window, tab);
    }
    if was_in_page {
        enter_page(window, Way::Back); // does nothing while the new page is hidden; update moved the focus
    } else if chrome_has_focus(window) {
        access::focused(window);
    }
}

fn enter_page(window: HWND, way: Way) {
    let controller = with(|s| if s.page_on_screen() { s.views[s.focus.selected].controller.clone() } else { None });
    let Some(controller) = controller else { return };
    let reason = match way {
        Way::First => COREWEBVIEW2_MOVE_FOCUS_REASON_NEXT,
        Way::Last => COREWEBVIEW2_MOVE_FOCUS_REASON_PREVIOUS,
        Way::Back => COREWEBVIEW2_MOVE_FOCUS_REASON_PROGRAMMATIC,
    };
    if unsafe { controller.MoveFocus(reason) }.is_ok() {
        with(|s| s.focus.in_page = true);
    }
    redraw(window);
}

pub fn chrome_has_focus(window: HWND) -> bool {
    unsafe { GetFocus() == window }
}

/// The model already says which control has the keyboard; make Windows and screen readers agree.
fn take_focus(window: HWND) {
    if chrome_has_focus(window) {
        access::focused(window);
    } else {
        let _ = unsafe { SetFocus(Some(window)) }; // WM_SETFOCUS reports it
    }
    redraw(window);
}

pub fn focus_on(window: HWND, element: Element) {
    with(|s| s.focus.to(element));
    take_focus(window);
}

fn act(window: HWND, act: Act) {
    match act {
        Act::Nothing => {}
        Act::Focus => take_focus(window),
        Act::Press(element) => press(window, element),
        Act::Select(tab) => select(window, tab),
        Act::Page(way) => enter_page(window, way),
    }
}

/// The keys the window knows. Anything else belongs to Windows or to the page.
pub fn key(code: u32) -> Option<Key> {
    Some(match VIRTUAL_KEY(code as u16) {
        VK_TAB => Key::Tab,
        VK_F6 => Key::F6,
        VK_LEFT => Key::Left,
        VK_RIGHT => Key::Right,
        VK_HOME => Key::Home,
        VK_END => Key::End,
        VK_RETURN => Key::Enter,
        VK_SPACE => Key::Space,
        VIRTUAL_KEY(code @ 0x31..=0x39) => Key::Digit(code as usize - 0x30),
        VIRTUAL_KEY(code @ 0x61..=0x69) => Key::Digit(code as usize - 0x60), // the number pad
        _ => return None,
    })
}

pub fn down(key: VIRTUAL_KEY) -> bool {
    unsafe { GetKeyState(key.0 as i32) < 0 }
}

fn pressed_key(window: HWND, key: Key, ctrl: bool, shift: bool, in_page: bool) {
    let what = with(|s| {
        s.focus.in_page = in_page;
        let on = s.page_on_screen();
        s.focus.key(key, ctrl, shift, on)
    });
    act(window, what);
}

// ---- Messages ----

fn point(l: LPARAM) -> POINT {
    POINT { x: (l.0 & 0xFFFF) as i16 as i32, y: ((l.0 >> 16) & 0xFFFF) as i16 as i32 }
}

/// The control at a point of the client area.
fn control_at(p: POINT) -> Option<Element> {
    match with(|s| s.layout.hit(p.x, p.y, 0)) {
        Hit::On(element) if element.takes_focus() => Some(element),
        _ => None,
    }
}

/// The caption buttons are reported to Windows by name, so that Windows 11 can offer its snap layouts.
fn caption_button(code: WPARAM) -> Option<Element> {
    match code.0 as u32 {
        HTMINBUTTON => Some(Element::Minimise),
        HTMAXBUTTON => Some(Element::Maximise),
        HTCLOSE => Some(Element::Close),
        _ => None,
    }
}

fn hover(window: HWND, element: Option<Element>, flags: TRACKMOUSEEVENT_FLAGS) {
    if with(|s| std::mem::replace(&mut s.hover, element)) != element {
        redraw(window);
    }
    if element.is_some() {
        let mut track = TRACKMOUSEEVENT {
            cbSize: std::mem::size_of::<TRACKMOUSEEVENT>() as u32,
            dwFlags: flags,
            hwndTrack: window,
            dwHoverTime: 0,
        };
        let _ = unsafe { TrackMouseEvent(&mut track) };
    }
}

unsafe extern "system" fn window_proc(window: HWND, message: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    let usual = || unsafe { DefWindowProcW(window, message, w, l) };
    match message {
        WM_NCCALCSIZE if w.0 != 0 => {
            // Keep the resize borders left, right and below, and draw over the system title bar.
            let sizes = l.0 as *mut NCCALCSIZE_PARAMS;
            let whole = (*sizes).rgrc[0];
            let answer = usual();
            (*sizes).rgrc[0].top = whole.top;
            if IsZoomed(window).as_bool() {
                // A maximised window is larger than the screen by its borders. Its content is not.
                if let Some(work) = work_area(MonitorFromRect(&whole, MONITOR_DEFAULTTONEAREST)) {
                    (*sizes).rgrc[0] = work;
                }
            }
            return answer;
        }
        // -1 keeps Windows from drawing its own title bar over ours.
        WM_NCACTIVATE => return DefWindowProcW(window, message, w, LPARAM(-1)),
        WM_NCHITTEST => {
            let usual = usual();
            if usual.0 != HTCLIENT as isize {
                return usual;
            }
            let mut p = point(l);
            let _ = ScreenToClient(window, &mut p);
            let edge = if IsZoomed(window).as_bool() { 0 } else { border(window) };
            return LRESULT(match with(|s| s.layout.hit(p.x, p.y, edge)) {
                Hit::TopLeft => HTTOPLEFT,
                Hit::Top => HTTOP,
                Hit::TopRight => HTTOPRIGHT,
                Hit::Caption => HTCAPTION,
                Hit::On(Element::Minimise) => HTMINBUTTON,
                Hit::On(Element::Maximise) => HTMAXBUTTON,
                Hit::On(Element::Close) => HTCLOSE,
                Hit::On(_) | Hit::Nothing => HTCLIENT,
            } as isize);
        }
        WM_NCMOUSEMOVE => {
            hover(window, caption_button(w), TME_LEAVE | TME_NONCLIENT);
            return usual();
        }
        WM_NCMOUSELEAVE => {
            hover(window, None, TME_LEAVE);
            with(|s| s.pressed = None);
            return usual();
        }
        WM_NCLBUTTONDOWN | WM_NCLBUTTONDBLCLK => {
            let button = caption_button(w);
            with(|s| s.pressed = button);
            if button.is_none() {
                return usual();
            }
        }
        WM_NCLBUTTONUP => {
            let was = with(|s| s.pressed.take());
            match caption_button(w) {
                Some(button) if was == Some(button) => press(window, button),
                Some(_) => {}
                None => return usual(),
            }
        }
        WM_MOUSEMOVE => hover(window, control_at(point(l)), TME_LEAVE),
        WM_MOUSELEAVE => hover(window, None, TME_LEAVE),
        WM_LBUTTONDOWN => {
            let element = control_at(point(l));
            with(|s| s.pressed = element);
            if let Some(element) = element {
                focus_on(window, element);
                SetCapture(window);
            }
        }
        WM_LBUTTONUP => {
            let was = with(|s| s.pressed.take());
            let _ = ReleaseCapture();
            if let Some(element) = control_at(point(l)).filter(|e| was == Some(*e)) {
                press(window, element);
            }
        }
        WM_KEYDOWN => {
            let Some(key) = key(w.0 as u32) else { return usual() };
            let again = l.0 & (1 << 30) != 0;
            if !(again && matches!(key, Key::Enter | Key::Space)) {
                pressed_key(window, key, down(VK_CONTROL), down(VK_SHIFT), false);
            }
        }
        PAGE_KEY => {
            if let Some(key) = key(w.0 as u32) {
                pressed_key(window, key, l.0 & 1 != 0, l.0 & 2 != 0, true);
            }
        }
        PAGE_LEFT => {
            let what = with(|s| s.focus.leave_page(w.0 != 0));
            act(window, what);
        }
        PRESS => {
            if let Some(element) = with(|s| Element::from_id(w.0 as i32, s.views.len())) {
                press(window, element);
            }
        }
        TAKE_FOCUS => {
            if !with(|s| s.focus.in_page) {
                take_focus(window);
            }
        }
        GIVE_FOCUS => {
            // Unless the person has clicked one of our controls in the meantime.
            if with(|s| s.focus.in_page) {
                enter_page(window, Way::Back);
            }
        }
        WM_SETFOCUS => {
            if with(|s| s.focus.in_page && s.page_on_screen()) {
                post(window, GIVE_FOCUS, 0, 0);
            } else {
                with(|s| s.focus.in_page = false);
                access::focused(window);
            }
            redraw(window);
        }
        WM_KILLFOCUS => redraw(window),
        WM_GETOBJECT if l.0 as i32 == UiaRootObjectId => return access::answer(window, w, l),
        WM_GETMINMAXINFO => {
            if let Some(work) = work_area_of(window) {
                let (dpi, border) = (dpi(window), border(window));
                (*(l.0 as *mut MINMAXINFO)).ptMinTrackSize = POINT {
                    x: scale(640, dpi).min(work.right - work.left) + 2 * border,
                    y: scale(420, dpi).min(work.bottom - work.top) + border,
                };
            }
        }
        WM_DPICHANGED => {
            let r = *(l.0 as *const RECT);
            let flags = SWP_NOZORDER | SWP_NOACTIVATE;
            let _ = SetWindowPos(window, None, r.left, r.top, r.right - r.left, r.bottom - r.top, flags);
            place_all(window);
        }
        WM_SIZE => place_all(window),
        WM_MOVE => {
            for controller in with(|s| controllers(s)) {
                let _ = controller.NotifyParentWindowPositionChanged();
            }
        }
        WM_SETTINGCHANGE | WM_SYSCOLORCHANGE | WM_THEMECHANGED => {
            let palette = Palette::current();
            with(|s| s.palette = palette);
            redraw(window);
            return usual();
        }
        WM_ERASEBKGND => return LRESULT(1), // everything is drawn in WM_PAINT
        WM_PAINT => {
            let focused = chrome_has_focus(window);
            let scene = with(|s| paint::Scene {
                layout: s.layout.clone(),
                palette: s.palette,
                names: s.views.iter().map(|v| v.page.name.clone()).collect(),
                selected: s.focus.selected,
                focus: (focused && !s.focus.in_page).then_some(s.focus.at),
                hover: s.hover,
                origin: s.origin.clone(),
                notice: s.notice(),
                status: s.status.clone(),
                alert: s.alert,
            });
            paint::paint(window, &scene);
        }
        WM_TIMER if w.0 == EXIT_LIMIT => PostQuitMessage(0),
        WM_TIMER if w.0 == SPEECH_PAUSE => {
            if with(|s| s.pace.pause_ended()) {
                speak(window);
            } else {
                let _ = KillTimer(Some(window), SPEECH_PAUSE);
            }
        }
        WM_TIMER if w.0 == LOAD_LIMIT => {
            let _ = KillTimer(Some(window), LOAD_LIMIT);
            fail_benchmark();
        }
        WM_CLOSE => {
            // Gone at once; the browser is then given ten seconds to exit before its data is removed.
            let (first, controllers, started) = with(|s| {
                let first = !std::mem::replace(&mut s.closing, true);
                let controllers: Vec<_> = s.views.iter_mut().filter_map(|v| v.controller.take()).collect();
                (first, controllers, s.env.is_some() && !s.exited)
            });
            if first {
                let _ = ShowWindow(window, SW_HIDE);
                let _ = KillTimer(Some(window), SPEECH_PAUSE);
                let _ = KillTimer(Some(window), LOAD_LIMIT);
                SetTimer(Some(window), EXIT_LIMIT, if started { 10_000 } else { 1_000 }, None);
                for controller in controllers {
                    let _ = controller.Close();
                }
            }
        }
        _ => return usual(),
    }
    LRESULT(0)
}

/// Asked for when the first page is on its way: the other pages the benchmark wants, as Edge opens the
/// pages it is given. They stay hidden, because only the selected tab may be on screen.
pub fn begin_benchmark(window: HWND) {
    mark("ready");
    unsafe { SetTimer(Some(window), LOAD_LIMIT, 120_000, None) };
    for tab in 1..with(|s| s.scenario.load) {
        engine::start_tab(window, tab);
    }
}

pub fn wide(text: &str) -> HSTRING {
    HSTRING::from(text)
}
