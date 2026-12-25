"""Check reading-list export and import through the real file controls, in a sandboxed Chromium.

    xvfb-run -a python workers/check_transfer.py --chromium /path/to/chromium

Disposable profiles, reserved example domains, and all traffic to a proxy inside this test.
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

from check_companion import Browser, front, sandboxed, send, until
from check_reading import SEEN, Sink, about_ours, stored, unnamed_controls

STATE = {"selected": "build", "open": ["build/setup"], "recent": [],
         "notes": {"build": "a private note", "research": "another"}}


def export(page, path):
    button = page.locator("button", has_text="Export…")
    front(page, button, "export button on screen")
    button.click()
    with page.expect_download() as download:
        page.locator(".transfer-panel button", has_text="Save file").click()
    assert download.value.suggested_filename == "ridge-reading-list.json"
    download.value.save_as(path)
    return path.read_bytes()


def choose(page, path):
    button = page.locator("button", has_text="Import…")
    front(page, button, "import button on screen")
    with page.expect_file_chooser() as chooser:
        button.click()
    chooser.value.set_files(path)


def panel_text(page):
    return page.locator("#reading .transfer-panel").inner_text()


def said(page):
    return page.locator("#reading [role=status]").last.inner_text()


def confirm(page):
    page.locator("#reading .transfer-panel button.primary").click()


def file_of(build=(), research=()):
    entries = lambda items: [{"label": label, "url": url} for label, url in items]
    return {"format": "ridge-reading-list", "version": 1,
            "workspaces": {"build": entries(build), "research": entries(research)}}


def untouched(browser):
    assert browser.js("async () => (await chrome.storage.local.get('state')).state") == STATE


def run(playwright, chromium, root, proxy):
    passed, logged = [], []
    ok = lambda name: (passed.append(name), print(f"PASS {name}", flush=True))  # as it happens, so an abort shows how far it got

    def start(name):
        browser = Browser(playwright, chromium, root / name, proxy)
        until("start page", lambda: browser.js("1")
              and any(p.url.endswith("newtab.html") for p in browser.context.pages))
        browser.js("async (state) => chrome.storage.local.set({state})", STATE)
        record = lambda message: logged.append(message.text)
        watch = lambda worker: worker.on("console", record)
        browser.context.on("console", record)
        browser.context.on("serviceworker", watch)  # including a restarted one
        for worker in browser.context.service_workers:
            watch(worker)
        # Prove both kinds of message arrive here, or the check below would prove nothing.
        browser.page("newtab.html").evaluate("console.log('marker-page')")
        browser.context.service_workers[0].evaluate("console.log('marker-worker')")
        until("log capture", lambda: browser.js("1") and {"marker-page", "marker-worker"} <= set(logged))
        return browser

    one = start("one")
    sandboxed(str(root / "one"))
    home = one.page("newtab.html")
    for workspace, label, url in (("build", "Guide", "https://docs.example.org/guide"),
                                  ("build", "<img src=x onerror=alert(1)>", "https://specs.example.test/a"),
                                  ("research", "Paper", "https://papers.example.org/p")):
        assert send(home, "addLink", workspace=workspace, label=label, url=url)["result"] == {}
    first = export(home, root / "first.json")
    data = json.loads(first)
    assert data == file_of([("Guide", "https://docs.example.org/guide"),
                            ("<img src=x onerror=alert(1)>", "https://specs.example.test/a")],
                           [("Paper", "https://papers.example.org/p")]), data
    for private in (b"private note", b"selected", b"build/setup", b'"id"', str(root).encode()):
        assert private not in first, private
    front(home, home.locator("button", has_text="Export…"), "export button on screen")
    home.locator("button", has_text="Export…").click()
    assert "plain text" in panel_text(home)
    home.keyboard.press("Escape")
    assert home.locator("#reading .transfer-panel").is_hidden()
    assert home.evaluate("document.activeElement.textContent") == "Export…"
    home.keyboard.press("Enter")
    home.keyboard.press("Tab")
    assert home.evaluate("document.activeElement.textContent") == "Cancel"
    home.keyboard.press("Shift+Tab")
    with home.expect_download() as download:
        home.keyboard.press("Enter")
    assert Path(download.value.path()).read_bytes() == first
    ok("export: warned, only names and addresses, works from the keyboard")
    one.close()

    two = start("two")
    home, panel = two.page("newtab.html"), two.page("panel.html")
    tabs = two.tab_ids()
    choose(panel, [])  # the picker dismissed without a file
    time.sleep(0.5)
    assert panel.locator("#reading .transfer-panel").is_hidden() and stored(two) == [] and said(panel) == ""
    choose(panel, root / "first.json")
    until("preview", lambda: "Build: 2 to add · Research: 1 to add" in panel_text(panel))
    assert panel.locator("#reading img").count() == 0 and "<img src=x" in panel_text(panel)
    assert "specs.example.test" in panel_text(panel)
    assert unnamed_controls(panel) == []
    for width in (360, 180):
        panel.set_viewport_size({"width": width, "height": 700})
        sizes = panel.evaluate("[document.documentElement.scrollWidth, document.documentElement.clientWidth]")
        assert sizes[0] <= sizes[1], (width, sizes)
    panel.locator("#reading .transfer-panel button", has_text="Cancel").click()
    assert stored(two) == []
    ok("preview shows inert names and hosts; cancel adds nothing")

    choose(panel, root / "first.json")
    until("preview", lambda: "2 to add" in panel_text(panel))
    assert panel.evaluate("document.activeElement.textContent") == "Add 3 links"
    panel.keyboard.press("Enter")
    until("added", lambda: said(panel) == "Added 3 links. Nothing was opened.")
    assert export(home, root / "second.json") == first
    assert two.tab_ids() == tabs
    untouched(two)
    ok("round trip into a fresh profile is exact; notes, session and tabs unchanged")

    choose(panel, root / "first.json")
    until("duplicates", lambda: "3 duplicates skipped" in panel_text(panel))
    assert panel.locator("#reading .transfer-panel button.primary").count() == 0
    panel.locator("#reading .transfer-panel button", has_text="Close").click()
    assert len(stored(two)) == 3
    ok("importing the same file again adds nothing")

    more = root / "more.json"
    more.write_text(json.dumps(file_of([("Renamed", "https://docs.example.org/guide"),
                                        ("Fresh", "https://docs.example.org/fresh")])))
    choose(panel, more)
    until("conflict", lambda: "1 conflict, kept as they are" in panel_text(panel))
    assert send(home, "addLink", workspace="build", label="Meanwhile",
                url="https://docs.example.org/fresh")["result"] == {}
    before = stored(two)
    confirm(panel)
    until("stale", lambda: "changed since this preview" in said(panel))
    assert stored(two) == before
    until("new preview", lambda: "0 to add" in panel_text(panel) and "2 conflicts" in panel_text(panel))
    assert [e["label"] for e in before].count("Guide") == 1
    panel.locator("#reading .transfer-panel button", has_text="Close").click()
    ok("conflicts keep the existing name; an out-of-date preview is refused and redrawn")

    bad = {
        "not JSON": (b"{", "not valid JSON"),
        "other version": (json.dumps({**file_of(), "version": 2}).encode(), "different version"),
        "extra field": (json.dumps({**file_of(), "notes": "x"}).encode(), "unexpected fields"),
        "script address": (json.dumps(file_of([("x", "javascript:alert(1)")])).encode(), "cannot be saved"),
        "disguised name": (json.dumps(file_of([("a\u202egpj", "https://docs.example.org/x")])).encode(), "cannot be saved"),
        "oversized": (b" " * (1024 * 1024 + 1), "larger than 1 MB"),
        "not UTF-8": (b"\xff\xfe{", "not UTF-8"),
    }
    before = stored(two)
    for name, (content, message) in bad.items():
        path = root / "bad.json"
        path.write_bytes(content)
        choose(panel, path)
        until(name, lambda: message in said(panel))
        assert panel.locator("#reading .transfer-panel").is_hidden() and stored(two) == before, name
    ok("invalid, unsafe, disguised and oversized files are refused whole")

    good = root / "good.json"
    good.write_text(json.dumps(file_of([("One", "https://a.example.org/")], [("Two", "https://b.example.org/")])))
    choose(panel, good)
    until("preview", lambda: "1 to add" in panel_text(panel))
    two.js("() => { globalThis.realSet = chrome.storage.local.set;"
           " chrome.storage.local.set = () => Promise.reject(new Error('QUOTA_BYTES')) }")
    confirm(panel)
    until("quota", lambda: "Could not save. Nothing was changed." in said(panel))
    assert stored(two) == before
    two.js("() => { chrome.storage.local.set = globalThis.realSet }")
    errors = []
    panel.on("pageerror", lambda error: errors.append(str(error)))
    panel.locator("#reading .transfer-panel button.primary").evaluate("b => { b.click(); b.click() }")
    until("retried", lambda: len(stored(two)) == len(before) + 2)
    time.sleep(0.5)
    assert errors == [] and said(panel) == "Added 2 links. Nothing was opened.", (errors, said(panel))
    untouched(two)
    ok("a failed write leaves everything as it was and can be tried again")

    assert about_ours() == [], about_ours()
    assert not [line for line in logged if "example" in line or "javascript:" in line or "https://" in line], logged
    assert not [p.url for p in two.context.pages if p.url.startswith("https:")]
    two.close()
    ok("no request to any imported or exported host, nothing opened, no address logged")
    return passed


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--chromium", help="defaults to Playwright's Chromium")
    args = ap.parse_args()
    server = socketserver.ThreadingTCPServer(("127.0.0.1", 0), Sink)
    server.daemon_threads = True
    threading.Thread(target=server.serve_forever, daemon=True).start()
    root = Path(tempfile.mkdtemp(prefix="ridge-transfer-check-"))
    try:
        with sync_playwright() as p:
            chromium = args.chromium or p.chromium.executable_path
            version = os.popen(f'"{chromium}" --version').read().strip()
            passed = run(p, chromium, root, f"127.0.0.1:{server.server_address[1]}")
        print(f"PASS {len(passed)} export and import checks ({version or 'Chromium'})")
        return 0
    finally:
        server.shutdown()
        shutil.rmtree(root, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
