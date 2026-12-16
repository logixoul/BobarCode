// Written by BobarCode (bobar-cli). The report_finding tool for streaming reviews.
const prefix = process.env.BOBAR_ID_PREFIX || `R${process.env.BOBAR_ROUND || "1"}`;
const earlier = (process.env.BOBAR_EARLIER_IDS || "").split(",").filter(Boolean);
let n = Math.max(0, (parseInt(process.env.BOBAR_FIRST_N || "1", 10) || 1) - 1);
module.exports = function (pi) {
  pi.registerTool({
    name: "report_finding",
    label: "Report finding",
    description: "Report one review finding to the author. Call it once per finding, as soon as you have checked it; the author starts on it right away. Returns the finding's id.",
    parameters: {
      type: "object",
      properties: {
        severity: { type: "string", enum: ["bug", "risk", "design", "nit"] },
        title: { type: "string", description: "short summary" },
        explanation: { type: "string", description: "what is wrong, why, and what to do instead" },
        refs: { type: "array", items: { type: "string" }, description: "repo-relative path:line locations (may be empty)" },
        previousId: { type: "string", description: "only when repeating an earlier finding: its id, e.g. R1.3; omit otherwise" },
        askUser: { type: "boolean", description: "true only where the user's instructions say they want to decide this kind of finding themselves; omit otherwise" },
      },
      required: ["severity", "title", "explanation"],
    },
    async execute(_toolCallId, p) {
      if (!["bug", "risk", "design", "nit"].includes(p.severity)) throw new Error(`severity must be one of bug, risk, design, nit (got ${JSON.stringify(p.severity)})`);
      const title = String(p.title || "").trim();
      const explanation = String(p.explanation || "").trim();
      if (!title) throw new Error("title must be a non-empty string");
      if (!explanation) throw new Error("explanation must be a non-empty string");
      const previousId = typeof p.previousId === "string" ? p.previousId.trim() : "";
      if (previousId && !earlier.includes(previousId))
        throw new Error(earlier.length === 0
          ? `previousId "${previousId}": there are no earlier findings in round 1; omit previousId`
          : `previousId "${previousId}" does not name an earlier finding (valid: ${earlier.join(", ")})`);
      const refs = Array.isArray(p.refs) ? p.refs.filter((r) => typeof r === "string" && r.trim()).map((r) => r.trim()) : [];
      const finding = { severity: p.severity, title, explanation, refs };
      if (previousId) finding.previousId = previousId;
      if (p.askUser === true) finding.askUser = true;
      n += 1;
      const id = `${prefix}.${n}`;
      return { content: [{ type: "text", text: `Recorded as ${id}.` }], details: { n, finding } };
    },
  });
};
