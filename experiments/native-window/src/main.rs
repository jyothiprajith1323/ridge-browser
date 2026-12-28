//! Experiment, not part of Ridge: one page in WebView2 from a Rust window, to measure what WPF and
//! .NET cost at startup. It takes the arguments of Ridge.Shell.Bench and prints the same lines, so
//! scripts/bench.ps1 can time both from outside.
//!
//!   ridge-native-window <fixture folder> --tabs 1 --load 1
//!
//! It applies the same refusals as BrowserRules.cs and serves the page itself. It is still a lower
//! bound: a system title bar, plain text instead of controls, no screen-reader support, no session
//! lock or sweep, no runtime floor. None of that may be missing from a real replacement.
#![windows_subsystem = "windows"]
use std::{cell::RefCell, fs, io::Write, path::PathBuf};
use webview2_com::{Microsoft::Web::WebView2::Win32::*, *};
use windows::{
    core::{w, Interface, Result, BOOL, HSTRING, PCWSTR, PWSTR},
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
        UI::{HiDpi::*, Shell::SHCreateMemStream, WindowsAndMessaging::*},
    },
};

const HOST: &str = "https://tab1.ridge.invalid/";
const EXIT_LIMIT: usize = 1;

struct State {
    fixtures: PathBuf,
    env: Option<ICoreWebView2Environment>,
    controller: Option<ICoreWebView2Controller>,
    closing: bool,
    shown: bool,
}

thread_local!(static STATE: RefCell<Option<State>> = const { RefCell::new(None) });

fn with<T>(f: impl FnOnce(&mut State) -> T) -> T {
    STATE.with(|s| f(s.borrow_mut().as_mut().expect("state is set before the window exists")))
}

/// Milliseconds since the process was created, in the form bench.ps1 reads.
fn mark(name: &str) {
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

fn main() {
    let args: Vec<_> = std::env::args_os().skip(1).collect();
    let words: Vec<_> = args.iter().skip(1).map(|a| a.to_string_lossy().into_owned()).collect();
    let folder = args.first().map(|f| PathBuf::from(f).join("tab1"));
    let Some(fixtures) = folder.filter(|f| f.join("index.html").is_file()) else {
        mark("badarguments");
        std::process::exit(2);
    };
    if words != ["--tabs", "1", "--load", "1"] {
        mark("badarguments");
        std::process::exit(2);
    }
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
    if run(fixtures).is_err() {
        mark("failed");
        std::process::exit(13);
    }
}

fn run(fixtures: PathBuf) -> Result<()> {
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
    STATE.with(|s| {
        *s.borrow_mut() = Some(State {
            fixtures,

            env: None,
            controller: None,
            closing: false,
            shown: false,
        })
    });

    let window = unsafe {
        let module = GetModuleHandleW(None)?;
        let class = WNDCLASSW {
            lpfnWndProc: Some(window_proc),
            hInstance: module.into(),
            hCursor: LoadCursorW(None, IDC_ARROW)?,
            hbrBackground: CreateSolidBrush(COLORREF(0x0013_1111)),
            lpszClassName: w!("RidgeNativeWindow"),
            ..Default::default()
        };
        RegisterClassW(&class);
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
        start_engine(window, &data)?;
        let _ = ShowWindow(window, SW_SHOWNORMAL);
        let _ = UpdateWindow(window);
        window
    };
    let _ = window;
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

/// A failure inside a callback has no caller to go to.
fn give_up(window: HWND) {
    mark("failed");
    unsafe {
        let _ = PostMessageW(Some(window), WM_CLOSE, WPARAM(0), LPARAM(0));
    }
}

fn start_engine(window: HWND, data: &std::path::Path) -> Result<()> {
    let options = CoreWebView2EnvironmentOptions::default();
    unsafe {
        options.set_allow_single_sign_on_using_os_primary_account(false);
        options.set_are_browser_extensions_enabled(false);
        options.set_exclusive_user_data_folder_access(true);
        let options: ICoreWebView2EnvironmentOptions = options.into();
        CreateCoreWebView2EnvironmentWithOptions(
            PCWSTR::null(),
            &HSTRING::from(data),
            &options,
            &CreateCoreWebView2EnvironmentCompletedHandler::create(Box::new(move |code, env| {
                let made = code.and_then(|()| env.ok_or_else(|| E_POINTER.into()));
                if with(|s| s.closing) {
                    return Ok(());
                }
                match made.and_then(|env| start_page(window, env)) {
                    Ok(()) => Ok(()),
                    Err(error) => {
                        give_up(window);
                        Err(error)
                    }
                }
            })),
        )
    }
}

fn start_page(window: HWND, env: ICoreWebView2Environment) -> Result<()> {
    mark("engine");
    unsafe {
        let mut token = 0;
        env.cast::<ICoreWebView2Environment5>()?.add_BrowserProcessExited(
            &BrowserProcessExitedEventHandler::create(Box::new(|_, _| {
                PostQuitMessage(0);
                Ok(())
            })),
            &mut token,
        )?;
        with(|s| s.env = Some(env.clone()));
        let answering = env.clone();
        env.CreateCoreWebView2Controller(
            window,
            &CreateCoreWebView2ControllerCompletedHandler::create(Box::new(move |code, made| {
                let made = code.and_then(|()| made.ok_or_else(|| E_POINTER.into()));
                let result = made.and_then(|controller| {
                    if with(|s| s.closing) {
                        return controller.Close();
                    }
                    mark("controller0");
                    with(|s| s.controller = Some(controller.clone()));
                    place(window, &controller)?;
                    // Hidden until the page has loaded, as in the application.
                    controller.SetIsVisible(false)?;
                    let view = controller.CoreWebView2()?;
                    refuse_everything(&view)?;
                    serve(&view, answering)?;
                    watch(&view, window)?;
                    view.Navigate(&HSTRING::from(format!("{HOST}index.html")))?;
                    mark("ready");
                    Ok(())
                });
                if result.is_err() {
                    give_up(window);
                }
                result
            })),
        )
    }
}

/// The page's cell: the same margins as the application's.
fn place(window: HWND, controller: &ICoreWebView2Controller) -> Result<()> {
    unsafe {
        let mut area = RECT::default();
        GetClientRect(window, &mut area)?;
        controller.SetBounds(RECT {
            left: 16,
            top: 88,
            right: (area.right - 16).max(17),
            bottom: (area.bottom - 32).max(89),
        })
    }
}

fn refuse_everything(view: &ICoreWebView2) -> Result<()> {
    unsafe {
        let s = view.Settings()?;
        s.SetAreDefaultScriptDialogsEnabled(false)?;
        s.SetAreDevToolsEnabled(false)?;
        s.SetAreDefaultContextMenusEnabled(false)?;
        s.SetAreHostObjectsAllowed(false)?;
        s.SetIsWebMessageEnabled(false)?;
        s.SetIsStatusBarEnabled(false)?;
        s.SetIsBuiltInErrorPageEnabled(false)?;
        s.cast::<ICoreWebView2Settings3>()?.SetAreBrowserAcceleratorKeysEnabled(false)?;
        let autofill = s.cast::<ICoreWebView2Settings4>()?;
        autofill.SetIsPasswordAutosaveEnabled(false)?;
        autofill.SetIsGeneralAutofillEnabled(false)?;
        s.cast::<ICoreWebView2Settings6>()?.SetIsSwipeNavigationEnabled(false)?;
        // SmartScreen (IsReputationCheckingRequired) stays at its default, which is on.

        let mut token = 0;
        view.add_NavigationStarting(
            &NavigationStartingEventHandler::create(Box::new(|_, e| {
                let Some(e) = e else { return Ok(()) };
                let mut uri = PWSTR::null();
                e.Uri(&mut uri)?;
                e.SetCancel(take_pwstr(uri) != format!("{HOST}index.html"))
            })),
            &mut token,
        )?;
        view.add_FrameNavigationStarting(
            &NavigationStartingEventHandler::create(Box::new(|_, e| e.map_or(Ok(()), |e| e.SetCancel(true)))),
            &mut token,
        )?;
        view.add_NewWindowRequested(
            &NewWindowRequestedEventHandler::create(Box::new(|_, e| e.map_or(Ok(()), |e| e.SetHandled(true)))),
            &mut token,
        )?;
        view.add_PermissionRequested(
            &PermissionRequestedEventHandler::create(Box::new(|_, e| {
                e.map_or(Ok(()), |e| e.SetState(COREWEBVIEW2_PERMISSION_STATE_DENY))
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_4>()?.add_DownloadStarting(
            &DownloadStartingEventHandler::create(Box::new(|_, e| e.map_or(Ok(()), |e| e.SetCancel(true)))),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_5>()?.add_ClientCertificateRequested(
            &ClientCertificateRequestedEventHandler::create(Box::new(|_, e| {
                let Some(e) = e else { return Ok(()) };
                e.SetCancel(true)?;
                e.SetHandled(true)
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_10>()?.add_BasicAuthenticationRequested(
            &BasicAuthenticationRequestedEventHandler::create(Box::new(|_, e| {
                e.map_or(Ok(()), |e| e.SetCancel(true))
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_14>()?.add_ServerCertificateErrorDetected(
            &ServerCertificateErrorDetectedEventHandler::create(Box::new(|_, e| {
                e.map_or(Ok(()), |e| e.SetAction(COREWEBVIEW2_SERVER_CERTIFICATE_ERROR_ACTION_CANCEL))
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_18>()?.add_LaunchingExternalUriScheme(
            &LaunchingExternalUriSchemeEventHandler::create(Box::new(|_, e| {
                e.map_or(Ok(()), |e| e.SetCancel(true))
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_25>()?.add_SaveAsUIShowing(
            &SaveAsUIShowingEventHandler::create(Box::new(|_, e| e.map_or(Ok(()), |e| e.SetCancel(true)))),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_27>()?.add_ScreenCaptureStarting(
            &ScreenCaptureStartingEventHandler::create(Box::new(|_, e| e.map_or(Ok(()), |e| e.SetCancel(true)))),
            &mut token,
        )?;
    }
    Ok(())
}

/// Every request is answered here: the page and its style sheet from disk, anything else with 403.
fn serve(view: &ICoreWebView2, env: ICoreWebView2Environment) -> Result<()> {
    unsafe {
        view.cast::<ICoreWebView2_22>()?.AddWebResourceRequestedFilterWithRequestSourceKinds(
            w!("*"),
            COREWEBVIEW2_WEB_RESOURCE_CONTEXT_ALL,
            COREWEBVIEW2_WEB_RESOURCE_REQUEST_SOURCE_KINDS_ALL,
        )?;
        let mut token = 0;
        view.add_WebResourceRequested(
            &WebResourceRequestedEventHandler::create(Box::new(move |_, e| {
                let Some(e) = e else { return Ok(()) };
                let mut uri = PWSTR::null();
                e.Request()?.Uri(&mut uri)?;
                let uri = take_pwstr(uri);
                let file = match uri.strip_prefix(HOST) {
                    Some("index.html") => Some(("index.html", "text/html")),
                    Some("style.css") => Some(("style.css", "text/css")),
                    _ => None,
                };
                let bytes = file.and_then(|(name, _)| fs::read(with(|s| s.fixtures.join(name))).ok());
                let answer = match (file, bytes) {
                    (Some((_, kind)), Some(bytes)) => env.CreateWebResourceResponse(
                        SHCreateMemStream(Some(&bytes)).as_ref(),
                        200,
                        w!("OK"),
                        &HSTRING::from(format!(
                            "Content-Type: {kind}; charset=utf-8\r\nCache-Control: no-store\r\n\
                             X-Content-Type-Options: nosniff\r\nContent-Security-Policy: connect-src 'none'"
                        )),
                    )?,
                    _ => env.CreateWebResourceResponse(None, 403, w!("Blocked"), w!(""))?,
                };
                e.SetResponse(&answer)
            })),
            &mut token,
        )
    }
}

fn watch(view: &ICoreWebView2, window: HWND) -> Result<()> {
    unsafe {
        let mut token = 0;
        view.add_NavigationCompleted(
            &NavigationCompletedEventHandler::create(Box::new(move |view, e| {
                let (Some(view), Some(e)) = (view, e) else { return Ok(()) };
                let (mut good, mut source) = (BOOL(0), PWSTR::null());
                e.IsSuccess(&mut good)?;
                view.Source(&mut source)?;
                if !good.as_bool() || take_pwstr(source) != format!("{HOST}index.html") {
                    give_up(window);
                    return Ok(());
                }
                if let Some(controller) = with(|s| {
                    s.shown = true;
                    s.controller.clone()
                }) {
                    controller.SetIsVisible(true)?;
                }
                let _ = InvalidateRect(Some(window), None, true);
                mark("allloaded");
                mark("done");
                Ok(())
            })),
            &mut token,
        )?;
        view.add_ProcessFailed(
            &ProcessFailedEventHandler::create(Box::new(move |_, _| {
                give_up(window);
                Ok(())
            })),
            &mut token,
        )
    }
}

fn paint(window: HWND, shown: bool) {
    unsafe {
        let mut job = PAINTSTRUCT::default();
        let dc = BeginPaint(window, &mut job);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, COLORREF(0x00F5_F5F5));
        let font = CreateFontW(
            -14, 0, 0, 0, 400, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
            CLEARTYPE_QUALITY, 0, w!("Segoe UI"),
        );
        let before = SelectObject(dc, font.into());
        let line = |y: i32, text: &str| {
            let _ = TextOutW(dc, 20, y, &text.encode_utf16().collect::<Vec<_>>());
        };
        line(14, "Tab 1");
        line(52, if shown { "LOCAL FIXTURE · tab1.ridge.invalid" } else { "BLOCKED" });
        SelectObject(dc, before);
        let _ = DeleteObject(font.into());
        let _ = EndPaint(window, &job);
    }
}

unsafe extern "system" fn window_proc(window: HWND, message: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    match message {
        WM_PAINT => paint(window, with(|s| s.shown)),
        WM_SIZE => {
            if let Some(controller) = with(|s| s.controller.clone()) {
                let _ = place(window, &controller);
            }
        }
        WM_CLOSE => {
            // Gone at once; the browser is then given ten seconds to exit before its data is removed.
            let (first, controller, started) = with(|s| {
                let first = !std::mem::replace(&mut s.closing, true);
                (first, s.controller.take(), s.env.is_some())
            });
            if first {
                let _ = ShowWindow(window, SW_HIDE);
                SetTimer(Some(window), EXIT_LIMIT, if started { 10_000 } else { 1_000 }, None);
                if let Some(controller) = controller {
                    let _ = controller.Close();
                }
            }
        }
        WM_TIMER if w.0 == EXIT_LIMIT => PostQuitMessage(0),
        _ => return DefWindowProcW(window, message, w, l),
    }
    LRESULT(0)
}
