"""Check the reading list in a real, sandboxed Chromium with disposable profiles.

    xvfb-run -a python workers/check_reading.py --chromium /path/to/chromium

All traffic goes to a proxy inside this test, which records it and answers nothing. Only
reserved example domains are used.
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import socketserver
import sys
import tempfile
import threading
import time

from playwright.sync_api import sync_playwright

import check_companion
import companion
from check_companion import Browser, sandboxed, send, step, until

SEEN = []  # the request line of everything the browser tried to fetch


class Sink(socketserver.StreamRequestHandler):
    def handle(self):
        SEEN.append(self.rfile.readline(4096).decode("latin-1").strip())
        self.wfile.write(b"HTTP/1.1 502 Blocked\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")


def about_ours():
    return [line for line in SEEN if "example" in line]


def stored(browser):
    return browser.js("async () => (await chrome.storage.local.get('links')).links ?? []")


def put(browser, value):
    browser.js("async (links) => chrome.storage.local.set({links})", value)


def names(page):
    return page.locator(".links .name").all_inner_texts()


def workspace(page, name):
    page.locator("#workspaces button", has_text=name).click()
    until(name, lambda: page.locator("#workspaces button[aria-pressed=true]").inner_text() == name)


def add(page, url, label, to=None):
    page.locator("button.add").click()
    page.fill("#link-url", url)
    page.fill("#link-label", label)
    if to:
        page.select_option("#link-workspace", to)
    page.locator(".add-form button.primary").click()


def message(page):
    return page.locator("#reading .message").inner_text()


def action(page, label, name):
    page.locator(".links li", has_text=label).locator("button", has_text=name).click()


def unnamed_controls(page):
    session = page.context.new_cdp_session(page)
    tree = session.send("Accessibility.getFullAXTree")["nodes"]
    session.detach()
    roles = {"button", "textbox", "combobox", "searchbox", "link", "listbox"}
    controls = [n for n in tree if not n.get("ignored") and n.get("role", {}).get("value") in roles]
    assert len(controls) > 5, "the accessibility tree was not read"
    return [n["role"]["value"] for n in controls if not n.get("name", {}).get("value", "").strip()]


def run(playwright, chromium, root, proxy):
    passed = []
    ok = lambda name: (passed.append(name), print(f"PASS {name}", flush=True))  # as it happens, so an abort shows how far it got
    launch = lambda name: Browser(playwright, chromium, root / name, proxy)
    one = launch("one")
    sandboxed(str(root / "one"))
    step("waiting for the start page")
    until("start page", lambda: one.js("1") and any(p.url.endswith("newtab.html") for p in one.context.pages))
    # What 0.8 left behind must come through unchanged.
    old = {"selected": "build", "open": ["build/setup"], "recent": ["build/testing"],
           "notes": {"build": "old build note", "research": "old research note"}}
    step("seeding 0.8 data")
    one.js("async (state) => chrome.storage.local.set({state})", old)
    step("opening the start page and the sidebar")
    home, panel = one.page("newtab.html"), one.page("panel.html")
    for page in (home, panel):
        until("empty", lambda: page.locator(".links li.empty").count() == 1)

    # The sidebar tab was opened last, so the start page is behind it. Bring it forward and wait,
    # bounded, until it is visible, sized and has the button on screen before the first click.
    step("bringing the start page forward")
    home.bring_to_front()
    # page.evaluate, not wait_for_function: the latter evaluates with eval, which the extension's
    # content policy refuses.
    until("start page visible with its add button on screen", lambda: home.evaluate(
        "() => { const b = document.querySelector('button.add'); if (!b) return false;"
        " const r = b.getBoundingClientRect(); return document.visibilityState === 'visible'"
        " && innerWidth > 0 && innerHeight > 0 && r.bottom > 0 && r.top < innerHeight; }"), seconds=10)
    step("first click")
    try:
        home.locator("button.add").click()
    except Exception:
        # Seen once on CI as "outside of the viewport". Numbers only.
        print("click diagnostics:", home.evaluate(
            "() => ({view: [innerWidth, innerHeight], scroll: [scrollX, scrollY], state: document.visibilityState,"
            " size: [document.documentElement.scrollWidth, document.documentElement.scrollHeight],"
            " button: document.querySelector('button.add').getBoundingClientRect().toJSON()})"),
            one.js("async () => (await chrome.windows.getAll()).map((w) => [w.state, w.width, w.height])"),
            file=sys.stderr, flush=True)
        raise
    home.fill("#link-url", "https://docs.example.org/guide?token=SECRETQUERY#SECRETPART")
    shown = home.locator("#link-preview").inner_text()
    assert "docs.example.org" in shown and "https://docs.example.org/guide" in shown, shown
    assert "SECRET" not in shown and "query and fragment will not be saved" in shown, shown
    home.fill("#link-label", "Guide")
    pages_before = one.tab_ids()
    home.locator("#link-label").press("Enter")
    until("saved", lambda: names(home) == ["Guide"] and names(panel) == ["Guide"])
    assert one.tab_ids() == pages_before and home.url.endswith("newtab.html")
    assert "SECRET" not in json.dumps(one.js("async () => chrome.storage.local.get()"))
    kept = one.js("async () => (await chrome.storage.local.get('state')).state")
    assert kept == old, kept  # synthetic page references and notes only
    ok("paste, preview and save: query and fragment dropped, nothing opened, 0.8 data kept")

    for url, text in (("http://example.org/", "Only links that start with https://"),
                      ("https://u:p@example.org/", "user name or password"),
                      ("https://docs.example.org/guide#again", "already in this workspace")):
        add(home, url, "Refused")
        until(text, lambda: text in message(home))
        home.locator(".add-form button", has_text="Cancel").click()
    assert [e["label"] for e in stored(one)] == ["Guide"]
    add(home, "https://other.example.test/x", "<img src=x onerror=alert(1)>")
    until("inert", lambda: "<img src=x onerror=alert(1)>" in names(panel))
    assert home.locator("#reading img").count() == 0 and panel.locator("#reading img").count() == 0
    row = panel.locator(".links li", has_text="<img")
    assert row.locator(".host").inner_text() == "other.example.test"
    action(panel, "<img", "Remove")
    until("removed", lambda: names(home) == ["Guide"])
    ok("invalid, credential and duplicate states; markup stays text beside its real host")

    until("undo offered", lambda: home.locator("button", has_text="Undo remove").is_visible())
    assert panel.evaluate("document.activeElement.textContent").startswith("Undo remove")
    panel.keyboard.press("Enter")
    until("undone", lambda: len(names(home)) == 2)
    action(home, "<img", "Remove")
    until("removed again", lambda: names(panel) == ["Guide"])
    ok("remove and undo, from either view")

    action(panel, "Guide", "Rename")
    panel.locator(".links input").fill("Handbook")
    panel.locator(".links input").press("Enter")
    until("renamed", lambda: names(home) == ["Handbook"] and names(panel) == ["Handbook"])
    action(home, "Handbook", "To Research")
    until("moved", lambda: names(home) == [] and names(panel) == [])
    workspace(home, "Research")
    until("there", lambda: names(home) == ["Handbook"])
    add(home, "https://docs.example.org/guide", "Same page, other workspace", to="build")
    until("both", lambda: len(stored(one)) == 2)
    action(home, "Handbook", "To Build")
    until("no duplicate", lambda: "already in this workspace" in message(home))
    ok("rename, move and per-workspace duplicates")

    # Two views: one begins renaming, the other changes the entry first.
    action(panel, "Handbook", "Rename")
    panel.locator(".links input").fill("Mine")
    entry = next(e for e in stored(one) if e["label"] == "Handbook")
    assert send(home, "renameLink", id=entry["id"], rev=entry["rev"], label="Theirs")["result"] == {}
    until("draft kept", lambda: panel.locator(".links input").input_value() == "Mine")
    panel.locator(".links input").press("Enter")
    until("stale", lambda: "changed or removed elsewhere" in message(panel))
    assert "Theirs" in [e["label"] for e in stored(one)]
    panel.locator(".links input").press("Escape")
    for kind in ("removeLink", "moveLink", "renameLink"):
        reply = send(home, kind, id="no-such-link", rev=1, label="x", workspace="build")
        assert reply["result"] == {"error": "stale"}, reply
    # Many adds at once from both views: every one is kept.
    for page, tag in ((home, "h"), (panel, "p")):
        page.evaluate(
            "tag => { window.burst = chrome.windows.getCurrent().then(w => Promise.all([0,1,2,3,4].map(i =>"
            " chrome.runtime.sendMessage({type:'addLink', windowId:w.id, workspace:'research',"
            " label: tag + i, url:`https://example.invalid/${tag}${i}`})))); }", tag)
    for page in (home, panel):
        page.evaluate("window.burst")
    assert len([e for e in stored(one) if "example.invalid" in e["url"]]) == 10
    ok("concurrent views: a stale change is refused and no rapid edit is lost")

    assert unnamed_controls(home) == [] and unnamed_controls(panel) == []
    panel.locator("button.add").focus()
    panel.keyboard.press("Enter")
    assert panel.evaluate("document.activeElement.id") == "link-url"
    panel.keyboard.press("Escape")
    assert panel.evaluate("document.activeElement.textContent") == "Add link"
    panel.keyboard.press("Enter")
    panel.keyboard.type("https://keys.example.org/")
    panel.keyboard.press("Tab")
    panel.keyboard.type("Keyboard only")
    panel.keyboard.press("Enter")
    until("keyboard save", lambda: "Keyboard only" in names(panel))
    assert panel.evaluate("document.activeElement.textContent") == "Add link"
    ok("every control is named; add and cancel work from the keyboard")

    for page in (home, panel):
        for width, zoom in ((1366, 2), (360, 1), (320, 1), (180, 1), (160, 1)):
            if width < 320 and not page.url.endswith("panel.html"):
                continue
            page.bring_to_front()
            page.set_viewport_size({"width": width, "height": 700})
            page.evaluate("async z => chrome.tabs.setZoom((await chrome.tabs.getCurrent()).id, z)", zoom)
            page.locator("button.add").click()
            page.fill("#link-url", "https://" + "very-long-label-" * 3 + "a.example.org/" + "p" * 200)
            time.sleep(0.3)
            sizes = page.evaluate("[document.documentElement.scrollWidth, document.documentElement.clientWidth]")
            assert sizes[0] <= sizes[1], (page.url, width, zoom, sizes)
            page.keyboard.press("Escape")
        page.evaluate("async () => chrome.tabs.setZoom((await chrome.tabs.getCurrent()).id, 1)")
    ok("no sideways scrolling at 200% zoom, at 320 and 360 pixels, or in a 160 pixel sidebar")

    home.bring_to_front()
    workspace(home, "Research")
    before_search = one.tab_ids()
    home.fill("#q", "keys.example")
    until("link found", lambda: "Keyboard only" in home.locator("#results").inner_text())
    home.locator("#q").press("ArrowDown")
    home.locator("#q").press("ArrowUp")
    home.locator("#q").press("Escape")
    time.sleep(0.5)
    assert one.tab_ids() == before_search and home.input_value("#q") == ""
    assert about_ours() == [], about_ours()
    ok("no request for any typed, saved or searched address up to here")

    # Explicit open: an ordinary tab that Ridge never tracks.
    home.bring_to_front()
    workspace(home, "Research")
    before = set(one.tab_ids())
    target = []
    one.context.route("https://keys.example.org/**", lambda route: (
        target.append(route.request.url),
        route.fulfill(status=200, content_type="text/html", body="<title>synthetic</title>")))
    with one.context.expect_page() as opened:
        action(home, "Keyboard only", "Open")
    tab = opened.value
    until("intended target", lambda: tab.title() == "synthetic")
    assert target == ["https://keys.example.org/"], target
    assert tab.evaluate("[window.opener, document.referrer]") == [None, ""]
    (new_id,) = set(one.tab_ids()) - before
    assert all(line.startswith("CONNECT keys.example.org:443 ") for line in about_ours()), about_ours()
    listed = send(panel, "view")["result"]["tabs"]
    assert new_id not in [t["id"] for t in listed]
    created = one.js("async () => (await chrome.storage.session.get('created')).created ?? {}")
    assert str(new_id) not in created
    send(panel, "close", tabId=new_id)
    send(panel, "select", tabId=new_id)
    entry = next(e for e in stored(one) if e["label"] == "Theirs")
    send(panel, "removeLink", id=entry["id"], rev=entry["rev"])
    time.sleep(0.5)
    assert new_id in one.tab_ids() and not tab.is_closed()
    for kind in ("open", "openSaved", "openUrl", "openLink"):
        send(panel, kind, url="https://evil.example.org/", ref="https://evil.example.org/", id=entry["id"])
    time.sleep(0.5)
    assert not [line for line in about_ours() if "evil" in line]
    tab.close()
    ok("only an explicit Open navigates; the tab is untracked and no message can open an address")

    # The service worker is stopped and started again in the middle of a session.
    one.js("() => { globalThis.before = true }")
    session = one.context.new_cdp_session(panel)
    session.send("ServiceWorker.enable")
    session.send("ServiceWorker.stopAllWorkers")
    time.sleep(1)
    count = len(stored_via(panel))
    assert send(panel, "undoRemove")["result"] == {}
    assert len(stored_via(panel)) == count + 1
    one.worker = one.context.service_workers[-1]
    assert one.js("() => globalThis.before === undefined"), "the worker was not restarted"
    ok("edits and undo survive a service-worker restart")

    one.js("() => { globalThis.realSet = chrome.storage.local.set;"
           " chrome.storage.local.set = () => Promise.reject(new Error('QUOTA_BYTES')) }")
    kept = stored(one)
    add(panel, "https://full.example.org/", "Too much")
    until("failed save", lambda: "Could not save. Nothing was changed." in message(panel))
    assert panel.input_value("#link-url") == "https://full.example.org/", "the typed link was lost"
    assert stored(one) == kept
    one.js("() => { chrome.storage.local.set = globalThis.realSet }")
    panel.locator(".add-form button", has_text="Cancel").click()
    ok("a failed write is reported, changes nothing and keeps what was typed")

    # One redraw fails; the sidebar must still follow the next change.
    panel.evaluate("() => { const real = chrome.runtime.sendMessage.bind(chrome.runtime);"
                   " chrome.runtime.sendMessage = () => { chrome.runtime.sendMessage = real;"
                   " return Promise.reject(new Error('worker stopped')) } }")
    put(one, kept[:-1])
    time.sleep(0.5)
    put(one, kept)
    workspace(home, "Build")
    workspace(home, "Research")
    until("still redrawing", lambda: len(names(panel)) == len([e for e in kept if e["workspace"] == "research"]))
    ok("one failed redraw does not freeze the sidebar")

    bad = [None, {"id": "x", "url": "javascript:alert(1)"}, "junk"]
    put(one, kept + bad)
    until("notice", lambda: "3 saved entries cannot be read" in panel.locator("#reading").inner_text())
    add(panel, "https://after.example.org/", "After corruption")
    until("added", lambda: "After corruption" in [e.get("label") for e in stored(one) if isinstance(e, dict)])
    assert stored(one)[-3:] == bad
    good = stored(one)
    put(one, {"not": "a list"})
    until("broken", lambda: panel.locator("button.add").is_disabled())
    reply = send(panel, "addLink", url="https://x.example.org/", label="x", workspace="build")
    assert reply["result"] == {"error": "unreadable"} and stored(one) == {"not": "a list"}
    put(one, good[:-3])
    until("recovered", lambda: panel.locator("button.add").is_enabled())
    ok("corrupt entries are kept and counted; an unreadable list is never overwritten")

    final = stored(one)
    SEEN.clear()  # what the opened tab itself asked for, such as an icon
    one.close()
    for attempt in (1, 2):
        again = launch("one")
        until("start page", lambda: again.js("1") and any(p.url.endswith("newtab.html") for p in again.context.pages))
        side = again.page("panel.html")
        workspace(side, "Research")
        until("links back", lambda: len(names(side)) == len([e for e in final if e["workspace"] == "research"]))
        assert stored(again) == final
        time.sleep(1.5)
        assert not [p.url for p in again.context.pages if p.url.startswith("https:")], "a link reopened"
        assert not side.locator("button", has_text="Undo remove").is_visible()
        again.close()
    assert about_ours() == [], about_ours()
    ok("relaunch keeps links exactly, reopens none, fetches none and forgets undo")

    other = launch("two")
    side = other.page("panel.html")
    until("fresh", lambda: side.locator(".links li.empty").count() == 1)
    assert stored(other) == []
    other.close()
    ok("a second profile has none of the links")
    updated_checkout(playwright, chromium, root, proxy)
    ok("an updated checkout takes effect on a reused preview, which keeps its data")
    return passed


def updated_checkout(playwright, chromium, root, proxy):
    """An older background script, then the current files at the same path."""
    current = check_companion.EXTENSION
    copy = root / "checkout"
    shutil.copytree(current, copy)
    script = (current / "background.js").read_text(encoding="utf-8")
    older = script.replace("state, tabs, links, broken,", "state, tabs,")
    assert older != script
    (copy / "background.js").write_text(older, encoding="utf-8")
    directory = companion.create(root)
    profile = directory / "profile"
    check_companion.EXTENSION = copy
    try:
        old = Browser(playwright, chromium, profile, proxy)
        old.js("async () => chrome.storage.local.set({state: {selected: 'research', open: [],"
               " recent: [], notes: {build: '', research: 'kept across the update'}}})")
        time.sleep(1)
        old.close()
        (copy / "background.js").write_text(script, encoding="utf-8")
        companion.refresh(directory)
        new = Browser(playwright, chromium, profile, proxy)
        side = new.page("panel.html")
        until("current script", lambda: "links" in send(side, "view")["result"])
        until("data kept", lambda: side.input_value("#note") == "kept across the update")
        assert side.locator("button.add").is_enabled()
        new.close()
    finally:
        check_companion.EXTENSION = current


def stored_via(page):
    return page.evaluate("async () => (await chrome.storage.local.get('links')).links")


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--chromium", help="defaults to Playwright's Chromium")
    args = ap.parse_args()
    server = socketserver.ThreadingTCPServer(("127.0.0.1", 0), Sink)
    server.daemon_threads = True
    threading.Thread(target=server.serve_forever, daemon=True).start()
    root = Path(tempfile.mkdtemp(prefix="ridge-reading-check-"))
    try:
        with sync_playwright() as p:
            chromium = args.chromium or p.chromium.executable_path
            version = os.popen(f'"{chromium}" --version').read().strip()
            passed = run(p, chromium, root, f"127.0.0.1:{server.server_address[1]}")
        print(f"PASS {len(passed)} reading-list checks ({version or 'Chromium'})")
        return 0
    finally:
        server.shutdown()
        shutil.rmtree(root, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
