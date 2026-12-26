"""Offline fixture runner. No user-supplied navigation or persistent profiles."""
import argparse
import json
import re
from pathlib import Path
from playwright.sync_api import expect, sync_playwright

ROOT = Path(__file__).resolve().parents[1] / "apps" / "dashboard"


def run(browser, screenshot=None):
    context = browser.new_context(
        offline=True, service_workers="block", accept_downloads=True,
        viewport={"width": 1366, "height": 768},
    )
    try:
        page = context.new_page()
        page.set_default_timeout(4000)
        errors, requests = [], []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("request", lambda req: requests.append(req.url)
                if req.url.startswith(("http:", "https:")) else None)
        page.goto((ROOT / "index.html").as_uri())
        assert page.locator("nav button").count() == 7
        assert page.input_value("#notes") == ""
        if screenshot:
            page.screenshot(path=screenshot, full_page=True)
        page.fill("#notes", "fixture A")
        page.click("nav button:nth-child(2)")
        assert page.input_value("#notes") == ""
        page.fill("#todo", "Read the guide")
        page.press("#todo", "Enter")
        page.check("#list input")
        page.fill("#notes", "fixture B")
        page.fill("#name", "Example")
        page.fill("#url", "https://example.org/")
        page.press("#url", "Enter")
        page.reload()
        assert page.input_value("#notes") == "fixture A"
        page.click("nav button:nth-child(2)")
        assert page.input_value("#notes") == "fixture B"
        assert page.is_checked("#list input")
        page.fill("#q", "/example.org")
        assert page.locator("#links a").count() == 1
        page.press("#q", "Escape")
        with page.expect_download() as export:
            page.click("#backup")
        data = export.value.path().read_bytes()
        assert json.loads(data)[1]["notes"] == "fixture B"
        page.fill("#notes", "changed")
        page.on("dialog", lambda dialog: dialog.accept())
        page.set_input_files("#file", {"name": "fixture.json", "mimeType": "application/json", "buffer": data})
        # Locator assertions run outside the page, so the dashboard's CSP (no eval) still holds.
        expect(page.locator("#notes")).to_have_value("fixture B")
        page.fill("#name", "Bad link")
        page.fill("#url", "javascript:alert(1)")
        page.press("#url", "Enter")
        assert "HTTPS" in page.inner_text("#notice")
        page.set_input_files("#file", {"name":"bad.json","mimeType":"application/json","buffer":b"[]"})
        expect(page.locator("#notice")).to_have_text(re.compile(r"^Invalid backup"))
        assert page.input_value("#notes") == "fixture B"
        other = context.new_page()
        other.goto((ROOT / "index.html").as_uri())
        other.fill("#notes", "other writer")
        expect(page.locator("#notice")).to_have_text(re.compile(r"^Another tab"))
        page.fill("#notes", "must not overwrite")
        other.reload()
        assert other.input_value("#notes") == "other writer"
        other.close()
        for width in [375, 768, 1024, 1920]:
            page.set_viewport_size({"width": width, "height": 900})
            assert page.evaluate("document.documentElement.scrollWidth <= innerWidth"), width
        assert not errors, errors
        assert not requests, requests
    finally:
        context.close()


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Assertions required. Remove -O.")
    parser = argparse.ArgumentParser()
    parser.add_argument("--chromium", help="Absolute path to a trusted local Chromium executable")
    parser.add_argument("--screenshot", help="Optional local PNG of the empty fixture")
    args = parser.parse_args()
    with sync_playwright() as p:
        browser = p.chromium.launch(executable_path=args.chromium, chromium_sandbox=True)
        try:
            run(browser, args.screenshot)
            run(browser)
            print(f"PASS Chromium {browser.version}, two clean contexts, four widths, no page HTTP requests")
        finally:
            browser.close()
