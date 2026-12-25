// Export and import controls. A file is saved or chosen only when the person asks. Nothing here
// opens an address or fetches anything, and file contents are only ever shown as text.
import { WORKSPACES } from "./core.js";
import { IMPORT_MESSAGES, MAX_BYTES, exportData, fingerprint, planImport, readFile } from "./portable.js";
import { MESSAGES } from "./links.js";
import { el, send } from "./ui.js";

const nameOf = (id) => WORKSPACES.find((w) => w.id === id).name;
const count = (n, word) => `${n} ${word}${n === 1 ? "" : "s"}`;

export function transfer(getView) {
  const status = el("p", { class: "hint transfer-status", role: "status" });
  const say = (text) => (status.textContent = text);
  const panel = el("div", { class: "add-form transfer-panel", hidden: true, role: "group" });
  const exportButton = el("button", {}, "Export…");
  const importButton = el("button", {}, "Import…");
  const file = el("input", { type: "file", accept: ".json,application/json", hidden: true,
    "aria-label": "Reading-list file" });
  let pending = null; // { data, expected } while a preview is on screen

  function close(focus) {
    pending = null;
    panel.hidden = true;
    panel.replaceChildren();
    file.value = "";
    focus?.focus();
  }

  function show(label, ...children) {
    panel.setAttribute("aria-label", label);
    panel.replaceChildren(...children);
    panel.hidden = false;
  }
  // A listener, not `onkeydown`: a property handler that returns false cancels Tab and Enter.
  panel.addEventListener("keydown", (e) => {
    if (e.key !== "Escape") return;
    close(panel.getAttribute("aria-label").startsWith("Export") ? exportButton : importButton);
  });

  exportButton.addEventListener("click", () => {
    say("");
    const view = getView();
    const save = el("button", { class: "primary" }, "Save file");
    save.addEventListener("click", () => {
      const data = exportData(getView().links);
      const blob = new Blob([`${JSON.stringify(data, null, 2)}\n`], { type: "application/json" });
      const address = URL.createObjectURL(blob);
      el("a", { href: address, download: "ridge-reading-list.json" }).click();
      setTimeout(() => URL.revokeObjectURL(address), 30000);
      close(exportButton);
      say("The browser is saving ridge-reading-list.json.");
    });
    show("Export the reading list",
      el("p", {}, `${count(view.links.length, "saved link")} from both workspaces.`),
      el("p", { class: "problem" }, "The file is plain text. Names and address paths can contain private information."),
      ...(view.unreadable
        ? [el("p", { class: "hint" }, `${count(view.unreadable, "unreadable entry")} will not be in the file.`)]
        : []),
      el("div", { class: "actions" }, save, el("button", { onclick: () => close(exportButton) }, "Cancel")));
    save.focus();
  });

  function preview() {
    const plan = planImport(getView().links, pending.data);
    pending.expected = fingerprint(plan);
    const items = plan.add.map((entry) =>
      el("li", {},
        el("bdi", { class: "name" }, entry.label),
        el("strong", { class: "host" }, entry.host),
        el("span", { class: "address" }, entry.url),
        el("span", { class: "hint" }, `into ${nameOf(entry.workspace)}`)));
    const kept = plan.conflicts.map((c) =>
      el("li", {},
        el("span", {}, `${nameOf(c.workspace)}, kept: `, el("bdi", {}, c.kept)),
        el("span", { class: "hint" }, "The file calls it: ", el("bdi", {}, c.offered)),
        el("span", { class: "address" }, c.url)));
    const summary = WORKSPACES.map((w) => `${w.name}: ${plan.add.filter((e) => e.workspace === w.id).length} to add`);
    const cancel = el("button", { onclick: () => close(importButton) }, plan.add.length && !plan.full ? "Cancel" : "Close");
    const confirm = el("button", { class: "primary" }, `Add ${count(plan.add.length, "link")}`);
    confirm.addEventListener("click", commit);
    show("Import preview",
      el("p", {}, summary.join(" · ")),
      el("p", { class: "hint" }, `${count(plan.duplicates, "duplicate")} skipped · ${count(plan.conflicts.length, "conflict")}, kept as they are`),
      ...(plan.full ? [el("p", { class: "problem" }, IMPORT_MESSAGES.full)] : []),
      ...(items.length ? [el("ul", { class: "links preview-list", tabindex: "0", "aria-label": "Links to add" }, ...items)] : []),
      ...(kept.length ? [el("ul", { class: "links preview-list", tabindex: "0", "aria-label": "Conflicts" }, ...kept)] : []),
      el("div", { class: "actions" }, ...(plan.add.length && !plan.full ? [confirm] : []), cancel));
    (plan.add.length && !plan.full ? confirm : cancel).focus();
  }

  async function commit(event) {
    if (!pending) return;
    const button = event.currentTarget;
    button.disabled = true; // one request per confirmation
    say("");
    let reply;
    try {
      reply = await send("importLinks", { data: pending.data, expected: pending.expected });
    } catch {
      button.disabled = false;
      return say(MESSAGES.storage);
    }
    button.disabled = false;
    if (!pending) return; // cancelled while waiting
    if (reply.error === "stale-preview") {
      // Redraw against the list as it is now and ask again.
      await send("view").then((view) => Object.assign(getView(), view));
      preview();
      return say(IMPORT_MESSAGES["stale-preview"]);
    }
    if (reply.error) return say(IMPORT_MESSAGES[reply.error] ?? MESSAGES[reply.error] ?? MESSAGES.storage);
    close(importButton);
    say(`Added ${count(reply.added, "link")}. Nothing was opened.`);
  }

  importButton.addEventListener("click", () => {
    say("");
    close();
    file.click();
  });
  file.addEventListener("change", async () => {
    const [chosen] = file.files;
    if (!chosen) return;
    // The size is checked before a byte is read.
    const result = chosen.size > MAX_BYTES ? { error: "too-big" } : readFile(new Uint8Array(await chosen.arrayBuffer()));
    file.value = "";
    if (result.error) return say(IMPORT_MESSAGES[result.error]);
    pending = { data: result.data };
    preview();
  });

  return {
    elements: [el("div", { class: "actions transfer" }, exportButton, importButton), panel, status, file],
    update(view) {
      const unusable = Boolean(view.broken || view.outdated);
      exportButton.disabled = importButton.disabled = unusable;
      if (unusable) close();
    },
  };
}
