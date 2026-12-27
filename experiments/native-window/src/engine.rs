//! WebView2: one environment, one view for each tab on its first use, and every refusal of
//! BrowserRules.cs. A view gets all its rules before it is given an address.
//!
//! Each handler refuses first and tells the person afterwards. An event that cannot be read is refused.
use crate::{
    chrome::Area,
    policy::{self, Denied},
    shell::{self, deny, mark, post, stop_everything, update, wide, with},
};
use std::fs;
use webview2_com::{Microsoft::Web::WebView2::Win32::*, *};
use windows::{
    core::{w, Interface, Result, BOOL, HSTRING, PCWSTR, PWSTR},
    Win32::{
        Foundation::*,
        UI::{Input::KeyboardAndMouse::*, Shell::SHCreateMemStream, WindowsAndMessaging::*},
    },
};

const NOT_STARTED: &str = "The browser engine could not start. Close Ridge.";

pub fn start(window: HWND, data: &std::path::Path) -> Result<()> {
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
                let checked = made.and_then(|env| check(window, env));
                if checked.is_err() {
                    stop_everything(window, NOT_STARTED);
                }
                checked
            })),
        )
    }
}

fn check(window: HWND, env: ICoreWebView2Environment) -> Result<()> {
    mark("engine");
    unsafe {
        let mut version = PWSTR::null();
        env.BrowserVersionString(&mut version)?;
        let version = take_pwstr(version);
        if !policy::runtime_accepted(&version) {
            return Err(E_ABORT.into());
        }
        let mut token = 0;
        env.cast::<ICoreWebView2Environment5>()?.add_BrowserProcessExited(
            &BrowserProcessExitedEventHandler::create(Box::new(|_, _| {
                // While the window is open, ProcessFailed says what happened and the window stays.
                let closing = with(|s| {
                    s.exited = true;
                    s.closing
                });
                if closing {
                    PostQuitMessage(0);
                }
                Ok(())
            })),
            &mut token,
        )?;
        // Set only after the checks, because selecting a tab starts it as soon as this is there.
        with(|s| s.env = Some(env));
        shell::show(window, format!("WebView2 Runtime {version}. Temporary data is removed on close."), false);
    }
    start_tab(window, with(|s| s.focus.selected));
    Ok(())
}

/// Start a tab's engine and load its page, once. Before the engine is ready nothing starts here; the
/// selected tab starts then.
pub fn start_tab(window: HWND, tab: usize) {
    let env = with(|s| {
        if s.closing || s.stopped || s.views[tab].started {
            return None;
        }
        let env = s.env.clone()?;
        s.views[tab].started = true;
        Some(env)
    });
    let Some(env) = env else { return };
    let answering = env.clone();
    let asked = unsafe {
        env.CreateCoreWebView2Controller(
            window,
            &CreateCoreWebView2ControllerCompletedHandler::create(Box::new(move |code, made| {
                let made = code.and_then(|()| made.ok_or_else(|| E_POINTER.into()));
                let result = made.and_then(|controller| begin(window, tab, controller, answering));
                if result.is_err() {
                    start_failed(window, tab);
                }
                result
            })),
        )
    };
    if asked.is_err() {
        start_failed(window, tab);
    }
}

fn begin(
    window: HWND,
    tab: usize,
    controller: ICoreWebView2Controller,
    env: ICoreWebView2Environment,
) -> Result<()> {
    unsafe {
        if with(|s| s.closing || s.stopped) {
            return controller.Close();
        }
        mark(&format!("controller{tab}"));
        // Kept at once, so that closing the window also closes a view that is still being set up.
        let page = with(|s| {
            s.views[tab].controller = Some(controller.clone());
            s.layout.page
        });
        // Hidden until the page has loaded, as in the application.
        controller.SetIsVisible(false)?;
        place(&controller, page)?;
        controller
            .cast::<ICoreWebView2Controller2>()?
            .SetDefaultBackgroundColor(COREWEBVIEW2_COLOR { A: 255, R: 0x11, G: 0x11, B: 0x13 })?;
        controller.cast::<ICoreWebView2Controller4>()?.SetAllowExternalDrop(false)?;
        let view = controller.CoreWebView2()?;
        refuse_everything(&view, window, tab)?;
        serve(&view, window, tab, env)?;
        watch(&view, window, tab)?;
        keyboard(&controller, window, tab)?;
        let address = with(|s| {
            s.views[tab].ruled = true;
            s.views[tab].page.address.clone()
        });
        view.Navigate(&wide(&address))?;
        if !with(|s| std::mem::replace(&mut s.ready, true)) {
            shell::begin_benchmark(window);
        }
        Ok(())
    }
}

/// Missing rules, or a first tab that cannot start, stop everything. Otherwise only this tab stops.
fn start_failed(window: HWND, tab: usize) {
    let (closing, controller, all, name) = with(|s| {
        let view = &mut s.views[tab];
        let half_made = view.controller.is_some() && !view.ruled;
        view.gate.fail();
        (s.closing, view.controller.take(), half_made || !s.ready, view.page.name.clone())
    });
    if let Some(controller) = controller {
        let _ = unsafe { controller.Close() };
    }
    if closing {
        return;
    }
    if all {
        stop_everything(window, NOT_STARTED);
    } else {
        shell::fail_benchmark();
        update(window);
        shell::say(window, format!("{name} could not start. Close and start Ridge again."), true);
    }
}

pub fn place(controller: &ICoreWebView2Controller, page: Area) -> Result<()> {
    unsafe {
        controller.SetBounds(RECT { left: page.left, top: page.top, right: page.right, bottom: page.bottom })
    }
}

/// Keys the window takes from the page, and Tab leaving the page at either end.
fn keyboard(controller: &ICoreWebView2Controller, window: HWND, tab: usize) -> Result<()> {
    unsafe {
        let mut token = 0;
        controller.add_AcceleratorKeyPressed(
            &AcceleratorKeyPressedEventHandler::create(Box::new(move |_, e| {
                let Some(e) = e else { return Ok(()) };
                let (mut kind, mut code) = (COREWEBVIEW2_KEY_EVENT_KIND::default(), 0);
                e.KeyEventKind(&mut kind)?;
                e.VirtualKey(&mut code)?;
                let (ctrl, shift) = (shell::down(VK_CONTROL), shell::down(VK_SHIFT));
                if kind == COREWEBVIEW2_KEY_EVENT_KIND_SYSTEM_KEY_DOWN && code == VK_F4.0 as u32 {
                    e.SetHandled(true)?;
                    post(window, WM_CLOSE, 0, 0); // Alt+F4
                } else if kind == COREWEBVIEW2_KEY_EVENT_KIND_KEY_DOWN
                    && shell::key(code).is_some_and(|key| key.leaves_page(ctrl))
                {
                    e.SetHandled(true)?;
                    post(window, shell::PAGE_KEY, code as usize, ctrl as isize | (shift as isize) << 1);
                }
                Ok(())
            })),
            &mut token,
        )?;
        controller.add_MoveFocusRequested(
            &MoveFocusRequestedEventHandler::create(Box::new(move |_, e| {
                let Some(e) = e else { return Ok(()) };
                let mut reason = COREWEBVIEW2_MOVE_FOCUS_REASON::default();
                e.Reason(&mut reason)?;
                e.SetHandled(true)?;
                let forward = reason != COREWEBVIEW2_MOVE_FOCUS_REASON_PREVIOUS;
                post(window, shell::PAGE_LEFT, forward as usize, 0);
                Ok(())
            })),
            &mut token,
        )?;
        controller.add_GotFocus(
            &FocusChangedEventHandler::create(Box::new(move |_, _| {
                // The news can be late: our own controls may have the keyboard back already.
                if !shell::chrome_has_focus(window) {
                    with(|s| s.focus.in_page |= s.focus.selected == tab);
                }
                shell::redraw(window);
                Ok(())
            })),
            &mut token,
        )
    }
}

fn refuse_everything(view: &ICoreWebView2, window: HWND, tab: usize) -> Result<()> {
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
            &NavigationStartingEventHandler::create(Box::new(move |_, e| {
                let Some(e) = e else { return Ok(()) };
                let (mut uri, mut id) = (PWSTR::null(), 0);
                let read = e.Uri(&mut uri).and_then(|()| e.NavigationId(&mut id));
                let uri = take_pwstr(uri);
                let allowed = read.is_ok()
                    && with(|s| {
                        let view = &mut s.views[tab];
                        view.gate.starting(&view.page, id, &uri)
                    });
                if !allowed {
                    e.SetCancel(true)?;
                    with(|s| s.views[tab].refused.refused(&uri));
                    deny(window, tab, Denied::Navigation);
                }
                update(window);
                Ok(())
            })),
            &mut token,
        )?;
        // The fixtures have no frames, so no frame may go anywhere.
        view.add_FrameNavigationStarting(
            &NavigationStartingEventHandler::create(Box::new(move |_, e| {
                e.map_or(Ok(()), |e| e.SetCancel(true))?;
                deny(window, tab, Denied::FrameNavigation);
                Ok(())
            })),
            &mut token,
        )?;
        view.add_NewWindowRequested(
            &NewWindowRequestedEventHandler::create(Box::new(move |_, e| {
                e.map_or(Ok(()), |e| e.SetHandled(true))?;
                deny(window, tab, Denied::Popup);
                Ok(())
            })),
            &mut token,
        )?;
        view.add_PermissionRequested(
            &PermissionRequestedEventHandler::create(Box::new(move |_, e| {
                if let Some(e) = e {
                    e.SetState(COREWEBVIEW2_PERMISSION_STATE_DENY)?;
                    e.cast::<ICoreWebView2PermissionRequestedEventArgs3>()?.SetSavesInProfile(false)?;
                    e.cast::<ICoreWebView2PermissionRequestedEventArgs2>()?.SetHandled(true)?;
                }
                deny(window, tab, Denied::Permission);
                Ok(())
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_4>()?.add_DownloadStarting(
            &DownloadStartingEventHandler::create(Box::new(move |_, e| {
                if let Some(e) = e {
                    e.SetCancel(true)?;
                    e.SetHandled(true)?;
                }
                deny(window, tab, Denied::Download);
                Ok(())
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_5>()?.add_ClientCertificateRequested(
            &ClientCertificateRequestedEventHandler::create(Box::new(move |_, e| {
                if let Some(e) = e {
                    e.SetCancel(true)?;
                    e.SetHandled(true)?;
                }
                deny(window, tab, Denied::ClientCertificate);
                Ok(())
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_10>()?.add_BasicAuthenticationRequested(
            &BasicAuthenticationRequestedEventHandler::create(Box::new(move |_, e| {
                e.map_or(Ok(()), |e| e.SetCancel(true))?;
                deny(window, tab, Denied::BasicAuthentication);
                Ok(())
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_14>()?.add_ServerCertificateErrorDetected(
            &ServerCertificateErrorDetectedEventHandler::create(Box::new(move |_, e| {
                e.map_or(Ok(()), |e| e.SetAction(COREWEBVIEW2_SERVER_CERTIFICATE_ERROR_ACTION_CANCEL))?;
                deny(window, tab, Denied::Certificate);
                Ok(())
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_18>()?.add_LaunchingExternalUriScheme(
            &LaunchingExternalUriSchemeEventHandler::create(Box::new(move |_, e| {
                e.map_or(Ok(()), |e| e.SetCancel(true))?;
                deny(window, tab, Denied::ExternalScheme);
                Ok(())
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_25>()?.add_SaveAsUIShowing(
            &SaveAsUIShowingEventHandler::create(Box::new(move |_, e| {
                e.map_or(Ok(()), |e| e.SetCancel(true))?;
                deny(window, tab, Denied::SaveAs);
                Ok(())
            })),
            &mut token,
        )?;
        view.cast::<ICoreWebView2_27>()?.add_ScreenCaptureStarting(
            &ScreenCaptureStartingEventHandler::create(Box::new(move |_, e| {
                if let Some(e) = e {
                    e.SetCancel(true)?;
                    e.SetHandled(true)?;
                }
                deny(window, tab, Denied::ScreenCapture);
                Ok(())
            })),
            &mut token,
        )?;
        // With default dialogs off, not accepting the dialog dismisses it.
        view.add_ScriptDialogOpening(
            &ScriptDialogOpeningEventHandler::create(Box::new(move |_, _| {
                deny(window, tab, Denied::ScriptDialog);
                Ok(())
            })),
            &mut token,
        )?;
        // The window is never resized for a page, so the origin line cannot be covered.
        view.add_ContainsFullScreenElementChanged(
            &ContainsFullScreenElementChangedEventHandler::create(Box::new(move |view, _| {
                let mut full = BOOL(0);
                view.map_or(Ok(()), |v| v.ContainsFullScreenElement(&mut full))?;
                if full.as_bool() {
                    deny(window, tab, Denied::Fullscreen);
                }
                Ok(())
            })),
            &mut token,
        )?;
        // Unlike the WPF control, a plain controller does nothing by itself when a page asks to close.
        view.add_WindowCloseRequested(
            &WindowCloseRequestedEventHandler::create(Box::new(move |_, _| {
                deny(window, tab, Denied::WindowClose);
                Ok(())
            })),
            &mut token,
        )
    }
}

/// Every request is answered here: the tab's page and its style sheet from disk, anything else with 403.
fn serve(view: &ICoreWebView2, window: HWND, tab: usize, env: ICoreWebView2Environment) -> Result<()> {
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
                // An address that cannot be read stays empty, which is refused below.
                let _ = e.Request().and_then(|request| request.Uri(&mut uri));
                let uri = take_pwstr(uri);
                let (file, folder) = with(|s| {
                    (s.views[tab].page.file(&uri), s.fixtures.join(format!("tab{}", tab + 1)))
                });
                let bytes = file.and_then(|(name, _)| fs::read(folder.join(name)).ok());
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
                e.SetResponse(&answer)?;
                if file.is_none() && !with(|s| s.views[tab].refused.is_own_request(&uri)) {
                    deny(window, tab, Denied::Resource);
                }
                Ok(())
            })),
            &mut token,
        )
    }
}

/// The gate opens and closes only here and in NavigationStarting, from the view's own reports.
fn watch(view: &ICoreWebView2, window: HWND, tab: usize) -> Result<()> {
    unsafe {
        let mut token = 0;
        view.add_NavigationCompleted(
            &NavigationCompletedEventHandler::create(Box::new(move |view, e| {
                let (Some(view), Some(e)) = (view, e) else { return Ok(()) };
                let (mut good, mut id) = (BOOL(0), 0);
                e.IsSuccess(&mut good)?;
                e.NavigationId(&mut id)?;
                let source = source(&view);
                with(|s| {
                    let view = &mut s.views[tab];
                    view.gate.completed(&view.page, id, good.as_bool(), &source);
                });
                update(window);
                Ok(())
            })),
            &mut token,
        )?;
        view.add_SourceChanged(
            &SourceChangedEventHandler::create(Box::new(move |view, _| {
                let source = view.map(|v| source(&v)).unwrap_or_default();
                with(|s| {
                    let view = &mut s.views[tab];
                    view.gate.source_changed(&view.page, &source);
                });
                update(window);
                Ok(())
            })),
            &mut token,
        )?;
        view.add_ProcessFailed(
            &ProcessFailedEventHandler::create(Box::new(move |_, e| {
                // A failure that cannot be read counts as the worst one.
                let mut kind = COREWEBVIEW2_PROCESS_FAILED_KIND_BROWSER_PROCESS_EXITED;
                if let Some(e) = e {
                    let _ = e.ProcessFailedKind(&mut kind);
                }
                failed(window, tab, kind);
                Ok(())
            })),
            &mut token,
        )
    }
}

/// An address that cannot be read is empty, which no gate accepts.
fn source(view: &ICoreWebView2) -> String {
    let mut source = PWSTR::null();
    let _ = unsafe { view.Source(&mut source) };
    take_pwstr(source)
}

fn failed(window: HWND, tab: usize, kind: COREWEBVIEW2_PROCESS_FAILED_KIND) {
    // Nothing is reloaded. The person restarts the program.
    const STOPPED: &str = "Part of the browser engine stopped. Close and start Ridge again.";
    if with(|s| s.closing) {
        return;
    }
    if kind == COREWEBVIEW2_PROCESS_FAILED_KIND_BROWSER_PROCESS_EXITED {
        return stop_everything(window, STOPPED);
    }
    if kind == COREWEBVIEW2_PROCESS_FAILED_KIND_RENDER_PROCESS_EXITED
        || kind == COREWEBVIEW2_PROCESS_FAILED_KIND_RENDER_PROCESS_UNRESPONSIVE
        || kind == COREWEBVIEW2_PROCESS_FAILED_KIND_FRAME_RENDER_PROCESS_EXITED
    {
        with(|s| s.views[tab].gate.fail());
        shell::fail_benchmark();
        update(window);
    }
    shell::say(window, STOPPED.into(), true);
}
