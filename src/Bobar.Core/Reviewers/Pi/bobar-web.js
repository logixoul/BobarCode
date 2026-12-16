// Written by BobarCode (bobar-cli). Web tools for reviewers: web_fetch, and web_search (Brave Search) when a key is set.
const keyEnv = process.env.BOBAR_WEB_SEARCH_ENV || "";
const searchKey = keyEnv ? process.env[keyEnv] || "" : "";
const PART = 40000;
const MAX_BYTES = 5000000;

function htmlToText(html) {
  let s = String(html)
    .replace(/<!--[\s\S]*?-->/g, " ")
    .replace(/<(script|style|noscript|svg|template|iframe|head)\b[\s\S]*?<\/\1>/gi, " ")
    .replace(/<li\b[^>]*>/gi, "\n- ")
    .replace(/<(br|hr)\b[^>]*>/gi, "\n")
    .replace(/<\/(p|div|li|tr|h[1-6]|pre|section|article|header|footer|table|blockquote|dd|dt)>/gi, "\n")
    .replace(/<[^>]+>/g, " ");
  s = s
    .replace(/&nbsp;/g, " ").replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&quot;/g, '"').replace(/&(#39|apos);/g, "'")
    .replace(/&#(\d+);/g, (_, n) => String.fromCodePoint(Number(n)))
    .replace(/&#x([0-9a-f]+);/gi, (_, n) => String.fromCodePoint(parseInt(n, 16)))
    .replace(/&amp;/g, "&");
  return s.replace(/[ \t\f\v\r]+/g, " ").replace(/ *\n */g, "\n").replace(/\n{3,}/g, "\n\n").trim();
}

// Fetches url and hands the response to read; the 30 s timeout also covers reading the body.
async function get(url, headers, read) {
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), 30000);
  try { return await read(await fetch(url, { headers, signal: ctl.signal, redirect: "follow" })); }
  finally { clearTimeout(timer); }
}

// The body as text, at most MAX_BYTES of it.
async function readText(res) {
  const reader = res.body.getReader();
  const chunks = [];
  let size = 0;
  while (size < MAX_BYTES) {
    const { done, value } = await reader.read();
    if (done) break;
    chunks.push(value);
    size += value.length;
  }
  if (size >= MAX_BYTES) reader.cancel().catch(() => {});
  return new TextDecoder().decode(Buffer.concat(chunks).subarray(0, MAX_BYTES));
}

module.exports = function (pi) {
  pi.registerTool({
    name: "web_fetch",
    label: "Fetch web page",
    description: "Fetch a web page (http or https) and return its readable text. Long pages come in parts: call it again with `offset` to read on.",
    parameters: {
      type: "object",
      properties: {
        url: { type: "string" },
        offset: { type: "integer", description: "character offset to continue from (default 0)" },
      },
      required: ["url"],
    },
    async execute(_toolCallId, p) {
      const url = String(p.url || "").trim();
      if (!/^https?:\/\//i.test(url)) throw new Error("url must start with http:// or https://");
      const { res, type, raw } = await get(url, { "User-Agent": "Mozilla/5.0 (compatible; BobarCode reviewer)", Accept: "text/html,text/plain,application/json,*/*;q=0.5" }, async res => {
        if (!res.ok) throw new Error(`HTTP ${res.status} ${res.statusText}`);
        const type = res.headers.get("content-type") || "";
        if (type && !/text|json|xml|javascript/i.test(type)) throw new Error(`not a text page (content-type: ${type})`);
        return { res, type, raw: await readText(res) };
      });
      const text = /html/i.test(type) || /^\s*<(!doctype|html)/i.test(raw) ? htmlToText(raw) : raw;
      const offset = Math.max(0, parseInt(p.offset || 0, 10) || 0);
      const end = offset + PART;
      const more = end < text.length ? `\n\n[${text.length - end} more characters: call web_fetch again with offset ${end}]` : "";
      return { content: [{ type: "text", text: `${res.url}\n\n${text.slice(offset, end)}${more}` }], details: {} };
    },
  });
  if (!searchKey) return;
  pi.registerTool({
    name: "web_search",
    label: "Search the web",
    description: "Search the web (Brave Search). Returns titles, URLs and snippets; read a result with web_fetch.",
    parameters: {
      type: "object",
      properties: {
        query: { type: "string" },
        count: { type: "integer", description: "number of results, 1 to 20 (default 10)" },
      },
      required: ["query"],
    },
    async execute(_toolCallId, p) {
      const q = String(p.query || "").trim();
      if (!q) throw new Error("query must be a non-empty string");
      const count = Math.min(20, Math.max(1, parseInt(p.count || 10, 10) || 10));
      const data = await get(`https://api.search.brave.com/res/v1/web/search?q=${encodeURIComponent(q)}&count=${count}`,
        { Accept: "application/json", "X-Subscription-Token": searchKey }, async res => {
          if (!res.ok) throw new Error(`Brave Search: HTTP ${res.status} ${(await res.text()).slice(0, 300)}`);
          return await res.json();
        });
      const results = (data.web && data.web.results) || [];
      const text = results.length === 0 ? "No results."
        : results.map((r, i) => `${i + 1}. ${htmlToText(r.title || "")}\n   ${r.url}\n   ${htmlToText(r.description || "")}`).join("\n\n");
      return { content: [{ type: "text", text }], details: { results: results.length } };
    },
  });
};
