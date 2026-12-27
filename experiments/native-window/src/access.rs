//! Screen-reader support: UI Automation fragment providers for the controls this window draws itself.
//!
//! Why not standard controls: they would bring names, roles and patterns for free, tabs included. But
//! Windows 11 offers its snap layouts only where this window itself reports a maximise button, which a
//! child control would cover. And with one window, one layout serves drawing, the mouse and the
//! rectangles here. That this is also the smaller way is a judgement: the other was not built.
//!
//! Objects here hold no data. They look at the window's state on each call, so a name or a state can
//! never be out of date. UseComThreading together with `Agile = false` keeps every call on the window's
//! own thread, where that state is. A call that comes too early or too late gets an error, not a crash.
#![allow(non_upper_case_globals)] // Windows' names for its constants, used in patterns

use crate::{
    chrome::{children, parent, sibling, Element, Hit},
    shell::{chrome_has_focus, focus_on, peek, post, State, PRESS},
};
use windows::{
    core::{implement, Error, IUnknown, Interface, Result, BOOL, BSTR, HRESULT},
    Win32::{
        Foundation::*,
        Graphics::Gdi::{ClientToScreen, ScreenToClient},
        System::{
            Com::SAFEARRAY,
            Ole::{SafeArrayCreateVector, SafeArrayPutElement},
            Variant::{VARIANT, VT_I4, VT_UNKNOWN},
        },
        UI::{Accessibility::*, WindowsAndMessaging::IsIconic},
    },
};

/// UI Automation reads this as "there is none", not as a failure.
fn none<T>() -> Result<T> {
    Err(Error::empty())
}

fn look<T>(f: impl FnOnce(&State) -> T) -> Result<T> {
    peek(f).ok_or_else(|| E_FAIL.into())
}

fn not_possible() -> Error {
    HRESULT(0x8013_1509_u32 as i32).into() // UIA_E_INVALIDOPERATION
}

fn options() -> ProviderOptions {
    ProviderOptions_ServerSideProvider | ProviderOptions_UseComThreading
}

/// The window itself. Windows supplies its name, role and rectangle.
#[implement(IRawElementProviderSimple, IRawElementProviderFragment, IRawElementProviderFragmentRoot, Agile = false)]
struct Root {
    window: HWND,
}

/// One control or line of text.
#[implement(
    IRawElementProviderSimple,
    IRawElementProviderFragment,
    IInvokeProvider,
    ISelectionProvider,
    ISelectionItemProvider,
    Agile = false
)]
struct Part {
    window: HWND,
    element: Element,
}

fn part(window: HWND, element: Element) -> Part {
    Part { window, element }
}

fn fragment(window: HWND, element: Option<Element>) -> Result<IRawElementProviderFragment> {
    element.map_or_else(none, |e| Ok(part(window, e).into()))
}

/// The answer to WM_GETOBJECT.
pub fn answer(window: HWND, w: WPARAM, l: LPARAM) -> LRESULT {
    let root: IRawElementProviderSimple = Root { window }.into();
    unsafe { UiaReturnRawElementProvider(window, w, l, &root) }
}

// ---- Events ----

fn listening() -> bool {
    unsafe { UiaClientsAreListening() }.as_bool()
}

fn raise(window: HWND, element: Element, event: UIA_EVENT_ID) {
    if listening() {
        let source: IRawElementProviderSimple = part(window, element).into();
        let _ = unsafe { UiaRaiseAutomationEvent(&source, event) };
    }
}

/// The control the model names now has the keyboard.
pub fn focused(window: HWND) {
    if let Some(Some(element)) = peek(|s| (!s.focus.in_page).then_some(s.focus.at)) {
        raise(window, element, UIA_AutomationFocusChangedEventId);
    }
}

pub fn selected(window: HWND, tab: usize) {
    raise(window, Element::Tab(tab), UIA_SelectionItem_ElementSelectedEventId);
}

pub fn renamed(window: HWND, element: Element, before: &str, after: &str) {
    if listening() {
        let source: IRawElementProviderSimple = part(window, element).into();
        let (before, after) = (VARIANT::from(before), VARIANT::from(after));
        let _ = unsafe { UiaRaiseAutomationPropertyChangedEvent(&source, UIA_NamePropertyId, &before, &after) };
    }
}

/// Speak the status line. The text is the window's own; nothing from a page reaches it.
pub fn announce(window: HWND, text: &str, alert: bool) {
    if listening() {
        let source: IRawElementProviderSimple = part(window, Element::Status).into();
        let kind = if alert { NotificationKind_ActionAborted } else { NotificationKind_Other };
        let _ = unsafe {
            UiaRaiseNotificationEvent(
                &source,
                kind,
                NotificationProcessing_MostRecent,
                &BSTR::from(text),
                &BSTR::from("ridge-status"),
            )
        };
    }
}

// ---- The window ----

impl IRawElementProviderSimple_Impl for Root_Impl {
    fn ProviderOptions(&self) -> Result<ProviderOptions> {
        Ok(options())
    }
    fn GetPatternProvider(&self, _: UIA_PATTERN_ID) -> Result<IUnknown> {
        none()
    }
    fn GetPropertyValue(&self, _: UIA_PROPERTY_ID) -> Result<VARIANT> {
        Ok(VARIANT::default())
    }
    fn HostRawElementProvider(&self) -> Result<IRawElementProviderSimple> {
        unsafe { UiaHostProviderFromHwnd(self.window) }
    }
}

impl IRawElementProviderFragment_Impl for Root_Impl {
    fn Navigate(&self, direction: NavigateDirection) -> Result<IRawElementProviderFragment> {
        let row = look(|s| children(None, s.views.len(), !s.notice().is_empty()))?;
        // The page is a window of its own. Windows adds it after these.
        fragment(self.window, match direction {
            NavigateDirection_FirstChild => row.first().copied(),
            NavigateDirection_LastChild => row.last().copied(),
            _ => None,
        })
    }
    fn GetRuntimeId(&self) -> Result<*mut SAFEARRAY> {
        Ok(std::ptr::null_mut()) // Windows makes the window's own
    }
    fn BoundingRectangle(&self) -> Result<UiaRect> {
        Ok(UiaRect::default())
    }
    fn GetEmbeddedFragmentRoots(&self) -> Result<*mut SAFEARRAY> {
        Ok(std::ptr::null_mut())
    }
    fn SetFocus(&self) -> Result<()> {
        Ok(())
    }
    fn FragmentRoot(&self) -> Result<IRawElementProviderFragmentRoot> {
        Ok(Root { window: self.window }.into())
    }
}

impl IRawElementProviderFragmentRoot_Impl for Root_Impl {
    fn ElementProviderFromPoint(&self, x: f64, y: f64) -> Result<IRawElementProviderFragment> {
        let mut p = POINT { x: x as i32, y: y as i32 };
        let _ = unsafe { ScreenToClient(self.window, &mut p) };
        let element = look(|s| match s.layout.hit(p.x, p.y, 0) {
            Hit::On(Element::Notice) if s.notice().is_empty() => None,
            Hit::On(element) => Some(element),
            Hit::Caption if s.layout.label.holds(p.x, p.y) => Some(Element::Label),
            _ => None,
        })?;
        fragment(self.window, element)
    }
    fn GetFocus(&self) -> Result<IRawElementProviderFragment> {
        let focused = chrome_has_focus(self.window);
        fragment(self.window, look(|s| (focused && !s.focus.in_page).then_some(s.focus.at))?)
    }
}

// ---- One control ----

impl IRawElementProviderSimple_Impl for Part_Impl {
    fn ProviderOptions(&self) -> Result<ProviderOptions> {
        Ok(options())
    }

    fn GetPatternProvider(&self, pattern: UIA_PATTERN_ID) -> Result<IUnknown> {
        let me = part(self.window, self.element);
        match (self.element, pattern) {
            (Element::Minimise | Element::Maximise | Element::Close, UIA_InvokePatternId) => {
                IInvokeProvider::from(me).cast()
            }
            (Element::Strip, UIA_SelectionPatternId) => ISelectionProvider::from(me).cast(),
            (Element::Tab(_), UIA_SelectionItemPatternId) => ISelectionItemProvider::from(me).cast(),
            _ => none(),
        }
    }

    fn GetPropertyValue(&self, property: UIA_PROPERTY_ID) -> Result<VARIANT> {
        let element = self.element;
        Ok(match property {
            UIA_ControlTypePropertyId => VARIANT::from(
                match element {
                    Element::Minimise | Element::Maximise | Element::Close => UIA_ButtonControlTypeId,
                    Element::Strip => UIA_TabControlTypeId,
                    Element::Tab(_) => UIA_TabItemControlTypeId,
                    Element::Label | Element::Origin | Element::Notice | Element::Status => UIA_TextControlTypeId,
                }
                .0,
            ),
            UIA_NamePropertyId => VARIANT::from(look(|s| s.name(element))?.as_str()),
            UIA_AutomationIdPropertyId => VARIANT::from(format!("{element:?}").as_str()),
            UIA_FrameworkIdPropertyId => VARIANT::from("Win32"),
            UIA_IsControlElementPropertyId | UIA_IsContentElementPropertyId | UIA_IsEnabledPropertyId => {
                VARIANT::from(true)
            }
            UIA_IsKeyboardFocusablePropertyId => VARIANT::from(element.takes_focus()),
            UIA_HasKeyboardFocusPropertyId => {
                let focused = chrome_has_focus(self.window);
                VARIANT::from(focused && look(|s| !s.focus.in_page && s.focus.at == element)?)
            }
            UIA_IsOffscreenPropertyId => VARIANT::from(unsafe { IsIconic(self.window) }.as_bool()),
            UIA_PositionInSetPropertyId | UIA_SizeOfSetPropertyId => {
                let Element::Tab(n) = element else { return Ok(VARIANT::default()) };
                let count = look(|s| s.views.len())?;
                VARIANT::from(if property == UIA_SizeOfSetPropertyId { count } else { n + 1 } as i32)
            }
            _ => VARIANT::default(), // Windows answers with its default
        })
    }

    fn HostRawElementProvider(&self) -> Result<IRawElementProviderSimple> {
        none()
    }
}

impl IRawElementProviderFragment_Impl for Part_Impl {
    fn Navigate(&self, direction: NavigateDirection) -> Result<IRawElementProviderFragment> {
        let (tabs, notice) = look(|s| (s.views.len(), !s.notice().is_empty()))?;
        let below = children(Some(self.element), tabs, notice);
        fragment(self.window, match direction {
            NavigateDirection_Parent => match parent(self.element) {
                Some(above) => Some(above),
                None => return Ok(Root { window: self.window }.into()),
            },
            NavigateDirection_NextSibling => sibling(self.element, true, tabs, notice),
            NavigateDirection_PreviousSibling => sibling(self.element, false, tabs, notice),
            NavigateDirection_FirstChild => below.first().copied(),
            NavigateDirection_LastChild => below.last().copied(),
            _ => None,
        })
    }

    fn GetRuntimeId(&self) -> Result<*mut SAFEARRAY> {
        let numbers = [UiaAppendRuntimeId as i32, self.element.id()];
        unsafe {
            let array = SafeArrayCreateVector(VT_I4, 0, 2);
            if array.is_null() {
                return Err(E_OUTOFMEMORY.into());
            }
            for (n, number) in numbers.iter().enumerate() {
                SafeArrayPutElement(array, &(n as i32), number as *const i32 as *const _)?;
            }
            Ok(array)
        }
    }

    fn BoundingRectangle(&self) -> Result<UiaRect> {
        let area = look(|s| s.layout.area(self.element))?;
        let mut corner = POINT { x: area.left, y: area.top };
        let _ = unsafe { ClientToScreen(self.window, &mut corner) };
        Ok(UiaRect {
            left: corner.x as f64,
            top: corner.y as f64,
            width: (area.right - area.left) as f64,
            height: (area.bottom - area.top) as f64,
        })
    }

    fn GetEmbeddedFragmentRoots(&self) -> Result<*mut SAFEARRAY> {
        Ok(std::ptr::null_mut())
    }

    fn SetFocus(&self) -> Result<()> {
        if !self.element.takes_focus() {
            return Err(not_possible());
        }
        look(|_| ())?;
        focus_on(self.window, self.element);
        Ok(())
    }

    fn FragmentRoot(&self) -> Result<IRawElementProviderFragmentRoot> {
        Ok(Root { window: self.window }.into())
    }
}

impl IInvokeProvider_Impl for Part_Impl {
    /// Asked for, not waited for: a press may close the window that is answering.
    fn Invoke(&self) -> Result<()> {
        post(self.window, PRESS, self.element.id() as usize, 0);
        Ok(())
    }
}

impl ISelectionItemProvider_Impl for Part_Impl {
    fn Select(&self) -> Result<()> {
        post(self.window, PRESS, self.element.id() as usize, 0);
        Ok(())
    }
    /// One tab is always selected, and only one.
    fn AddToSelection(&self) -> Result<()> {
        if self.IsSelected()?.as_bool() { Ok(()) } else { Err(not_possible()) }
    }
    fn RemoveFromSelection(&self) -> Result<()> {
        if self.IsSelected()?.as_bool() { Err(not_possible()) } else { Ok(()) }
    }
    fn IsSelected(&self) -> Result<BOOL> {
        look(|s| (self.element == Element::Tab(s.focus.selected)).into())
    }
    fn SelectionContainer(&self) -> Result<IRawElementProviderSimple> {
        Ok(part(self.window, Element::Strip).into())
    }
}

impl ISelectionProvider_Impl for Part_Impl {
    fn GetSelection(&self) -> Result<*mut SAFEARRAY> {
        let tab = look(|s| s.focus.selected)?;
        let chosen: IRawElementProviderSimple = part(self.window, Element::Tab(tab)).into();
        unsafe {
            let array = SafeArrayCreateVector(VT_UNKNOWN, 0, 1);
            if array.is_null() {
                return Err(E_OUTOFMEMORY.into());
            }
            // For an object the array takes the pointer itself, and its own reference to it.
            SafeArrayPutElement(array, &0, chosen.as_raw())?;
            Ok(array)
        }
    }
    fn CanSelectMultiple(&self) -> Result<BOOL> {
        Ok(false.into())
    }
    fn IsSelectionRequired(&self) -> Result<BOOL> {
        Ok(true.into())
    }
}
