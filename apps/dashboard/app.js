"use strict";
const $ = (s) => document.querySelector(s),
  el = (t, v) => {
    const a = document.createElement(t);
    a.textContent = v;
    return a;
  };
const groups = [
  "Projects",
  "Systems",
  "Cloud",
  "AI",
  "College",
  "Tools",
  "Personal",
];
const initial = [
  [
    "GitHub|github.com/dashboard",
    "GitLab|gitlab.com",
    "Codeberg|codeberg.org",
    "Pull requests|github.com/pulls",
    "Issues|github.com/issues",
    "Codespaces|github.com/codespaces",
  ],
  [
    "The Rust Book|doc.rust-lang.org/book/",
    "Rustlings|github.com/rust-lang/rustlings",
    "OS in Rust|os.phil-opp.com",
    "Linux manuals|man7.org/linux/man-pages/",
    "Operating systems|pages.cs.wisc.edu/~remzi/OSTEP/",
    "Compiler Explorer|godbolt.org",
  ],
  [
    "Cloudflare|dash.cloudflare.com",
    "AWS|console.aws.amazon.com",
    "Vercel|vercel.com/dashboard",
    "Supabase|supabase.com/dashboard",
  ],
  [
    "ChatGPT|chatgpt.com",
    "Claude|claude.ai",
    "Gemini|gemini.google.com",
    "Hugging Face|huggingface.co",
  ],
  [
    "Classroom|classroom.google.com",
    "Google Drive|drive.google.com",
    "Gmail|mail.google.com",
    "Calendar|calendar.google.com",
  ],
  [
    "MDN|developer.mozilla.org",
    "Python|docs.python.org/3/",
    "C reference|en.cppreference.com/w/c",
    "Go|go.dev/doc/",
    "Docker|docs.docker.com",
    "Stack Overflow|stackoverflow.com",
  ],
  [
    "Spotify|open.spotify.com",
    "LinkedIn|www.linkedin.com",
    "YouTube|www.youtube.com",
    "LeetCode|leetcode.com",
  ],
];
const key = "ridge-preview-v1",
  note = (t) => ($("#notice").textContent = t);
let state = initial.map((g) => ({
    links: g.map((l) => {
      const [a, b] = l.split("|");
      return [a, "https://" + b];
    }),
    tasks: [],
    notes: "",
  })),
  idx = 0;
const validUrl = (u) => {
  try {
    const x = new URL(u);
    return (
      typeof u === "string" &&
      u.length <= 2048 &&
      x.protocol === "https:" &&
      !x.username &&
      !x.password
    );
  } catch {
    return false;
  }
};
function validate(a) {
  if (
    !Array.isArray(a) ||
    a.length !== groups.length ||
    !a.every(
      (g) =>
        g &&
        Object.keys(g).length === 3 &&
        typeof g.notes === "string" &&
        g.notes.length <= 12000 &&
        Array.isArray(g.tasks) &&
        g.tasks.length <= 100 &&
        g.tasks.every(
          (t) =>
            Array.isArray(t) &&
            t.length === 2 &&
            t[0]?.length <= 180 &&
            typeof t[0] === "string" &&
            typeof t[1] === "boolean",
        ) &&
        Array.isArray(g.links) &&
        g.links.length <= 100 &&
        g.links.every(
          (l) =>
            Array.isArray(l) &&
            l.length === 2 &&
            l[0]?.length <= 48 &&
            typeof l[0] === "string" &&
            typeof l[1] === "string" &&
            validUrl(l[1]),
        ),
    )
  )
    throw Error();
  return a;
}
let raw = null,
  locked = false;
try {
  raw = localStorage.getItem(key);
  if (raw !== null) state = validate(JSON.parse(raw));
} catch {
  locked = true;
  note("Storage unavailable or invalid. Export your changes before closing.");
}
function save() {
  try {
    if (locked || localStorage.getItem(key) !== raw) throw Error();
    const next = JSON.stringify(state);
    localStorage.setItem(key, next);
    raw = next;
    note("");
  } catch {
    locked = true;
    note(
      "Local save paused. Export your edits before reloading. Another tab may have changed this workspace.",
    );
  }
}
window.addEventListener("storage", (e) => {
  if (e.key === key && !locked && localStorage.getItem(key) !== raw) {
    locked = true;
    note(
      "Another tab saved changes. Reload to see them or export your work first.",
    );
  }
});
function remove(array, item) {
  const b = el("button", "×");
  b.setAttribute("aria-label", "Remove " + item[0]);
  b.onclick = () => {
    if (confirm("Remove " + item[0] + "?")) {
      array.splice(array.indexOf(item), 1);
      save();
      render();
    }
  };
  return b;
}
function links() {
  const box = $("#links");
  box.replaceChildren();
  const q = $("#q").value.trim().toLowerCase(),
    find = q.startsWith("/");
  state.forEach((g, i) => {
    if (!find && i !== idx) return;
    for (const l of g.links) {
      if (find && !l.join(" ").toLowerCase().includes(q.slice(1))) continue;
      const d = el("div", ""),
        a = el("a", l[0]);
      a.href = l[1];
      a.referrerPolicy = "no-referrer";
      a.append(
        el("span", (find ? groups[i] + " · " : "") + new URL(l[1]).hostname),
      );
      d.append(a, remove(g.links, l));
      box.append(d);
    }
  });
  if (!box.children.length) box.append(el("p", "No matching shortcuts."));
}
function pick(i) {
  idx = i;
  $("#q").value = "";
  $("#task").reset();
  $("#add").reset();
  render();
}
function render() {
  const g = state[idx];
  $("nav").replaceChildren(
    ...groups.map((x, i) => {
      const b = el("button", x);
      b.setAttribute("aria-pressed", String(i === idx));
      b.onclick = () => pick(i);
      return b;
    }),
  );
  links();
  $("#notes").value = g.notes;
  $("#list").replaceChildren();
  for (const t of g.tasks) {
    const d = el("div", ""),
      a = el("label", ""),
      c = el("input", "");
    c.type = "checkbox";
    c.checked = t[1];
    c.onchange = () => {
      t[1] = c.checked;
      save();
      render();
    };
    a.append(c, t[0]);
    d.append(a, remove(g.tasks, t));
    $("#list").append(d);
  }
  const n = g.tasks.filter((t) => t[1]).length;
  $("#count").textContent = n + " / " + g.tasks.length;
  $("progress").max = g.tasks.length || 1;
  $("progress").value = n;
}
$("#notes").oninput = (e) => {
  state[idx].notes = e.target.value;
  save();
};
$("#task").onsubmit = (e) => {
  e.preventDefault();
  const t = $("#todo").value.trim();
  if (state[idx].tasks.length >= 100)
    return note("Limit of 100 tasks per workspace.");
  if (t) {
    state[idx].tasks.push([t, false]);
    e.target.reset();
    save();
    render();
  }
};
$("#add").onsubmit = (e) => {
  e.preventDefault();
  const u = $("#url").value.trim(),
    n = $("#name").value.trim();
  if (!validUrl(u) || !n)
    return note("Use a name and an HTTPS link without credentials.");
  if (state[idx].links.length >= 100)
    return note("Limit of 100 shortcuts per workspace.");
  state[idx].links.push([n, u]);
  e.target.reset();
  $("#q").value = "";
  save();
  render();
};
$("#q").oninput = links;
$("#search").onsubmit = (e) => {
  e.preventDefault();
  const q = $("#q").value.trim();
  if (q.startsWith("/")) $("#links a")?.click();
  else if (q)
    location.href = "https://www.google.com/search?q=" + encodeURIComponent(q);
};
document.onkeydown = (e) => {
  if (e.ctrlKey || e.metaKey) return;
  if (e.altKey && /^[1-7]$/.test(e.key)) {
    e.preventDefault();
    pick(+e.key - 1);
  } else if (e.key === "Escape") {
    $("#q").value = "";
    links();
    $("#q").blur();
  } else if (e.key === "/" && !e.target.matches("input,textarea")) {
    e.preventDefault();
    $("#q").value = "/";
    $("#q").focus();
    links();
  }
};
$("#backup").onclick = () => {
  const a = el("a", "");
  a.href = URL.createObjectURL(
    new Blob([JSON.stringify(state)], { type: "application/json" }),
  );
  a.download = "ridge-local.json";
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1500);
};
$("#restore").onclick = () => $("#file").click();
$("#file").onchange = async (e) => {
  const f = e.target.files[0];
  if (!f) return;
  try {
    if (f.size > 8000000) throw Error();
    const data = validate(JSON.parse(await f.text()));
    if (
      confirm(
        "Replace your local Ridge links, notes and tasks with this backup?",
      )
    ) {
      state = data;
      save();
      render();
    }
  } catch {
    note("Invalid backup. Existing data retained.");
  }
  e.target.value = "";
};
function tick() {
  const d = new Date();
  $("#clock").textContent = d.toTimeString().slice(0, 5);
  $("#date").textContent = d.toLocaleDateString("en-IN", {
    weekday: "short",
    day: "numeric",
    month: "short",
  });
  setTimeout(tick, (60 - d.getSeconds()) * 1000);
}
tick();
render();
