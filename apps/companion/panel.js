import { PAGES, WORKSPACES } from "./core.js";
import { readingList } from "./reading.js";
import { bindNote, el, onChange, send, wordmark } from "./ui.js";

const $ = (id) => document.getElementById(id);
let current = { state: null, tabs: [] };
let rendering = Promise.resolve();

wordmark($("mark"));
const note = bindNote($("note"));
const reading = readingList($("reading"));
const act = (type, data) =>
  send(type, data).catch(() => ($("status").textContent = "That did not work. Try again."));
const choose = (id) => {
  note.flush();
  return act("workspace", { id, focus: true });
};

function render() {
  rendering = rendering.then(async () => {
    current = await send("view");
    const { state, tabs } = current;
    reading.update(current);
    const focused = document.activeElement?.dataset?.key;
    $("workspaces").replaceChildren(
      ...WORKSPACES.map((w) =>
        el("button", {
          "aria-pressed": String(w.id === state.selected),
          "data-key": `workspace:${w.id}`,
          onclick: () => choose(w.id),
        }, w.name),
      ),
    );
    const mine = tabs.filter((t) => t.workspace === state.selected);
    $("tabs").replaceChildren(
      ...mine.map((t) =>
        el("li", { class: t.active ? "active" : "" },
          el("button", {
            class: "item",
            "data-key": `tab:${t.id}`,
            "aria-current": t.active ? "page" : false,
            onclick: () => act("select", { tabId: t.id }),
            onkeydown: (e) => e.key === "Delete" && act("close", { tabId: t.id }),
          }, t.title),
          el("button", {
            class: "close",
            "aria-label": `Close ${t.title}`,
            "data-key": `close:${t.id}`,
            onclick: () => act("close", { tabId: t.id }),
          }, "×"),
        ),
      ),
    );
    if (!mine.length) $("tabs").append(el("li", { class: "empty" }, "No Ridge tabs open here."));
    $("pages").replaceChildren(
      ...PAGES.filter((p) => p.workspace === state.selected).map((p) =>
        el("li", {},
          el("button", { class: "item", "data-key": `page:${p.ref}`, onclick: () => act("open", { ref: p.ref }) }, p.title),
        ),
      ),
    );
    $("restore").disabled = !state.recent.some((r) => r.startsWith(`${state.selected}/`));
    note.show(state.selected, state.notes[state.selected]);
    if (focused) {
      // A closed tab takes its buttons with it. Keep the keyboard in the sidebar.
      (document.querySelector(`[data-key="${CSS.escape(focused)}"]`) ?? $("new")).focus();
    }
    $("status").textContent = "";
  }).catch(() => {
    // One failed redraw must not stop the ones after it.
    $("status").textContent = "The sidebar could not refresh. It will try again.";
  });
  return rendering;
}

$("collapse").addEventListener("click", () => window.close());
$("new").addEventListener("click", () => act("newTab"));
$("restore").addEventListener("click", () => act("restore"));
document.addEventListener("keydown", (e) => {
  const i = e.altKey && ["Digit1", "Digit2"].indexOf(e.code);
  if (e.altKey && i >= 0) {
    e.preventDefault();
    choose(WORKSPACES[i].id);
  }
});
onChange(render);
render();
