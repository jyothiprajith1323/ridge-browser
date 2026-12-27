//! The rules, without Windows: what a tab may open and load, when its page may be on screen, and what
//! the window says about a refusal. They follow Ridge.Shell.Policy, and the tests here follow its tests.

pub const MOST_TABS: usize = 20;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Scenario {
    pub tabs: usize,
    pub load: usize,
}

/// `--tabs N --load N` and nothing else. None when anything is unknown, missing or out of range.
pub fn scenario(words: &[String]) -> Option<Scenario> {
    let [a, tabs, b, load] = words else { return None };
    if a != "--tabs" || b != "--load" {
        return None;
    }
    let (tabs, load) = (tabs.parse().ok()?, load.parse().ok()?);
    ((1..=MOST_TABS).contains(&tabs) && (1..=tabs).contains(&load)).then_some(Scenario { tabs, load })
}

/// The oldest runtime accepted, as in RuntimeFloor.cs. Preview versions append a word and are refused.
pub fn runtime_accepted(version: &str) -> bool {
    let parts: Vec<_> = version.split('.').map(str::parse::<u32>).collect();
    (2..=4).contains(&parts.len()) && parts.iter().all(Result::is_ok) && matches!(parts[0], Ok(157..))
}

/// One tab: a reserved host, its page and its style sheet. `.invalid` never resolves.
#[derive(Clone, Debug)]
pub struct Page {
    pub name: String,
    pub host: String,
    pub address: String,
}

impl Page {
    pub fn new(tab: usize) -> Self {
        let host = format!("tab{}.ridge.invalid", tab + 1);
        Page { name: format!("Tab {}", tab + 1), address: format!("https://{host}/index.html"), host }
    }

    /// Compared as whole strings, so nothing that merely parses alike gets through.
    pub fn may_navigate(&self, uri: &str) -> bool {
        uri == self.address
    }

    /// The fixed file name and type that answer this request. None is answered with 403.
    pub fn file(&self, uri: &str) -> Option<(&'static str, &'static str)> {
        match uri.strip_prefix("https://")?.strip_prefix(self.host.as_str())? {
            "/index.html" => Some(("index.html", "text/html")),
            "/style.css" => Some(("style.css", "text/css")),
            _ => None,
        }
    }
}

/// Whether a tab's content may be on screen: only while its last allowed navigation has completed
/// successfully and the view's own source is still the tab's page.
#[derive(Debug, Default)]
pub struct Gate {
    pending: Option<u64>,
    failed: bool,
    settled: bool,
    visible: bool,
}

impl Gate {
    pub fn visible(&self) -> bool {
        self.visible
    }

    /// Whether to let the navigation proceed. A refused one leaves the page as it is.
    pub fn starting(&mut self, page: &Page, navigation: u64, uri: &str) -> bool {
        if self.failed || !page.may_navigate(uri) {
            return false;
        }
        self.pending = Some(navigation);
        self.visible = false;
        true
    }

    pub fn completed(&mut self, page: &Page, navigation: u64, success: bool, source: &str) {
        if self.pending != Some(navigation) {
            return; // cancelled or stale
        }
        self.pending = None;
        self.settled = true;
        self.visible = !self.failed && success && page.may_navigate(source);
    }

    pub fn source_changed(&mut self, page: &Page, source: &str) {
        if !page.may_navigate(source) {
            self.visible = false;
        }
    }

    /// A process failed. The tab stays hidden until the program restarts.
    pub fn fail(&mut self) {
        *self = Gate { failed: true, settled: self.settled, ..Gate::default() };
    }

    /// The origin line. The gate opens only for the view's own source, so no page content reaches it.
    pub fn origin(&self, page: &Page) -> String {
        if self.visible { format!("LOCAL FIXTURE · {}", page.host) } else { "BLOCKED".into() }
    }

    /// What stands where the page would be while it is hidden.
    pub fn notice(&self) -> &'static str {
        if self.visible {
            ""
        } else if self.failed {
            "This page stopped. Close Ridge and start it again."
        } else if self.pending.is_some() || !self.settled {
            "Loading a local page…"
        } else {
            "This page is blocked, so it is not shown."
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Denied {
    Navigation,
    FrameNavigation,
    Resource,
    Popup,
    Permission,
    Certificate,
    ExternalScheme,
    Download,
    BasicAuthentication,
    ClientCertificate,
    ScriptDialog,
    Fullscreen,
    ScreenCapture,
    SaveAs,
    WindowClose,
}

/// The status line for a refusal. Fixed text only: never an address or words from the page.
pub fn describe(tab: &str, kind: Denied) -> String {
    let what = match kind {
        Denied::Navigation => "a link or page outside this tab.",
        Denied::FrameNavigation => "a page inside the page.",
        Denied::Resource => "a file from outside this tab.",
        Denied::Popup => "a new window.",
        Denied::Permission => "a request for a permission, such as location or camera.",
        Denied::Certificate => "a site whose certificate is not valid.",
        Denied::ExternalScheme => "opening another app.",
        Denied::Download => "a download.",
        Denied::BasicAuthentication => "a request for a user name and password.",
        Denied::ClientCertificate => "a request for one of your certificates.",
        Denied::ScriptDialog => "a pop-up message.",
        Denied::Fullscreen => "covering the whole screen.",
        Denied::ScreenCapture => "a request to record the screen.",
        Denied::SaveAs => "saving the page.",
        Denied::WindowClose => "the page closing this window.",
    };
    format!("Blocked in {tab}: {what}")
}

/// The engine also asks for the file of a navigation that was just refused. That request is refused
/// too, but it is the same event to a person, so it is not shown or spoken a second time.
#[derive(Debug, Default)]
pub struct RefusedNavigation(Option<String>);

impl RefusedNavigation {
    pub fn refused(&mut self, uri: &str) {
        self.0 = Some(without_fragment(uri).into());
    }

    /// True once for each refusal.
    pub fn is_own_request(&mut self, uri: &str) -> bool {
        let own = self.0.as_deref() == Some(without_fragment(uri));
        if own {
            self.0 = None;
        }
        own
    }
}

fn without_fragment(uri: &str) -> &str {
    uri.split('#').next().unwrap_or(uri)
}

/// Limits how often refusals are spoken. The first is spoken at once; during the pause that follows only
/// the latest is kept, and it is spoken when the pause ends. The status line always shows the latest.
#[derive(Debug, Default)]
pub struct Pace {
    pausing: bool,
    waiting: bool,
}

impl Pace {
    /// Whether to speak now, and so to start a pause.
    pub fn offer(&mut self) -> bool {
        self.waiting = self.pausing;
        !std::mem::replace(&mut self.pausing, true)
    }

    /// Whether something waited: speak it and pause again. Otherwise the pause is over.
    pub fn pause_ended(&mut self) -> bool {
        self.pausing = std::mem::take(&mut self.waiting);
        self.pausing
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn asked(line: &str) -> Option<Scenario> {
        scenario(&line.split(' ').map(String::from).collect::<Vec<_>>())
    }

    #[test]
    fn arguments_are_exact_and_bounded() {
        assert_eq!(asked("--tabs 1 --load 1"), Some(Scenario { tabs: 1, load: 1 }));
        assert_eq!(asked("--tabs 20 --load 3"), Some(Scenario { tabs: 20, load: 3 }));
        for bad in [
            "", "--tabs 1", "--tabs 0 --load 0", "--tabs 2 --load 0", "--tabs 2 --load 3", "--tabs 21 --load 1",
            "--tabs -1 --load 1", "--load 1 --tabs 1", "--tabs 1 --load 1 --sleep 5", "--tabs x --load 1",
        ] {
            assert_eq!(asked(bad), None, "{bad}");
        }
    }

    #[test]
    fn runtime_floor() {
        for good in ["157.0.0.0", "159.0.4402.50", "200.1"] {
            assert!(runtime_accepted(good), "{good}");
        }
        for bad in ["", "156.9.9.9", "160.0.1.0 beta", "160", "160.0.1.0.1", "160.x.1.0", "-160.0.0.0"] {
            assert!(!runtime_accepted(bad), "{bad}");
        }
    }

    #[test]
    fn only_the_tabs_own_two_addresses_are_answered() {
        let page = Page::new(0);
        assert_eq!(page.file("https://tab1.ridge.invalid/index.html"), Some(("index.html", "text/html")));
        assert_eq!(page.file("https://tab1.ridge.invalid/style.css"), Some(("style.css", "text/css")));
        for bad in [
            "", "https://tab1.ridge.invalid", "https://tab1.ridge.invalid/", "http://tab1.ridge.invalid/index.html",
            "https://tab2.ridge.invalid/index.html", "https://tab10.ridge.invalid/index.html",
            "https://tab1.ridge.invalid/index.html?a", "https://tab1.ridge.invalid/index.html#a",
            "https://tab1.ridge.invalid/../index.html", "https://TAB1.ridge.invalid/index.html",
            "https://tab1.ridge.invalid:443/index.html", "https://tab1.ridge.invalid.example/index.html",
            "https://a@tab1.ridge.invalid/index.html", "file:///index.html", "data:text/html,a",
        ] {
            assert_eq!(page.file(bad), None, "{bad}");
            assert!(!page.may_navigate(bad), "{bad}");
        }
        assert!(!page.may_navigate("https://tab1.ridge.invalid/style.css"));
    }

    #[test]
    fn a_page_shows_only_after_its_own_navigation_succeeds() {
        let page = Page::new(0);
        let mut gate = Gate::default();
        assert_eq!((gate.visible(), gate.origin(&page).as_str()), (false, "BLOCKED"));
        assert!(!gate.starting(&page, 1, "https://example.com/"));
        gate.completed(&page, 1, true, &page.address);
        assert!(!gate.visible(), "a refused navigation completes nothing");
        assert!(gate.starting(&page, 2, &page.address));
        gate.completed(&page, 1, true, &page.address);
        assert!(!gate.visible(), "a stale completion");
        gate.completed(&page, 2, true, &page.address);
        assert_eq!(gate.origin(&page), "LOCAL FIXTURE · tab1.ridge.invalid");
        assert!(!gate.starting(&page, 3, "https://example.com/"));
        assert!(gate.visible(), "a refused navigation leaves the page");
        gate.source_changed(&page, "https://example.com/");
        assert_eq!((gate.visible(), gate.notice()), (false, "This page is blocked, so it is not shown."));
    }

    #[test]
    fn failure_and_a_wrong_source_stay_hidden() {
        let page = Page::new(0);
        for (success, source) in [(false, page.address.as_str()), (true, "about:blank")] {
            let mut gate = Gate::default();
            assert!(gate.starting(&page, 1, &page.address));
            gate.completed(&page, 1, success, source);
            assert!(!gate.visible());
        }
        let mut gate = Gate::default();
        assert!(gate.starting(&page, 1, &page.address));
        gate.fail();
        gate.completed(&page, 1, true, &page.address);
        assert!(!gate.visible() && !gate.starting(&page, 2, &page.address));
        assert_eq!(gate.notice(), "This page stopped. Close Ridge and start it again.");
    }

    #[test]
    fn a_refused_navigations_own_request_is_silent_once() {
        let mut refused = RefusedNavigation::default();
        assert!(!refused.is_own_request("https://example.com/a"));
        refused.refused("https://example.com/a#b");
        assert!(!refused.is_own_request("https://example.com/c"));
        assert!(refused.is_own_request("https://example.com/a"));
        assert!(!refused.is_own_request("https://example.com/a"));
    }

    #[test]
    fn refusals_are_spoken_at_a_limited_pace() {
        let mut pace = Pace::default();
        assert!(pace.offer());
        assert!(!pace.offer() && !pace.offer());
        assert!(pace.pause_ended(), "the latest one waited");
        assert!(!pace.pause_ended(), "nothing waited");
        assert!(pace.offer());
        assert!(!pace.pause_ended());
    }
}
