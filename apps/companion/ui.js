// Small shared helpers for the sidebar and the new-tab page.
const GLYPHS = {
  R: ["11110", "10001", "10001", "11110", "10100", "10010", "10001"],
  I: ["11111", "00100", "00100", "00100", "00100", "00100", "11111"],
  D: ["11110", "10001", "10001", "10001", "10001", "10001", "11110"],
  G: ["01110", "10001", "10000", "10111", "10001", "10001", "01110"],
  E: ["11111", "10000", "10000", "11110", "10000", "10000", "11111"],
};

/** The dot-matrix wordmark, drawn locally. */
export function wordmark(host) {
  const ns = "http://www.w3.org/2000/svg";
  const svg = document.createElementNS(ns, "svg");
  svg.setAttribute("viewBox", "0 0 310 70");
  svg.setAttribute("role", "img");
  svg.setAttribute("aria-label", "RIDGE");
  const dot = (x, y, cls) => {
    const c = document.createElementNS(ns, "circle");
    c.setAttribute("cx", x * 10 + 5);
    c.setAttribute("cy", y * 10 + 5);
    c.setAttribute("r", 4);
    if (cls) c.setAttribute("class", cls);
    svg.append(c);
  };
  [..."RIDGE"].forEach((letter, i) =>
    GLYPHS[letter].forEach((row, y) =>
      [...row].forEach((bit, x) => bit === "1" && dot(i * 6 + x, y)),
    ),
  );
  dot(30, 6, "accent");
  host.append(svg);
}

/** Text is always set as text, never as markup. */
export function el(tag, attributes = {}, ...children) {
  const node = document.createElement(tag);
  for (const [name, value] of Object.entries(attributes)) {
    if (name.startsWith("on")) node.addEventListener(name.slice(2), value);
    else if (value !== false) node.setAttribute(name, value === true ? "" : value);
  }
  node.append(...children);
  return node;
}

export const windowId = async () => (await chrome.windows.getCurrent()).id;

export async function send(type, data = {}) {
  const reply = await chrome.runtime.sendMessage({ type, windowId: await windowId(), ...data });
  if (!reply?.ok) throw new Error(`${type} failed`);
  return reply.result;
}

/** Re-render whenever the service worker or another page changes something. */
export function onChange(render) {
  chrome.storage.onChanged.addListener((changes) => {
    if (changes.revision || changes.state || changes.links) render();
  });
}

/**
 * Save a note shortly after typing stops, and at once when the field is left. The field remembers
 * which workspace its text belongs to, so a switch can never file it under the other one.
 */
export function bindNote(textarea) {
  let timer = 0;
  const flush = () => {
    if (!timer) return;
    clearTimeout(timer);
    timer = 0;
    send("note", { id: textarea.dataset.workspace, text: textarea.value });
  };
  textarea.addEventListener("input", () => {
    clearTimeout(timer);
    timer = setTimeout(flush, 300);
  });
  textarea.addEventListener("blur", flush);
  addEventListener("pagehide", flush);
  const show = (workspace, text) => {
    if (textarea.dataset.workspace !== workspace) flush();
    else if (timer || (document.hasFocus() && textarea.matches(":focus"))) return;
    textarea.dataset.workspace = workspace;
    textarea.value = text;
  };
  return { flush, show };
}
