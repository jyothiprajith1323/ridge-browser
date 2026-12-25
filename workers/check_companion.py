"""Drive the companion extension in a real, sandboxed Chromium with disposable profiles.

    xvfb-run -a -s "-screen 0 1366x768x24 -nolisten tcp" \\
        python workers/check_companion.py --chromium /path/to/chromium

The browser is controlled by this test harness only (Playwright's private pipe). The network
is blocked. The sidebar page is opened in a tab so that it can be clicked: the native side
panel itself is checked by hand, see docs/companion.md.
"""
import argparse
import os
from pathlib import Path
import shutil
import sys
import tempfile
import time

from playwright.sync_api import TimeoutError as PlaywrightTimeout, sync_playwright

EXTENSION = Path(__file__).resolve().parents[1] / "apps" / "companion"
BEGAN = time.monotonic()


def step(name):
    """Where a run is, with the time since start. Step names only: no address, title or stored data.
    A hang aborted by `timeout -s ABRT` then shows the last step reached, which faulthandler alone
    cannot, because Playwright's calls run inside a greenlet."""
    print(f"step {time.monotonic() - BEGAN:7.1f}s {name}", file=sys.stderr, flush=True)


class Browser:
    def __init__(self, playwright, chromium, profile, proxy="127.0.0.1:9"):
        self.profile = str(profile)
        self.requests = []
        step(f"launch {Path(profile).name}")
        self.context = playwright.chromium.launch_persistent_context(
            self.profile,
            executable_path=chromium,
            headless=False,
            chromium_sandbox=True,
            no_viewport=True,
            ignore_default_args=["--disable-extensions"],
            args=[
                f"--load-extension={EXTENSION}",
                f"--disable-extensions-except={EXTENSION}",
                f"--proxy-server={proxy}",
                # A fixed window, so that layout does not depend on the virtual screen's default.
                "--window-size=1366,768",
            ],
        )
        self.context.set_default_timeout(15000)
        self.context.on("request", lambda r: self.requests.append(r.url)
                        if r.url.startswith(("http:", "https:", "ws")) else None)
        step("launched; waiting for the service worker")
        workers = self.context.service_workers
        self.worker = workers[0] if workers else self._started_worker()
        self.base = self.worker.url.rsplit("/", 1)[0] + "/"
        step("service worker found")

    def _started_worker(self):
        began = time.monotonic()
        try:
            # It may have registered between the first look and this wait.
            while time.monotonic() - began < 15:
                if self.context.service_workers:
                    return self.context.service_workers[0]
                try:
                    return self.context.wait_for_event("serviceworker", timeout=500)
                except PlaywrightTimeout:
                    pass
            # Bounded, and only addresses that cannot name a site or a path.
            pages = [p.url for p in self.context.pages if p.url.startswith(("chrome-extension:", "about:"))][:5]
            raise PlaywrightTimeout(f"no service worker after {time.monotonic() - began:.0f}s; "
                               f"{len(self.context.pages)} pages, extension or blank: {pages}")
        except PlaywrightTimeout:
            self.context.close()
            raise

    def js(self, expression, arg=None):
        return self.worker.evaluate(expression, arg)

    def tab_ids(self):
        return sorted(self.js("async () => (await chrome.tabs.query({})).map(t => t.id)"))

    def fixtures(self):
        """Bundled pages currently showing, as sorted paths."""
        urls = self.js("async () => (await chrome.runtime.getContexts({contextTypes:['TAB']}))"
                       ".map(c => c.documentUrl)")
        return sorted(u[len(self.base):] for u in urls if "/fixtures/" in u)

    def page(self, name):
        page = self.context.new_page()
        page.goto(self.base + name)
        return page

    def close(self):
        self.context.close()


def until(what, check, seconds=15):
    end = time.monotonic() + seconds
    last = None
    while True:
        try:
            if check():
                return
        except Exception as error:  # the page may be re-rendering
            last = error
        assert time.monotonic() < end, f"timed out: {what} ({last!r})"
        time.sleep(0.1)


# Where a control is and what its page looks like, as numbers only: no text, address or path.
GEOMETRY = (
    "(el) => { const r = el.getBoundingClientRect(); return {state: document.visibilityState,"
    " focused: document.hasFocus(), view: [innerWidth, innerHeight], scroll: [scrollX, scrollY],"
    " page: [document.documentElement.scrollWidth, document.documentElement.scrollHeight],"
    " control: [Math.round(r.left), Math.round(r.top), Math.round(r.width), Math.round(r.height)]}; }"
)


def front(page, control, what, seconds=10):
    """Bring a tab forward and wait, bounded, until a real user could click the control.

    Tabs opened later sit in front of earlier ones. A background tab can keep a stale viewport,
    so Playwright's own scrolling then reports the control "outside of the viewport" for good.
    This waits until the tab is visible, has a usable size and shows the control on screen; it
    does not click for the caller, and on timeout it prints the geometry before failing.
    """
    page.bring_to_front()
    seen = {}

    def ready():
        control.scroll_into_view_if_needed(timeout=1000)
        seen.update(control.evaluate(GEOMETRY))
        (width, height), (left, top, w, h) = seen["view"], seen["control"]
        return (seen["state"] == "visible" and width > 0 and height > 0
                and w > 0 and h > 0 and left >= 0 and top >= 0
                and left + w <= width and top + h <= height)

    try:
        until(what, ready, seconds=seconds)
    except AssertionError:
        print(f"front diagnostics ({what}):", seen, file=sys.stderr, flush=True)
        raise


def listed(panel):
    return panel.locator("#tabs button.item").all_inner_texts()


def send(panel, type_, **data):
    return panel.evaluate(
        "async ([type, data]) => chrome.runtime.sendMessage({type, "
        "windowId: (await chrome.windows.getCurrent()).id, ...data})", [type_, data])


def sandboxed(profile):
    """No process of this browser was started with the sandbox off."""
    if not Path("/proc").is_dir():
        return
    seen = 0
    for entry in Path("/proc").glob("[0-9]*/cmdline"):
        try:
            args = entry.read_bytes().split(b"\0")
        except OSError:
            continue
        if any(profile.encode() in a for a in args):
            seen += 1
            assert not any(a.startswith(b"--no-sandbox") for a in b"\0".join(args).split(b"\0"))
    assert seen, "found no browser process to check"


def run(playwright, chromium, root):
    passed = []
    ok = lambda name: (passed.append(name), print(f"PASS {name}", flush=True))  # as it happens, so an abort shows how far it got
    one = Browser(playwright, chromium, root / "one")
    sandboxed(str(root / "one"))
    ok("sandbox on")

    until("own start page", lambda: sum(p.url == one.base + "newtab.html" for p in one.context.pages) == 1
          if one.js("1") else False)
    assert any(p.url == "about:blank" for p in one.context.pages)
    ok("opens its own start page and rewrites no tab")

    panel = one.page("panel.html")
    stranger = one.context.new_page()  # about:blank: not Ridge's
    until("panel", lambda: panel.locator("#pages button").count() == 3)
    assert listed(panel) == []

    shortcut = lambda name: panel.locator("#pages button", has_text=name)
    # The blank tab just opened sits in front of the panel; CI once found the button "outside of the
    # viewport" there for 15 s. Only this click needs it: bringing the panel forward before every
    # click changes which tab is active, which the extension tracks, and made the check fail.
    front(panel, shortcut("Overview"), "Overview")
    shortcut("Overview").click()
    shortcut("Local setup").click()
    until("two tabs", lambda: listed(panel) == ["Overview", "Local setup"])
    shortcut("Overview").click()
    time.sleep(0.5)
    assert one.fixtures() == ["fixtures/build-overview.html", "fixtures/build-setup.html"]
    ok("open once, a second open focuses")

    panel.fill("#note", "build note alpha")
    panel.locator("#workspaces button", has_text="Research").click()
    until("research", lambda: panel.locator("#pages button", has_text="Glossary").count() == 1)
    assert listed(panel) == [] and panel.input_value("#note") == ""
    shortcut("Overview").click()  # same title as the Build page, a different page
    until("research overview", lambda: listed(panel) == ["Overview"])
    assert "fixtures/research-overview.html" in one.fixtures()
    panel.fill("#note", "research note beta")
    for i in range(12):  # rapid switching
        panel.locator("#workspaces button", has_text=["Build", "Research"][i % 2]).click()
    panel.locator("#workspaces button", has_text="Build").click()
    until("settled on build", lambda: listed(panel) == ["Overview", "Local setup"]
          and panel.input_value("#note") == "build note alpha")
    ok("workspaces, duplicate titles, separate notes, rapid switching")

    mine = {p.url: p for p in one.context.pages}
    setup = mine[one.base + "fixtures/build-setup.html"]
    setup.close()  # closed outside the sidebar
    until("gone", lambda: listed(panel) == ["Overview"])
    until("restorable", lambda: panel.locator("#restore").is_enabled())
    panel.click("#restore")
    until("restored", lambda: listed(panel) == ["Overview", "Local setup"])
    panel.locator("#tabs button.close").nth(1).click()
    until("closed", lambda: listed(panel) == ["Overview"])
    panel.click("#restore")
    until("restored again", lambda: listed(panel) == ["Overview", "Local setup"])
    ok("close inside and outside the sidebar, restore")

    before = one.tab_ids()
    own = one.page("fixtures/build-testing.html")  # a bundled page Ridge did not create
    time.sleep(0.5)
    assert listed(panel) == ["Overview", "Local setup"]
    hand_made = (set(one.tab_ids()) - set(before)).pop()
    ids = one.tab_ids()
    for target in [hand_made, 999999, -1]:
        send(panel, "close", tabId=target)
        send(panel, "select", tabId=target)
    assert one.tab_ids() == ids and not own.is_closed() and not stranger.is_closed()
    ok("unmanaged tabs and stale ids are left alone")

    setup = next(p for p in one.context.pages if p.url.endswith("build-setup.html"))
    setup_id = panel.evaluate(
        "async () => (await chrome.runtime.sendMessage({type:'view', windowId:"
        " (await chrome.windows.getCurrent()).id})).result.tabs.find(t => t.ref==='build/setup').id")
    setup.goto("about:blank")
    until("unmanaged page dropped", lambda: listed(panel) == ["Overview"])
    send(panel, "close", tabId=setup_id)
    time.sleep(0.3)
    assert not setup.is_closed() and setup_id in one.tab_ids()
    setup.go_back()
    until("ours again", lambda: listed(panel) == ["Overview", "Local setup"])
    ok("a tab that leaves for another page is not ours until it returns")

    exposed = one.js("async () => (await chrome.tabs.query({})).filter(t => 'url' in t || 'title' in t)"
                     ".map(t => t.url || '')")
    assert all(u.startswith(one.base) for u in exposed), exposed
    granted = one.js("() => chrome.runtime.getManifest().permissions")
    assert granted == ["storage", "sidePanel"]
    assert one.js("() => [typeof chrome.history, typeof chrome.cookies, typeof chrome.scripting]") \
        == ["undefined"] * 3
    assert panel.evaluate("fetch('https://example.org/').then(() => 'sent', () => 'blocked')") == "blocked"
    ok("no access to other tabs' addresses, history, cookies or the network")

    home = one.page("newtab.html")
    # The box is not focused on load (a blinking caret costs idle CPU); typing moves there.
    until("results drawn", lambda: home.locator("#pages button").count() > 0)
    assert home.evaluate("document.activeElement === document.body")
    home.keyboard.type("gloss")
    assert home.evaluate("[document.activeElement.id, document.activeElement.value]") == ["q", "gloss"]
    until("result", lambda: home.locator("#results li[role=option]").count() == 1)
    home.keyboard.press("Enter")
    until("opened in place", lambda: home.evaluate("location.href").endswith("research-glossary.html"))
    until("adopted", lambda: send(panel, "view")["result"]["tabs"]
          and any(t["ref"] == "research/glossary" for t in send(panel, "view")["result"]["tabs"]))
    ok("keyboard search opens a bundled page in the same tab")

    active = lambda: one.js("async () => (await chrome.tabs.query({active:true}))[0].id")
    another = one.page("newtab.html")
    until("on the page", lambda: another.locator("#workspaces button").count() == 2)
    here = active()
    for name in ("Research", "Build", "Research"):
        another.locator("#workspaces button", has_text=name).click()
        until(name, lambda: another.locator("#workspaces button[aria-pressed=true]").inner_text() == name)
    time.sleep(0.5)
    assert active() == here, "switching on a page moved to another tab"
    another.locator("#workspaces button", has_text="Build").click()
    until("build note", lambda: another.input_value("#note") == "build note alpha")
    another.locator("#note").focus()
    another.keyboard.press("Alt+2")
    until("note follows", lambda: another.input_value("#note") == "research note beta")
    another.keyboard.press("Alt+1")
    until("note back", lambda: another.input_value("#note") == "build note alpha")
    another.close()
    ok("switching on a page stays there and notes never cross")

    panel.bring_to_front()
    panel.locator("#workspaces button", has_text="Research").click()
    until("research selected", lambda: sorted(listed(panel)) == ["Glossary", "Overview"])
    expected = ["fixtures/build-overview.html", "fixtures/build-setup.html",
                "fixtures/research-glossary.html", "fixtures/research-overview.html"]
    own.close()
    until("four of ours", lambda: one.fixtures() == expected)
    # An interrupted start: the reference was saved but its tab was never made.
    one.js("async () => { const {state} = await chrome.storage.local.get('state');"
           " state.open.push('research/reading'); await chrome.storage.local.set({state}); }")
    expected = sorted(expected + ["fixtures/research-reading.html"])
    assert not one.requests, one.requests
    one.close()

    for attempt in (1, 2):
        again = Browser(playwright, chromium, root / "one")
        until(f"restore {attempt}", lambda: again.fixtures() == expected)
        time.sleep(1.5)
        assert again.fixtures() == expected, again.fixtures()
        side = again.page("panel.html")
        until("state back", lambda: side.input_value("#note") == "research note beta")
        assert side.locator("#workspaces button[aria-pressed=true]").inner_text() == "Research"
        until("listed", lambda: sorted(listed(side)) == ["Glossary", "Overview", "Reading list"])
        assert not again.requests, again.requests
        again.close()
    ok("relaunch restores selection, notes and tabs exactly once, twice over")

    other = Browser(playwright, chromium, root / "two")
    side = other.page("panel.html")
    until("fresh", lambda: side.locator("#pages button").count() == 3)
    time.sleep(1.0)
    assert side.input_value("#note") == "" and listed(side) == [] and other.fixtures() == []
    assert side.locator("#workspaces button[aria-pressed=true]").inner_text() == "Build"
    other.close()
    ok("a second profile shares nothing")
    return passed


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--chromium", help="defaults to Playwright's Chromium")
    args = ap.parse_args()
    root = Path(tempfile.mkdtemp(prefix="ridge-companion-check-"))
    try:
        with sync_playwright() as p:
            chromium = args.chromium or p.chromium.executable_path
            version = os.popen(f'"{chromium}" --version').read().strip()
            passed = run(p, chromium, root)
        print(f"PASS {len(passed)} companion checks ({version or 'Chromium'})")
        return 0
    finally:
        shutil.rmtree(root, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
