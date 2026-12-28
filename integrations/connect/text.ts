// Turns what others wrote into plain text. One pass over the input, no scripts, no browser.

/** Without control characters, direction changes and characters that show as nothing. */
export function clean(text: string): string {
  return text.replace(/\r\n?/g, "\n")
    .replace(/[^\P{C}\n\t]|[\u00ad\u034f\u115f\u1160\u17b4\u17b5\u180b-\u180f\u2028\u2029\u3164\ufe00-\ufe0f\uffa0]|[\u{e0100}-\u{e01ef}]/gu, "");
}
/** At most `most` characters, never half of one. */
export function short(text: string, most: number): { text: string; cut: boolean } {
  if (text.length <= most) return { text, cut: false };
  const end = /[\ud800-\udbff]/.test(text[most - 1]) ? most - 1 : most;
  return { text: text.slice(0, end), cut: true };
}

const NAMED: Readonly<Record<string, string>> = Object.freeze({
  amp: "&", lt: "<", gt: ">", quot: '"', apos: "'", nbsp: " ", copy: "©", reg: "®", trade: "™", hellip: "…", mdash: "—", ndash: "–",
  lsquo: "‘", rsquo: "’", ldquo: "“", rdquo: "”", laquo: "«", raquo: "»", bull: "•", middot: "·", times: "×", deg: "°", euro: "€", pound: "£",
});
function entities(text: string): string {
  return text.replace(/&(?:#(\d{1,7})|#[xX]([0-9a-fA-F]{1,6})|([a-zA-Z]{2,8}));/g, (all, ten, hex, name) => {
    if (name) return Object.hasOwn(NAMED, name) ? NAMED[name] : all;
    const code = ten ? Number(ten) : parseInt(hex, 16);
    return code > 0 && code <= 0x10ffff && !(code >= 0xd800 && code <= 0xdfff) ? String.fromCodePoint(code) : "";
  });
}

const VOID = new Set(["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"]);
/** Their content is not text for a reader. For the first group it is not even markup. */
const RAW = new Set(["script", "style", "textarea", "xmp", "iframe", "noembed", "noframes"]);
const SKIPPED = new Set([...RAW, "noscript", "template", "svg", "math", "object", "select", "canvas", "audio", "video"]);
/** Their end tag may be left out: the next one of the kind, or the end of what holds them, ends them. */
const LOOSE = new Set(["p", "li", "dt", "dd", "tr", "td", "th"]);
const BLOCK = new Set(["address", "article", "aside", "blockquote", "br", "dd", "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer",
  "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section", "table", "tr", "ul"]);

export interface Page { title: string; text: string; cut: boolean; links: { text: string; address: string }[] }

/** The attributes of one tag. `at` is just after its name; returns where the tag ends. */
function attributes(html: string, at: number): { found: Map<string, string>; end: number } {
  const found = new Map<string, string>();
  const space = (c: string) => c === " " || c === "\n" || c === "\t" || c === "\r" || c === "\f";
  for (;;) {
    while (at < html.length && (space(html[at]) || html[at] === "/")) at++;
    if (at >= html.length) return { found, end: at };
    if (html[at] === ">") return { found, end: at + 1 };
    const from = at++;
    while (at < html.length && !space(html[at]) && !"=/>".includes(html[at])) at++;
    const name = html.slice(from, at).toLowerCase();
    while (at < html.length && space(html[at])) at++;
    let value = "";
    if (html[at] === "=") {
      at++;
      while (at < html.length && space(html[at])) at++;
      const quote = html[at];
      if (quote === '"' || quote === "'") {
        const close = html.indexOf(quote, at + 1);
        const stop = close === -1 ? html.length : close;
        value = html.slice(at + 1, stop);
        at = Math.min(stop + 1, html.length);
      } else {
        const start = at;
        while (at < html.length && !space(html[at]) && html[at] !== ">") at++;
        value = html.slice(start, at);
      }
    }
    if (!found.has(name)) found.set(name, entities(value));
  }
}
function isHidden(found: Map<string, string>): boolean {
  const style = (found.get("style") ?? "").toLowerCase().replace(/\s+/g, "");
  return found.has("hidden") || found.get("aria-hidden")?.toLowerCase() === "true"
    || /(?:^|;)(?:display:none|visibility:hidden|opacity:0(?:\.0+)?(?:;|!|$)|font-size:0(?![.\d]))/.test(style);
}

/** `base` is the page's own address, for relative links. */
export function read(html: string, base: string, most: number): Page {
  const lower = html.toLowerCase();
  const out: string[] = [];
  const links: Page["links"] = [];
  let title = "";
  let inTitle = false;
  let link: { address: string; from: number } | undefined;
  // While skipping: the tag that began it, and how many of the same name are open inside. For a loose
  // one, how many blocks are.
  let skip: { name: string; depth: number } | undefined;
  const say = (text: string) => { if (inTitle) title += text; else if (!skip) out.push(text); };
  const endLink = () => {
    if (!link) return;
    const text = clean(out.slice(link.from).join("")).replace(/\s+/g, " ").trim();
    if (links.length < 50 && text) links.push({ text: short(text, 100).text, address: link.address });
    link = undefined;
  };

  for (let at = 0; at < html.length;) {
    const next = html.indexOf("<", at);
    if (next === -1) { say(entities(html.slice(at)).replace(/\s+/g, " ")); break; }
    if (next > at) say(entities(html.slice(at, next)).replace(/\s+/g, " "));
    if (html.startsWith("<!--", next)) {
      const close = html.indexOf("-->", next + 4);
      at = close === -1 ? html.length : close + 3;
      continue;
    }
    const closing = html[next + 1] === "/";
    let end = next + (closing ? 2 : 1);
    if (!/[a-zA-Z]/.test(html[end] ?? "")) {
      if (closing || html[end] === "!" || html[end] === "?") {
        const close = html.indexOf(">", end);
        at = close === -1 ? html.length : close + 1;
      } else { say("<"); at = next + 1; }
      continue;
    }
    const from = end;
    while (end < html.length && !/[\s/>]/.test(html[end])) end++;
    const name = lower.slice(from, end);
    const { found, end: after } = attributes(html, end);
    at = after;

    if (closing) {
      if (skip && LOOSE.has(skip.name)) {
        if (skip.name === name && skip.depth === 1 || BLOCK.has(name) && !LOOSE.has(name) && --skip.depth === 0) skip = undefined;
      } else if (skip?.name === name && --skip.depth === 0) skip = undefined;
      else if (name === "title") inTitle = false;
      else if (name === "a") endLink();
      else if (name === "td" || name === "th") say(" ");
      if (BLOCK.has(name)) say("\n");
      continue;
    }
    if (skip && LOOSE.has(skip.name) && skip.depth === 1 && (skip.name === name || skip.name === "p" && BLOCK.has(name) && name !== "br")) skip = undefined;
    if (skip) {
      if (LOOSE.has(skip.name) ? BLOCK.has(name) && !LOOSE.has(name) && !VOID.has(name) : skip.name === name) skip.depth++;
      if (!RAW.has(name)) continue;
    } else if (!VOID.has(name) && (SKIPPED.has(name) || isHidden(found))) {
      skip = { name, depth: 1 };
    }
    if (RAW.has(name)) {
      const close = lower.indexOf(`</${name}`, at);
      at = close === -1 ? html.length : close;
      continue;
    }
    if (skip) continue;
    if (name === "title" && !title) inTitle = true;
    if (name === "a") {
      endLink();
      try {
        const address = new URL(found.get("href") ?? "", base);
        if (found.has("href") && address.protocol === "https:" && address.href.length <= 500) link = { address: address.href, from: out.length };
      } catch { /* not an address */ }
    }
    if (name === "li") say("\n- ");
    else if (BLOCK.has(name)) say("\n");
  }
  endLink();
  const lines = clean(out.join("")).split("\n").map((l) => l.replace(/[ \t]+/g, " ").trim());
  const body = short(lines.join("\n").replace(/\n{3,}/g, "\n\n").trim(), most);
  return { title: short(clean(title).replace(/\s+/g, " ").trim(), 200).text, text: body.text, cut: body.cut, links };
}
