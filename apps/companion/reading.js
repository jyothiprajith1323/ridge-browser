// The reading list as shown on both the new-tab page and the sidebar. All saved text is inert.
import { WORKSPACES } from "./core.js";
import { MAX_LABEL, MAX_URL, MESSAGES, parseLink, readLinks } from "./links.js";
import { transfer } from "./transfer.js";
import { el, send } from "./ui.js";

/**
 * Open a saved link. This is the only place an outside address is opened, it needs a person's
 * action, and it takes an id: the address is read from storage and checked again. The tab is
 * ordinary. Ridge does not record it, so it is never listed, closed or reopened.
 */
export async function openSaved(id) {
  const { links } = readLinks((await chrome.storage.local.get("links")).links);
  const link = links.find((l) => l.id === id);
  if (!link) return false;
  await chrome.tabs.create({ url: link.url });
  return true;
}

export function readingList(host) {
  let view = { links: [], state: { selected: WORKSPACES[0].id }, removed: null };
  let renaming = null; // { id, rev, draft }
  let workspaceChosen = false;
  let wantUndo = false; // the button may appear only with the next redraw

  const status = el("p", { class: "message", role: "status" });
  const say = (text) => (status.textContent = text);

  /** Returns true when the change was made. */
  async function change(type, data) {
    say("");
    try {
      const { error } = await send(type, data);
      if (error) say(MESSAGES[error] ?? MESSAGES.storage);
      return !error;
    } catch {
      say(MESSAGES.storage);
      return false;
    }
  }

  const add = el("button", { class: "add", "aria-expanded": "false" }, "Add link");
  const url = el("input", { id: "link-url", type: "text", autocomplete: "off", spellcheck: "false",
    maxlength: MAX_URL + 1, placeholder: "https://example.org/page", "aria-describedby": "link-preview link-warning" });
  const label = el("input", { id: "link-label", type: "text", autocomplete: "off", maxlength: MAX_LABEL });
  const workspace = el("select", { id: "link-workspace" },
    ...WORKSPACES.map((w) => el("option", { value: w.id }, w.name)));
  const preview = el("div", { id: "link-preview", class: "parsed", "aria-live": "polite" });
  const save = el("button", { class: "primary" }, "Save");
  const cancel = el("button", {}, "Cancel");
  const form = el("div", { class: "add-form", role: "group", "aria-label": "Add a link", hidden: true },
    el("label", { for: "link-url" }, "Link"), url,
    preview,
    el("label", { for: "link-label" }, "Name"), label,
    el("label", { for: "link-workspace" }, "Workspace"), workspace,
    el("p", { id: "link-warning", class: "hint" }, "The path can contain private information. It is stored unencrypted."),
    el("div", { class: "actions" }, save, cancel));

  function showParsed() {
    const parsed = parseLink(url.value);
    if (!url.value) return preview.replaceChildren();
    if (!parsed.ok) {
      return preview.replaceChildren(el("p", { class: "problem" }, MESSAGES[parsed.error]));
    }
    preview.replaceChildren(
      el("p", {}, "Host ", el("strong", { class: "host" }, parsed.host)),
      el("p", { class: "hint" }, "Will save ", el("span", { class: "address" }, parsed.url)),
      ...(parsed.dropped.length
        ? [el("p", { class: "problem" }, `The ${parsed.dropped.join(" and ")} will not be saved.`)]
        : []),
    );
  }

  function toggle(open) {
    form.hidden = !open;
    add.setAttribute("aria-expanded", String(open));
    url.value = label.value = "";
    workspaceChosen = false;
    workspace.value = view.state.selected;
    preview.replaceChildren();
    say("");
    (open ? url : add).focus();
  }

  async function submit() {
    if (await change("addLink", { url: url.value, label: label.value, workspace: workspace.value })) {
      const where = WORKSPACES.find((w) => w.id === workspace.value).name;
      toggle(false);
      say(`Saved to ${where}. Nothing was opened.`);
    }
  }

  add.addEventListener("click", () => toggle(form.hidden));
  save.addEventListener("click", submit);
  cancel.addEventListener("click", () => toggle(false));
  url.addEventListener("input", showParsed);
  workspace.addEventListener("change", () => (workspaceChosen = true));
  form.addEventListener("keydown", (e) => {
    if (e.key === "Escape") toggle(false);
    else if (e.key === "Enter" && e.target.tagName === "INPUT") submit();
  });

  const list = el("ul", { class: "links" });
  const notice = el("p", { class: "problem" });
  const undo = el("button", { class: "quiet" });
  undo.addEventListener("click", async () => {
    if (await change("undoRemove")) {
      say("Restored.");
      add.focus();
    }
  });

  function row(link) {
    const data = { id: link.id, rev: link.rev };
    const key = (name) => `${name}:${link.id}`;
    const where = el("strong", { class: "host" }, link.host);
    if (renaming?.id === link.id) {
      const input = el("input", { type: "text", maxlength: MAX_LABEL, "aria-label": `New name for ${link.host}`, "data-key": key("name") });
      input.value = renaming.draft;
      input.addEventListener("input", () => (renaming.draft = input.value));
      const stop = () => {
        renaming = null;
        draw();
        list.querySelector(`[data-key="${key("rename")}"]`)?.focus();
      };
      const done = async () => {
        // The revision is the one that was on screen when renaming began.
        if (await change("renameLink", { id: link.id, rev: renaming.rev, label: renaming.draft })) stop();
      };
      input.addEventListener("keydown", (e) => {
        if (e.key === "Enter") done();
        else if (e.key === "Escape") stop();
      });
      return el("li", {}, where, input,
        el("div", { class: "actions" },
          el("button", { onclick: done, "data-key": key("save") }, "Save name"),
          el("button", { onclick: stop, "data-key": key("stop") }, "Cancel")));
    }
    const other = WORKSPACES.find((w) => w.id !== link.workspace);
    const button = (name, text, spoken, onclick) =>
      el("button", { "data-key": key(name), "aria-label": `${spoken} ${link.label}, ${link.host}`, onclick }, text);
    return el("li", {},
      el("bdi", { class: "name" }, link.label),
      where,
      el("span", { class: "address" }, link.url),
      el("div", { class: "actions" },
        button("open", "Open", "Open in a new tab:", async () => {
          if (!(await openSaved(link.id))) say(MESSAGES.stale);
        }),
        button("rename", "Rename", "Rename", () => {
          renaming = { id: link.id, rev: link.rev, draft: link.label };
          draw();
          list.querySelector(`[data-key="${key("name")}"]`)?.focus();
        }),
        button("move", `To ${other.name}`, `Move to ${other.name}:`, async () => {
          if (await change("moveLink", { ...data, workspace: other.id })) {
            say(`Moved to ${other.name}.`);
            add.focus();
          }
        }),
        button("remove", "Remove", "Remove", async () => {
          if (!(await change("removeLink", data))) return;
          wantUndo = true;
          focusUndo();
        })));
  }

  function focusUndo() {
    if (!wantUndo || undo.hidden) return;
    wantUndo = false;
    undo.focus();
  }

  function draw() {
    const focused = list.contains(document.activeElement) ? document.activeElement.dataset.key : null;
    const mine = view.links.filter((l) => l.workspace === view.state.selected);
    if (renaming && !mine.some((l) => l.id === renaming.id)) renaming = null;
    list.replaceChildren(...mine.map(row));
    if (!mine.length) list.append(el("li", { class: "empty" }, "No saved links in this workspace."));
    if (focused) (list.querySelector(`[data-key="${CSS.escape(focused)}"]`) ?? add).focus();
    undo.hidden = !view.removed;
    undo.textContent = view.removed ? `Undo remove: ${view.removed.label}` : "";
    notice.textContent = view.outdated
      ? MESSAGES.outdated
      : view.broken
      ? MESSAGES.unreadable
      : view.unreadable ? `${view.unreadable} saved entries cannot be read. They are kept, not shown.` : "";
    notice.hidden = !notice.textContent;
    add.disabled = Boolean(view.broken || view.outdated);
    focusUndo();
  }

  const files = transfer(() => view);
  host.append(
    el("div", { class: "row" }, el("h2", { id: "links-h" }, "Reading list"), add),
    form, status, notice, list, undo, ...files.elements,
  );

  return {
    update(next) {
      // A background script from an earlier version does not know about links.
      const outdated = !Array.isArray(next.links);
      view = outdated ? { ...next, links: [], outdated } : next;
      if (!workspaceChosen) workspace.value = view.state.selected;
      draw();
      files.update(view);
    },
  };
}
