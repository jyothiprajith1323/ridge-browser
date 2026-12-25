import { PAGES, WORKSPACES, search } from "./core.js";
import { openSaved, readingList } from "./reading.js";
import { bindNote, el, onChange, send, windowId, wordmark } from "./ui.js";

const $ = (id) => document.getElementById(id);
let state = null;
let links = [];
let results = [];
let cursor = 0;

wordmark($("mark"));
const note = bindNote($("note"));
const reading = readingList($("reading"));
const choose = (id) => {
  note.flush();
  return send("workspace", { id });
};
const openPage = (ref) => send("open", { ref, reuse: true });

async function activate(result) {
  if (!result) return;
  if (result.kind === "page") return openPage(result.ref);
  if (result.kind === "link") return openSaved(result.id);
  await choose(result.workspace);
  $("q").value = "";
  showResults();
  if (result.kind === "note") $("note").focus();
}

function showResults() {
  const query = $("q").value;
  results = state ? search(query, state, links) : [];
  cursor = Math.min(cursor, Math.max(results.length - 1, 0));
  $("results").replaceChildren(
    ...results.map((r, i) =>
      el("li", { id: `result-${i}`, role: "option", "aria-selected": String(i === cursor), onclick: () => activate(r) },
        el("strong", {}, r.title), el("span", {}, r.detail)),
    ),
  );
  if (query.trim() && !results.length) {
    $("results").append(el("li", { class: "empty" }, "Nothing local matches."));
  }
  $("q").setAttribute("aria-expanded", String(results.length > 0));
  if (results.length) $("q").setAttribute("aria-activedescendant", `result-${cursor}`);
  else $("q").removeAttribute("aria-activedescendant");
}

async function render() {
  const view = await send("view");
  ({ state, links } = view);
  reading.update(view);
  $("workspaces").replaceChildren(
    ...WORKSPACES.map((w) =>
      el("button", { "aria-pressed": String(w.id === state.selected), onclick: () => choose(w.id) }, w.name),
    ),
  );
  $("pages").replaceChildren(
    ...PAGES.filter((p) => p.workspace === state.selected).map((p) =>
      el("li", {},
        el("button", { class: "item card", onclick: () => openPage(p.ref) },
          el("strong", {}, p.title), el("span", {}, p.summary))),
    ),
  );
  note.show(state.selected, state.notes[state.selected]);
  showResults();
}

$("q").addEventListener("input", () => {
  cursor = 0;
  showResults();
});
$("q").addEventListener("keydown", (e) => {
  if (e.key === "ArrowDown" || e.key === "ArrowUp") {
    e.preventDefault();
    const step = e.key === "ArrowDown" ? 1 : -1;
    cursor = (cursor + step + results.length) % (results.length || 1);
    showResults();
  } else if (e.key === "Enter") {
    activate(results[cursor]);
  } else if (e.key === "Escape") {
    $("q").value = "";
    showResults();
  }
});
document.addEventListener("keydown", (e) => {
  const i = ["Digit1", "Digit2"].indexOf(e.code);
  if (e.altKey && i >= 0) {
    e.preventDefault();
    choose(WORKSPACES[i].id);
  } else if (e.key === "/" && !["INPUT", "TEXTAREA"].includes(document.activeElement.tagName)) {
    e.preventDefault();
    $("q").focus();
  } else if (e.key.length === 1 && e.key !== " " && !e.ctrlKey && !e.metaKey && !e.altKey
    && document.activeElement === document.body) {
    // Typing starts a search. The box is not focused until then: a blinking caret costs idle CPU.
    $("q").focus();
  }
});
// Asked for in advance: opening the panel must follow the click without waiting for anything.
const here = await windowId();
$("sidebar").addEventListener("click", () => chrome.sidePanel.open({ windowId: here }));
onChange(render);
await render();
