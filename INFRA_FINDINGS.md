# Infra findings: models, providers, prices, CLI behaviour

Carried over from Fractory (`D:\Fractory\docs\interfaces.md` and `docs\decisions-todo.md`, 2026-11-07…10). Verified on Windows 11 with Claude Code 2.1.251 and Pi 1.5.0. Each item is **verified** (seen in real calls), **doc** (read from docs or source) or **unverified**. CLI flags change between versions: re-check `claude --help` / `pi --help` after upgrades, and keep this file current when you learn something new.

## 1. Models and prices

All prices are USD per 1M tokens. A cached input is a subset of input.

| Shorthand | Provider / model id | Input | Output | Cache read | Cache write | Source, checked |
|---|---|---|---|---|---|---|
| `ds` | `lithos/deepseek-ai/DeepSeek-V4.1-Flash-ultra` | 0.35 | 1.40 | 0.007 | none exists | lithosai.com/pricing "Ultra" tier, **early-access discount** (the page also shows $2.80 output, probably the undiscounted price); not checked in the console. 2026-11-10 |
| `sol` | `openrouter/openai/gpt-6.2-sol` | 2 | 10 | 0.10 | 2.50 | User-stated: same price as 6.1 Sol (6.1 rates came from the Pi 1.5.0 catalog + third-party trackers). **Not in Pi 1.5.2's catalog** (even after `pi update --models`), so `Config/providers.json` declares it (now under `openrouter`). **verified** (smoke 2026-11-19: id accepted, Pi reports thinking medium -> medium, 14 s); price **not checked on openai.com**. Standard service tier, for prompts ≤ 272k. OpenRouter 2026-11-20: same price (2 / 10 / 0.10 / 2.50), 5 s smoke, cache read on the first turn. 2026-11-19 |
| | `openai/gpt-6.1-sol` | 2 | 10 | 0.10 | 2.50 | Previous `sol`. Pi 1.5.0 catalog + third-party trackers (pricepertoken.com, getdeploying.com); not checked on openai.com. 2026-11-10 |
| `hydrogen` | `openrouter/google/gemini-4-hydrogen` | 1.50 | 7.50 | 0.075 | none | Released 2026-11-12. Third-party coverage (datastudios.org, mindstudio.ai, felloai.com) agrees; **not checked on Google's pricing page**. Flat across the 1M window. Standard tier (Batch/Flex half, Priority $2.70/$13.50). **Not in Pi 1.5.2's catalog** (even after `pi update --models`), so `Config/providers.json` declares it (now under `openrouter`). **verified** (smoke 2026-11-19: id accepted, Pi reports thinking medium -> medium, 8 s, 6.5k in / 0.5k out, $0.013, no cache read on a single turn); price **not checked on Google's pricing page**. OpenRouter 2026-11-20: same price, 10 s smoke, some cache read (576 tokens) on a single turn. 2026-11-19 |
| `qwen4` | `openrouter/qwen/qwen4-max` | 1.425 | 4.275 | 0.07125 | | OpenRouter 2026-11-20: served only by Alibaba (its maker) at these rates, 5% under Together; smoke 17 s, 5.1k cache read, Pi reports high -> high. Previously on Together: together.ai/pricing list price. A **promo** of $1.05 / $3.15 / $0.0525 cached runs until 2026-11-23 and isn't in the table. Released 2026-11-15; the model page still shows a "launching soon" banner. **Not in Pi 1.5.2's catalog**, so `Config/providers.json` declares it. **verified** (smoke 2026-11-20: endpoint live, id accepted, Pi reports thinking high -> high, 9 s, 2.7k in + 3.8k cache read / 0.4k out, $0.006, so caching works on a single turn); price **not checked against an invoice**. 2026-11-20 |
| `glm` | `openrouter/z-ai/glm-5.3` | 1.40 | 4.40 | 0.26 | | OpenRouter 2026-11-20, pinned to Z.AI then Together (same price at both; about 50 other hosts, some fp4 at $0.07 input): smoke 19 s, served by Z.AI (checked via `GET /api/v1/generation?id=`), 6.8k cache read, high -> high. Previously on Together: together.ai pricing + model page (2026-11-09, which also showed a "launching soon" banner); Pi 1.5.2's Together catalog agrees. In Pi's catalog, so no `models.json` entry. **verified** (smoke 2026-11-20: Pi reports thinking high -> high, 8 s, 2.1k in + 6.3k cache read / 0.6k out, $0.007); price **not checked against an invoice**. 2026-11-20 |
| | `together/MiniMaxAI/MiniMax-M3` | 0.30 | 1.20 | 0.06 | | Pi 1.5.2's Together catalog only (same as MiniMax's own API and OpenRouter there); **not checked on together.ai**. In Pi's catalog, so no `models.json` entry. **Broken:** smoke 2026-11-20 got 400 `endpoint_not_configured` ("Endpoint has no deployments configured for routing"): Together lists the model but doesn't serve it. 2026-11-20 |
| `terra` | `openrouter/openai/gpt-6.1-terra` | 1 | 5 | 0.05 | 1.25 | Pi 1.5.2's catalog + third-party coverage (benchlm.ai, apimaster.ai) agree; **not checked on openai.com**. ≤ 272k input; above that $2 / $7.50. In Pi's catalog, so no `models.json` entry. **verified** (smoke 2026-11-20: Pi reports thinking medium -> medium, 13 s, 3.4k cache read / 0.3k out, $0.004). OpenRouter 2026-11-20: same price, 14 s smoke, 5.8k cache read. 2026-11-20 |
| `luna` | `openrouter/openai/gpt-6-luna` | 0.10 | 0.50 | 0.01 | 0.125 | Pi 1.5.2's catalog + third-party coverage (morphllm.com, getnadir.com, licenseware.io) agree; **not checked on openai.com**. ≤ 272k input; above that $0.20 / $0.75. There is no GPT-6.1 Luna (as of 2026-11-20, third-party). In Pi's catalog, so no `models.json` entry. Direct smoke 2026-11-20 was refused with "organization has reached its configured enforced spend limit". **verified** via OpenRouter (smoke 2026-11-20: 10 s, 7.8k cache read / 0.3k out, $0.0005, Pi reports thinking medium -> medium). OpenRouter 2026-11-20: same price. 2026-11-20 |
| `neon` | `openrouter/google/gemini-4-neon` | 3 | 15 | 0.15 | none | Released 2026-11-18. Third-party coverage (eesel.ai, sandbase.ai, ofox.ai, casrai.org) agrees on id and price; one outlier gives $0.075 cached. **Not checked on Google's pricing page.** Flat across the 1M window. Paid tier only. **Not in Pi 1.5.2's catalog**, so `Config/providers.json` declares it (now under `openrouter`). **verified** (smoke 2026-11-20: id accepted, Pi reports thinking medium -> medium, 14 s, 6.4k in / 0.6k out, $0.028, no cache read on a single turn, like Hydrogen). OpenRouter 2026-11-20: same price, 14 s smoke. 2026-11-20 |
| `opus` | `anthropic/claude-opus-5-6` | 4 | 20 | 0.20 | 8 (1-hour rate) | platform.claude.com model page. Matters only for extra usage (see §2). Pinned as `claude-code/claude-opus-5-6` because the CLI's `opus` alias picks its own version (it gave Opus 5.5 in every run up to 2026-12-16). **verified** (smoke `-RealOpus` 2026-12-25, effort low: id accepted by Claude Code 2.1.330, 7 s, found the planted bug). 2026-12-25 |
| | `anthropic/claude-opus-5` | 5 | 25 | 0.50 | 10 (1-hour rate) | Reproduced from Claude Code's `total_cost_usd`; not checked on anthropic.com. Matters only for extra usage (see §2). 2026-11-10 |
| | `anthropic/claude-haiku-4-5-20251001` | 1 | 5 | 0.10 | 2 | Same source. Claude Code makes small background Haiku calls, which also count as extra usage. |
| | `lithos/deepseek-ai/DeepSeek-V4.1-Flash` (base tier) | 0.15 | 0.60 | | | Lithos pricing page; not used yet. |
| | `baseten/deepseek-ai/DeepSeek-V4.1-Flash-1017-Fast` | 0.60 | 2.40 | 0.014 | | Baseten `GET https://inference.baseten.co/v1/models` (`pricing` field). 2026-11-09 |
| | `baseten/deepseek-ai/DeepSeek-V4.1-Flash-1017` | 0.30 | 1.20 | 0.007 | | Pi 1.5.0 Baseten catalog (half the Fast price). 2026-11-10 |
| | `baseten/zai-org/GLM-5.3-Flash` | 0.15 | 0.50 | 0.03 | | Baseten `/v1/models`. 2026-11-09 |
| | `together/deepseek-ai/DeepSeek-V4.1-Flash(-1017)` | 0.30 | 1.20 | 0.006 | | together.ai/pricing. 2026-11-07 |

Pricing notes:
- **Vendor cost fields are wrong or misleading, so compute cost from tokens × this table.**
  - Pi's `usage.cost` used Pi's own catalog guess for Together ($3/$15, ten times the real price).
  - Pi's vendor cost for Sol was exactly 2× the standard rates, because the OpenAI project's default service tier was "fast" (priority). The user switched it to Standard on 2026-11-10.
- **Claude on the Pro subscription costs nothing per call.** Extra usage ("overage", see §2) is billed at API rates.
  - Usage doesn't split 5-minute from 1-hour cache writes, so the 1-hour rate (2× input) is an upper bound; 5-minute writes cost 1.25× input.
  - Claude Code reports usage once per invocation, so an invocation that touched overage at any point counts entirely as overage.
- **Baseten reasoning tokens are included in `completion_tokens`** (and Pi's `usage.output`), so tokens × price already covers them. **verified** (probe). Billing was inferred, not checked against an invoice.

## 2. Claude Code (`claude -p`)

**Executable:** `C:\Users\<u>\.local\bin\claude.exe`, a native binary (not an npm shim).

**Read-only invocation:** **verified**
```
claude -p --output-format stream-json --verbose --model <opus|haiku|…> --effort <low|medium|high|xhigh|max>
  --session-id <uuid>          (fresh, id we choose)  |  -r <uuid>  (resume; same id kept)
  --tools Read,Grep,Glob --permission-mode dontAsk
  --setting-sources ""         (no user/project settings, no CLAUDE.md, including the global one; auth still works)
  --strict-mcp-config          (no MCP servers)
  --add-dir <dir>              (lets Read reach files outside the cwd; otherwise denied)
  --json-schema '<schema>'     (structured output → result.structured_output; result.result has the same JSON as a string)
  [--no-session-persistence]
  < prompt on stdin
```

**Auth and env:**
- `--verbose` is required with `stream-json` in `-p` mode.
- **Never `--bare`.** It forces `ANTHROPIC_API_KEY` auth and ignores the subscription login.
- Delete `ANTHROPIC_API_KEY`, `ANTHROPIC_BASE_URL`, `ANTHROPIC_AUTH_TOKEN` from the child env. Auth still works without them. **verified**
- `system/init.apiKeySource == "none"` means the subscription login is in use. Assert it.

**Stream:** `system/init` → `rate_limit_event` → `assistant`* / `user`* (tool results) → `result`.
- **Resolved model:** `system/init.model` (e.g. `claude-opus-5`), plus the keys of `result.modelUsage`, which also include background Haiku calls.
- **Effort is not echoed anywhere**, so log the requested value.
- **Usage:** `result.usage` (`input_tokens`, `cache_creation_input_tokens`, `cache_read_input_tokens`, `output_tokens`) and `modelUsage` per model.

**Quota and extra usage:**
- Every call emits an early `rate_limit_event`. `rate_limit_info` carries:
  - `status` (`allowed`, `allowed_warning`, `rejected`);
  - `resetsAt` (epoch **seconds**);
  - `rateLimitType`;
  - `unifiedWindows.{five_hour,seven_day}.utilization` (0–1).
- Once relevant, it also carries `overageStatus`, `isUsingOverage`, `overageResetsAt` and `overageDisabledReason`.
- `status:"rejected", overageStatus:"allowed", isUsingOverage:true` means it keeps working on extra usage at API rates. **verified** 2026-11-10
- `overageStatus:"rejected"` (e.g. `overageDisabledReason:"org_level_disabled_until"`, the monthly cap) ends the call with an `is_error` result ("You've hit your monthly spend limit …"). **verified**
- Also treat as quota: `is_error` with `api_error_status` 429, or result text matching `/usage limit|rate limit|limit reached/i`. Never retry a Claude quota error.

**Gotchas:**
- Claude cites absolute paths as well as relative ones; normalize them to repo-relative.
- BobarCode smoke, 2026-11-17 (Claude Code 2.1.251): `--model haiku --effort low` with `--json-schema` and `--setting-sources ""` resolved to `claude-haiku-4-5-20251001`, `apiKeySource` was `"none"`, and `result.structured_output` held the findings. One review of a 5-line diff: 13 s, ~32k cache-read tokens (Claude Code's own system prompt). **verified**
- Its built-in system prompt includes env info and git status.
- **Images (discussion attachments):** `Read` returns an image to the model for the extensions `png, jpg, jpeg, gif, webp` (the set in Claude Code 2.1.332's bundle; other files are read as text). It needs the file inside a working dir: `--add-dir <run dir>` covers `<run>/attachments/`. **doc** (bundle strings, 2026-11-26)
- **Web tools:** `--tools Read,Grep,Glob,WebSearch,WebFetch --allowedTools WebSearch,WebFetch --permission-mode dontAsk` (or `--tools WebSearch,WebFetch` alone, for a discussion without a folder). They're pre-approved with `--allowedTools` because `dontAsk` denies a tool that would ask for permission. BobarCode smoke `-Web`, 2026-11-25 (VS Code's bundled Claude Code 2.1.332, `--model haiku`, resolved `claude-haiku-5-5`): one successful `WebSearch` and one successful `WebFetch` (tool_use matched to a non-error tool_result), structured output intact. **verified** Not checked: whether the tools are denied without `--allowedTools`. WebSearch is part of the subscription, so BobarCode doesn't count or price it.

## 3. Pi (`pi --mode json`)

**`models.json` is generated** since 2026-12-25 from the providers in config (spec §4; ours: `src/Bobar.Core/Config/providers.json`). Where these notes say to add or change a `models.json` entry, do it there. OpenRouter host pinning is now `extraBody.provider`, which Pi merges into the request (`samplingParams`), instead of `compat.openRouterRouting`: the same field. An invalid `models.json` makes Pi ignore the whole file. **doc** (Pi 1.5.2 source)

**Executable:** `C:\Users\<u>\AppData\Roaming\npm\pi.cmd`, an npm shim for `node …\@earendil-works\pi-coding-agent\dist\bundle\cli.js`. Spawn `node` + that JS directly; going through `cmd.exe` mangles arguments.

**Read-only invocation:** **verified**
```
pi --mode json --provider <p> --model <id> --thinking <off|minimal|low|medium|high|xhigh|max>
  --no-extensions --no-skills --no-prompt-templates --no-mcp --no-context-files
  --tools read,grep,find,ls
  --session-dir <dir>  [--session <id>]  (resume by full/partial id)  |  --no-session
  < prompt on stdin
env: PI_CODING_AGENT_DIR=<our own agent dir>, plus the provider key
```
- **Resume:** `--session <id>` with an id that isn't in the session dir prints `No session found matching '<id>'` and exits 1, before any model call (from Pi 1.5.x's `main.js`, not run). A session recorded under another cwd triggers an interactive "fork it?" prompt; BobarCode always resumes from the same snapshot path, so that doesn't arise.

- **Custom tools (used for streaming findings, `report_finding`):** Pi's own extension API (`pi.registerTool`, documented in Pi's `docs/extensions.md`) works with the read-only flags above. Adding `-e <file.js> --tools read,grep,find,ls,report_finding` to them loaded the extension despite `--no-extensions` (explicit `-e` paths still load). On `session_start`, `pi.getActiveTools()` was exactly `["read","grep","find","ls","report_finding"]`. That was Pi 1.5.2, with no model call: the probe ran without an API key. **verified** The extension can be a plain CommonJS `.js` file with no npm dependencies (`module.exports = function (pi) {…}`; JSON Schema `parameters` instead of TypeBox). A real model calls it: DeepSeek V4.1 Flash Ultra (ds, Lithos) called `report_finding` and ended with `DONE` as the prompt asks. **verified** (2026-11-20 smoke). The calls show up as `tool_execution_end` with `result.details` intact.
- **When reviewers report (2026-11-20, same ~600-line diff each time):** **verified** (one run per row)
  | reviewer | prompt | review | first report | all reports |
  |---|---|---|---|---|
  | ds | "as soon as you have checked it" | 173 s | 91% | 91–98% |
  | ds | stronger: "one problem at a time… never collect findings for the end" | 143 s | 88% | 88–99% |
  | sol (medium) | stronger | 104 s | 24% | evenly spread, 24–98% (11 findings) |
  | sol (medium) | "as soon as you have checked it" (shipped) | 100 s | 20% | evenly spread, 20–98% (10 findings) |

  ds explores first and writes everything up at the end, whatever the prompt says. Sol reports as it goes, with either prompt. The stronger wording was only a canary, to see whether any model reports early. It isn't shipped, because pushing for speed risks findings reported before they're checked, and those can't be taken back.

- **Web tools (`bobar-web.js`, loaded with `-e` on every call):** `web_fetch` (Node's built-in `fetch`, HTML → text, 40k-character parts with an `offset`) and, when the env var named by `BOBAR_WEB_SEARCH_ENV` holds a key, `web_search` (Brave Search API: `GET https://api.search.brave.com/res/v1/web/search?q=…&count=…`, header `X-Subscription-Token`, results in `web.results[]` as `{title, url, description}` with `<strong>` tags in the text). The key comes from keys.env (`webSearch.env` in config, default `BRAVE_API_KEY`) and is added to every Pi child's env. BobarCode smoke `-Web`, 2026-11-25 (ds, Lithos): `web_search` ×1 and `web_fetch` ×2, all successful, with search priced into the cost. **verified** Brave pricing (2026, from Brave's API page and third-party summaries): $5 per 1,000 searches, with $5 of free credit a month (about 1,000 searches); it needs a card. **doc**
- **Images (discussion attachments):** Pi's `read` detects an image by content (jpg, png, gif, webp, bmp), auto-resizes it, and returns it as an image block. If the model's `input` (in its catalog entry or our `models.json`) lacks `"image"`, the tool result says "[Current model does not support images. The image will be omitted from this request.]" and the provider never sees it. So our `models.json` declaration is the gate. **doc** (Pi 1.5.2 `core/tools/read.js`, 2026-11-26)
- **Finding Pi on this machine:** Node is managed by fnm, so `pi.cmd` lives in a per-shell `fnm_multishells\<id>` folder on PATH. A shell without fnm's PATH (e.g. some agent shells) can't find Pi.

**Prompts and isolation:**
- **Never pass prompts as `@file`.** Pi wraps the file in `<file>` tags, and the model treated the instructions as untrusted content: it refused, calling it prompt injection. Use stdin, which arrives as a plain user message. **verified**
- **Isolated agent dir:** `PI_CODING_AGENT_DIR` pointing at our own dir keeps your personal Pi config out of it. Pi creates an empty `auth.json` there and does **not** persist the key. **verified**
- **Filesystem:** Pi's built-in tools are **not** confined to the cwd: `read` and `write` on absolute paths elsewhere both succeed. **verified** Never give it `bash` or `powershell` (Windows: `bash` = Git Bash).

**Stream:** `session` (first line, carries the session `id`) → `agent_start` → `turn_start` → `message_start/end` → `message_update`* → `tool_execution_start/end` → `turn_end` … → `agent_end{willRetry}` → `agent_settled{aborted}`.
- **Final text:** the text parts of the **last `message_end` with `role:"assistant"`**. `message_end` also appears for system and user messages, so filter on role.
- **Usage:** sum `message_end(role=assistant).message.usage` (`input`, `output`, `cacheRead`, `cacheWrite`, `reasoning`, `totalTokens`). `usage` on `message_update` is cumulative per response, so summing it double-counts.
- **Model and reasoning level:** `message_end.message.{provider, model, thinkingLevel}`. `thinkingLevel` is the effective level Pi sent.
- **Errors arrive with exit code 0.** A bad API key gives exit 0 with `stopReason:"error"` and an `errorMessage`. So treat `stopReason ∈ {error, aborted, length}` on the last assistant message as failure. **verified**
- **JSONL framing:** split on `\n` only (strip a trailing `\r`). Line readers that also split on U+2028/U+2029 break JSON strings.

**Retries:** **doc** (Pi 1.5.0 source and docs). Put this in the agent dir's `settings.json`:
```json
{ "retry": { "enabled": true, "maxRetries": 4, "baseDelayMs": 2000, "maxAgentDelayMs": 60000,
             "provider": { "maxRetries": 4, "maxRetryDelayMs": 60000 } } }
```
It gives two levels of retries:

| Level | Retries | Backoff | Visible in the stream |
|---|---|---|---|
| **Provider** (one HTTP request) | 429/408/409/5xx/connection errors | honours `retry-after` / `retry-after-ms` up to 60 s, otherwise exponential 0.5–8 s | no |
| **Agent** (the whole turn) | retryable error texts | 2, 4, 8, 16 s | yes: `auto_retry_start{attempt,maxAttempts,delayMs,errorMessage}` / `auto_retry_end{success,attempt,finalError?}` |

- A server-requested delay above 60 s fails at once with `Server requested Ns retry delay (max: 60s)`.
- Quota and billing texts (`insufficient_quota`, `quota exceeded`, `billing`) are not retried.
- Worst case: about 25 HTTP attempts per turn, over 2–5 minutes.

**Context loading:** **verified** (canary tests)
- With context files on, Pi loads the repo `AGENTS.md` and its agent-dir `AGENTS.md`. It does **not** load `CLAUDE.md` when an `AGENTS.md` exists in the same dir.
- `--no-context-files` loads none of them.

## 4. Providers

### LithosAI (DeepSeek)

- **Images:** DeepSeek V4.1 Flash Ultra on Lithos accepts image input (OpenAI-style `image_url` parts, sent by Pi when `models.json` declares `"input": ["text", "image"]`; it used to declare text only). BobarCode smoke `-Discuss -Image`, 2026-11-26 (`ds-old`, then named `ds`, and opus as haiku): `read` of a PNG, and both participants named its code word, and ds-old its colour. **verified** Lithos's `/v1/models` lists no modalities.

Used since 2026-11-10, after Baseten 429s. **verified** (tool round trip, caching, reasoning reported).

**Pi setup:**
- **Pi has no built-in `lithos` provider.** Write it to the agent dir's `models.json`:
  ```json
  { "providers": { "lithos": {
      "name": "LithosAI", "baseUrl": "https://api.lithosai.cloud/v1", "api": "openai-completions",
      "apiKey": "$LITHOS_API_KEY", "authHeader": true,
      "compat": { "supportsStore": false, "supportsDeveloperRole": false, "supportsReasoningEffort": true,
                  "supportsUsageInStreaming": true, "maxTokensField": "max_tokens", "thinkingFormat": "openai",
                  "sendSessionAffinityHeaders": false, "supportsLongCacheRetention": false },
      "models": [ { "id": "deepseek-ai/DeepSeek-V4.1-Flash-ultra", "name": "DeepSeek V4.1 Flash Ultra (LithosAI)",
                    "reasoning": true, "input": ["text"], "contextWindow": 1048576, "maxTokens": 262144,
                    "thinkingLevelMap": { "off": "none", "minimal": null, "low": "low", "medium": null, "high": "high", "xhigh": null, "max": "max" },
                    "cost": { "input": 0.35, "output": 1.4, "cacheRead": 0.007, "cacheWrite": 0 } } ] } } }
  ```
  `$LITHOS_API_KEY` is Pi's env interpolation, so the file holds no secret.
- **Compat settings:** Lithos returns **400 for undeclared request fields**. That's why `store`, the developer role, session-affinity headers and long cache retention are off, and why the field is `max_tokens` rather than `max_completion_tokens`.

**Models and limits:**
- **Model ids:** `…-Flash`, `…-fast` and `…-ultra` serve the same weights with different prices and rate limits.
- **Context and output:** 1,048,576 context, max output 393,216. Input + `max_tokens` must fit the context, or the request gets a 400. Hence `maxTokens` 262,144.
- **Reasoning:** it accepts none/minimal/low/medium/high/xhigh/max/ultra but **runs only off/low/high/max**: minimal → low; medium, xhigh → high; ultra → max. Request `high` explicitly.

**Errors and limits:**
- **Rate limits** are per model and organization: requests, input tokens and output tokens per minute. 429 bodies say `rate_limit_exceeded` or `provider_overloaded` and carry `retry-after` / `retry-after-ms`.
- **402 `insufficient_quota`** = the prepaid balance is empty.
- **Auth:** `Authorization: Bearer`, from env `LITHOS_API_KEY`.
- **Replaying assistant turns without `reasoning_content` works.** **verified**
- **Service tier (e.g. Flex):** Pi 1.5.2 has no CLI flag or setting for it. Its OpenAI providers send `params.service_tier` from a `serviceTier` stream option that nothing in the CLI sets, and price the result by the tier the response reports (`getServiceTierCostMultiplier`: flex 0.5, priority 2). **doc** (Pi 1.5.2 bundle) An extension's `before_provider_request` hook can rewrite the whole payload (Pi's `docs/extensions.md`), so BobarCode's `bobar-service-tier.js` (loaded with `-e` when a reviewer has `serviceTier`, tier in `BOBAR_SERVICE_TIER`) adds `service_tier` (OpenAI) or `config.serviceTier` (Google's genai payload). Two `-e` extensions load side by side. **verified** for OpenAI (smoke 2026-11-20, `terra` on the scratch repo): accepted, and Pi's own cost fell from $0.00462 (standard) to $0.00233 with the same tokens, i.e. OpenAI reported serving it on flex. Google (`hydrogen`): accepted without error, but Pi's cost didn't halve ($0.0185 → $0.0195) and its Google provider has no tier pricing, so **unverified** whether Gemini served it on Flex: check the bill before relying on it.

### Command Code (the unsuffixed reviewers `sol`, `ds`, ..., since 2026-12-01)
The Pro plan ($20/month) includes the Provider API: `https://api.commandcode.ai/provider/v1`, OpenAI-compatible (`/chat/completions`, `/responses`; Claude models only on `/messages`), `Authorization: Bearer`, key env `COMMAND_CODE_API_KEY` (created in Studio). Live model list: `GET /provider/v1/models`. **doc** (commandcode.ai/docs/provider, 2026-12-01)
- **Billing:** API calls are metered against the plan credits: up to $110/month, about $22 per 5 hours and $55 per week (rolling, from the first request), plus per-model monthly caps on Pro (Sol, Terra, Sonnet 5.5: $20; Qwen 4 Max $25; GLM-5.3 $80; DeepSeek V4.1 Flash $110; Ergo 1.0 $30). Over a window, requests are declined unless you have extra (top-up) credits. The price table uses the plan's per-token credit rates, so a Command Code reviewer's cost is the credit drawn, not cash. DeepSeek is priced at peak; off-peak is half. **doc**
- **DeepSeek V4.1 Flash Fast price:** the pricing table shows the off-peak rate, $0.16 / $0.58 / $0.016 read, with peak $0.32 / $1.16 (01–04 and 06–10 UTC, Mon–Fri). The price table had the off-peak rate until 2026-12-15 and now has peak: $0.32 / $1.16 / $0.032 read. The peak cache-read rate isn't listed, so $0.032 (double) is a guess. **doc** (docs/resources/pricing-limits, 2026-12-15)
- **DeepSeek V4.1 Flash 1214 (2026-12-14) is served under the "(latest)" ids:** Command Code's X post announcing it says V4.1 (latest) now runs 1214. `GET /models` (2026-12-15) labels both `deepseek/deepseek-v4.1-flash` and `-fast` "(latest)", so `ds` needs no change. There is no dated id: `deepseek/deepseek-v4.1-flash-1214`, `-fast-1214`, `-1214-fast` and `deepseek/DeepSeek-V4.1-Flash-1214` return 400 `unsupported_model`. Responses don't say which checkpoint served them, and the post doesn't name Fast explicitly. **doc**
- **Ids:** `gpt-6.2-sol`, `gpt-6.1-terra`, `zai-org/GLM-5.3`, `Qwen/Qwen4-Max`, `deepseek/deepseek-v4.1-flash-fast` (`ds` since 2026-12-01: same price as plain `deepseek/deepseek-v4.1-flash`, several times faster), `deepseek/deepseek-v4.1-flash-ultrafast` (`ds-ultrafast` since 2026-12-21: in `GET /models` with `/chat/completions` and `/responses`, 1M context; $1.20 / $4.80 / $0.024 read per docs/resources/pricing-limits on 2026-12-21, half the 2026-12-01 probe price, with no peak rate shown; declared text-only because images are untested), `amazon/ergo-1.0` (`ergo` since 2026-12-03: Amazon Ergo 1.0, 1M context, $1 / $3 / $0.03 read / $1.25 write, per docs/resources/pricing-limits; the docs name no effort levels, so `medium` is a guess), `xiaomi/mimo-v2.6-pro` (`mimo-pro`), `xiaomi/mimo-v2.6-flash` (`mimo-flash`), `tencent/hy4` (`hy4`), `tencent/hy4-flash` (`hy4-flash`) (all four since 2026-12-05, all in `GET /models` with `/chat/completions`; per docs/resources/pricing-limits: MiMo Pro $0.435 / $0.87 / $0.0036 read, MiMo Flash $0.14 / $0.28 / $0.0028, Hy4 $0.834 / $2.501 / $0.042, Hy4 Flash $0.07 / $0.281 / $0.003, no cache write listed; 1M context; the docs give no max output (131,072 guessed), effort levels (`high` guessed) or Pro cap) (docs say matching is case-insensitive). No Gemini 4 Hydrogen. **doc**
- **Images:** smoke `-Discuss -Image` on each reviewer, 2026-12-03 (with opus as haiku): Sol, Terra, Qwen 4 Max and DeepSeek V4.1 Flash Fast read the PNG and named its code word in round 1, so `models.json` declares them `"input": ["text", "image"]`. GLM-5.3: the request is accepted but the image never reaches the model (it said it got only a placeholder), so it stays text-only. Ergo 1.0: 400 "The model 'global.amazon.ergo-1.0' does not support image input". It has its own text-only `models.json` entry, because an undeclared id gets the provider's first model's metadata in Pi (`buildFallbackModel`), here Sol's, and would be sent the image and drop out. MiMo V2.6 Pro, MiMo V2.6 Flash, Hy4 and Hy4 Flash (2026-12-05, same smoke): all four read the PNG in round 1, so they're declared image-capable. **verified**
- **Pi provider:** `commandcode` in `Config/providers.json`, with Lithos's conservative compat (no `store`, no developer role, `max_tokens`, `reasoning_effort`), because the docs list neither unsupported fields nor the reasoning parameter. Usage arrives in a final stream chunk. **verified** (smoke 2026-12-01, scratch repo, all ids present in `GET /models` with `/chat/completions`): `glm` 6 s, 7.7k cache read, $0.007, high -> high; `sol` 7 s, 6.1k cache read, $0.008, medium -> medium; `ds` 21 s (slower than Lithos Flash-ultra), 7.9k cache read, $0.001, high -> high; `terra` 10 s, $0.004, medium -> medium; `qwen4` 9 s, $0.007, high -> high; `ergo` (2026-12-03) 56 s, 7.5k cache read, $0.005, medium -> medium, found the planted bug (Pi's vendor cost said $0.012: ignored, as always); 2026-12-05, all high -> high, all found the planted bug, Pi's vendor cost matching ours: `mimo-pro` 14 s, 7.9k cache read, $0.002; `mimo-flash` 9 s, 7.9k cache read, $0.0005; `hy4` 42 s, 9.9k cache read, $0.010, plus a design finding; `hy4-flash` 13 s, 10.2k cache read, $0.0006, plus a nit. Caching works on a single turn, `reasoning_effort` is accepted, and Pi's vendor cost matches ours. Not checked against the plan's credit meter (`/usage`).
- **Session ID required from 2026-12-23 00:00 UTC** (GOAT, Pro, Max; `/chat/completions`, `/responses`, `/messages`): a request without one gets 400 `session_id_required` and isn't charged. The API takes `CommandCode-Session-Id` first, then falls back to agents' headers, among them `x-session-affinity` (Pi), `x-session-id`, `session-id`, `X-Claude-Code-Session-Id`; any printable ASCII up to 256 chars, one stable value per conversation. For Pi the docs say to set `"sendSessionAffinityHeaders": true` on the provider. With it, Pi 1.5.x `openai-completions` sends `x-session-affinity` and `x-client-request-id` = its session id (unless `cacheRetention` is `none`; the default is `short`), so a resumed round keeps the same id. The `commandcode` entry had it `false` until 2026-12-21, now `true`. **doc** (commandcode.ai/docs/provider, "Headers accepted" and "Agents that need a setting", 2026-12-21; Pi source)
- **Chat Completions vs Responses (`/responses`, Pi's `openai-responses`), for Sol and Terra:** stay on Chat Completions. Pi's Responses provider sends `store: false` and `include: ["reasoning.encrypted_content"]` and replays reasoning items, and Command Code accepts all of it. But in a 4-file review that needs 5–7 tool turns (2 samples per reviewer and API, 2026-12-03), both APIs found the same bug, and cache reads per turn were the same (the prefix cache works either way, so carrying reasoning over saved nothing). Sol: 26–27 s, $0.017 on Completions; 33–34 s, $0.015–0.018 on Responses. Terra: 39–50 s, $0.007 on Completions; 59 s, $0.011 on Responses (it reports cache writes, which Completions doesn't for Terra). In one Terra sample on Responses, a single turn ran to the 128k `maxTokens` limit: 649 s and $0.65, though its final findings were fine. **verified** (small sample)
- **Reasoning effort:** `reasoning_effort` takes `off|low|medium|high|xhigh|max` (anything else: 400 listing those), and every level is accepted by Qwen 4 Max, DeepSeek V4.1 Flash and GLM-5.3. The response doesn't say which effort was applied, so the only evidence is the size of the reasoning. Probe 2026-12-01: reasoning tokens for a review of a 30-line diff (no tools, streaming), 3 samples per level:
  - **GLM-5.3:** low ~0 (thinking off); medium 2.5k / 3.3k / 3.8k; **high only 0.2k / 0.3k / 0.3k**; xhigh 2.3k / 2.8k / 3.7k; max 1.7k / 2.0k / 2.1k. So `high` on Command Code is a light level, much lighter than `medium`. The `glm` smoke at `high` (308 output tokens) fits. The ordering is odd, but it held in all three samples.
  - **DeepSeek V4.1 Flash:** low 0.7k / 1.2k / 1.4k; medium 1.5k / 2.0k / 5.3k; high 0.9k / 1.8k / 3.5k; max 4.4k / 6.1k / 9.4k. Low is lighter and max clearly deeper. Medium and high overlap: no sign they differ.
  - **Qwen 4 Max** (one sample, a counting puzzle): fixed thinking budgets of 1,024 / 8,192 / 24,576 tokens for low / medium / high. `max_tokens` must exceed the budget, or the call returns 400.
  - **Against the current reviewers** (same prompt, 3 samples each, 2026-12-01 afternoon UTC). Reasoning tokens, decode speed:
    - DeepSeek: Lithos Flash-ultra `high` 1.6k / 4.1k / 6.1k at **~500 tok/s** (4–13 s); Command Code `high` 2.7k / 3.3k / 4.4k at **26–35 tok/s** (110–132 s), `low` at 12–13 tok/s. Earlier the same day Command Code's DeepSeek ran at ~100 tok/s, so its speed varies with load. Either way, Lithos is far faster.
    - DeepSeek variants on Command Code (`high`, 3 samples, run together with Lithos): `deepseek/deepseek-v4.1-flash-fast` ($0.16 / $0.58 / $0.016 off-peak) 1.4k–3.4k reasoning at ~150 tok/s (11–24 s); `deepseek/deepseek-v4.1-flash-ultrafast` ($2.40 / $9.60 / $0.048) 1.0k–5.0k at **700–830 tok/s** (2–7 s); Lithos Flash-ultra in the same minute 3.1k–4.2k at 480–650 tok/s (6–10 s). Same depth across all three. Ultrafast is slightly faster than Lithos but about 7x its price.
    - GLM-5.3: OpenRouter (Z.AI) `high` 0.2k / 0.2k / 0.3k at ~70 tok/s. So OpenRouter's `high` is the same light level as Command Code's `high`, and Command Code's GLM decodes at ~140 tok/s (2x). Command Code `medium` (2.3k–3.4k) and `max` (1.3k–1.9k) are much deeper than what the `glm` reviewer has been getting.
    - Qwen 4 Max: OpenRouter `high` 0.42k / 0.47k / 0.51k at 76–97 tok/s; Command Code `high` 0.38k / 0.44k / 0.95k, `medium` 0.28k–0.40k, `low` 0.18k–0.29k, all at 78–100 tok/s. Same depth and speed; the budgets above are ceilings, not what a review uses.
  - A long non-streaming request (several minutes) was dropped with a closed connection; Pi streams, so reviewers aren't affected.
  **verified** (direct API probe; small samples)
- **Effort probe of the other reviewers, 2026-12-19:** same method as above: a 30-line diff with 2 planted bugs, no tools, streaming, 3 samples per level, reasoning tokens from `usage.completion_tokens_details.reasoning_tokens`. Command Code's Cloudflare returns 403 "error code: 1010" to Python's default `User-Agent` (`Python-urllib`), so direct probes must send another one (Pi's requests aren't affected). `off` returns 400 "Only models that can turn thinking off accept it" for Sol, Terra, Ergo and Hy4, so for them `off` isn't a level at all. Results (reasoning tokens):
  - **Sol:** low 0.05k–0.11k; medium 0.30k–0.31k; high 0.76k–0.93k; xhigh 2.0k–2.5k (21–25 s). **`max` returns 400** (`unsupported_value`). A clean ladder: **low / medium / high / xhigh**.
  - **Terra:** low 0.22k–0.28k; medium 0.44k–0.52k; high 1.4k–1.5k; xhigh 2.1k–4.2k; **max 14k–32k (3–7 min per call)**. Every level from low to max is distinct, and max is far deeper and slower.
  - **Hy4:** every level from low to max lands in 10k–16k (2–3.5 min per call), with no ordering. Effectively **one level**.
  - **MiMo V2.6 Pro, MiMo V2.6 Flash, Hy4 Flash:** `off` gives 0 reasoning. All the other levels overlap (Pro 0.8k–2.5k, Flash 0.4k–1.8k, Hy4 Flash 2.1k–7.3k), so effectively **off / on**.
  - **Ergo 1.0:** every request returned 400 "The provider rejected this request (type: invalid_request_error, param: model)", with or without `reasoning_effort`, even though `GET /models` still lists `amazon/ergo-1.0`. So `ergo` is broken on Command Code as of 2026-12-19 and its levels are unknown.
  - **Qwen4 35B-A3B on OpenRouter** (`qwen4-35b`, `reasoning: {effort}`; off sent as `{enabled: false}`): off 0; minimal 0.24k–1.7k, low 0.25k–1.8k and medium 0.78k–1.6k overlap; high 2.1k–2.5k; xhigh 4.9k–7.8k. Effectively **off / low / high / xhigh**.
  **verified** (direct API probe, 3 samples per level)
- **Pi's `thinkingLevelMap` decides which levels reach the API** (Pi 1.5.2 source, `openai-completions`): a level mapped to `null` is unsupported and Pi clamps it to the next supported one up (`clampThinkingLevel`); `xhigh` and `max` are supported only when mapped to a string; `off` sends `reasoning_effort` = the map's `off` string, or nothing when it has none (the model's default then applies, which is thinking on for these models). Since 2026-12-19 the Command Code entries in BobarCode's `models.json` map exactly the levels the probes found distinct, matching each reviewer's `efforts` in config.json: Sol low–xhigh; Terra and GLM low–max; Qwen 4 Max low/medium/high; DeepSeek low/high/max; MiMo Pro, MiMo Flash and Hy4 Flash `off` ("off") and high; Hy4 high only. Before that, Sol and Terra had no xhigh or max, and GLM's `medium` was clamped up to its light `high`. **doc** (Pi source), and **verified** for two levels (smoke 2026-12-19, `-Effort`): `mimo-flash@off` 19 s, 400 output tokens, Pi reports off -> off, found the planted bug; `sol@xhigh` 8 s, Pi reports xhigh -> xhigh, found it too.
- **cmdc as a reviewer harness:** `cmdc -p` (headless) with `--output-format json` (NDJSON events + a final `result` line with usage), `-m`, `--effort`, `--plan`/`--permission-mode`, `--no-skills`. Its tool-call repairs (fixing malformed tool arguments from open models) run in the harness, not, as far as the docs say, in the Provider API. Not used: no flag to drop the shell tool or context files, and read-only shell runs in every mode. **doc**
- **Command Code as the author (running the skills):** skills are `SKILL.md` folders with `name`/`description` frontmatter, invoked as `/<name> args` with `$ARGUMENTS` substituted, like Claude Code. It loads them from `.commandcode/skills`, `.agents/skills` and `~/.commandcode/skills`, `~/.agents/skills`, **not** `~/.claude/skills` (`/import claude` copies them over), so the installers also copy them to `~/.commandcode/skills` when `~/.commandcode` exists. On native Windows its shell tool is PowerShell (pwsh 7, else 5.1), not bash, so the skills pass text as file paths rather than heredocs. `shell_command` takes `run_in_background: true`, but the docs describe no completion notice for a plain background shell: the result is read with `shell_output` (`wait: "exit"`). Foreground default timeout 30 s, max 10 min, `timeout: 0` for none. `monitor_command` wakes the agent after `checkAfterMs` (45 s) and on exit, with output read via `monitor_events`: not a per-line stream, so the skills skip `review stream` there. It reads `AGENTS.md`, not `CLAUDE.md`. **doc** (commandcode.ai/docs: skills, import, reference/tools, background-tasks, memory, windows; 2026-12-01). Not yet tried end to end.

### OpenRouter (all reviewers except `ds` and Claude since 2026-11-20)
`ds` stays on Lithos directly (user's choice, 2026-11-20): Lithos is much faster, and its Flash-ultra id isn't on OpenRouter (the closest is DeepSeek's own V4.1 Flash 1017 endpoint at $0.15 / $0.60, speed and rate limits unknown).

One account and spending limit instead of one per vendor. Through Pi's built-in `openrouter` provider (`api: "openai-completions"`, `https://openrouter.ai/api/v1`), key env `OPENROUTER_API_KEY`. Model ids are OpenRouter's (`openai/gpt-6.2-sol`, `google/gemini-4-hydrogen`, …), so provider/model keys read `openrouter/openai/gpt-6.2-sol`. **verified** (smoke 2026-11-20: sol, terra, hydrogen, neon)
- **Catalog:** Pi 1.5.2's OpenRouter catalog has 6.1 Sol, 6.1 Terra, 6 Luna, Gemini 4 Argon, GLM-5.3 and Qwen3.8 Max, but not 6.2 Sol, Hydrogen, Neon or Qwen4 Max. `Config/providers.json` adds the first three to the `openrouter` provider, with compat copied from Pi's own OpenRouter entries (`thinkingFormat: "openrouter"`, which sends `reasoning: {effort}`; session-affinity header `x-session-id`; Gemini entries without the developer role). On startup Pi also fetches `/models/user` with the key to personalize the catalog. **doc** (Pi 1.5.2 bundle)
- **Public model list:** `GET https://openrouter.ai/api/v1/models` (no key) gives ids, per-token prices, context and max output. On 2026-11-20 the OpenAI and Gemini prices equalled the vendors' list prices, context for the OpenAI models is 1.05M (vs 272k direct). It lists `:batch` variants at half price. The headline price for open models (GLM, Qwen, DeepSeek) is the cheapest host's, so pin a host before trusting it.
- **Latency:** no measurable difference from direct calls in single-turn smokes (Sol 5 s, Terra 14 s, Hydrogen 10 s, Neon 14 s; direct: 14, 13, 8, 14 s). **verified** 2026-11-20
- **Caching:** works: Terra and Sol read ~5.8k cached tokens on the first turn, Gemini a little (~550). Pi's vendor cost matched ours to the cent. **verified**
- **Reasoning:** `medium` echoed back as medium for all four. **verified**
- **Fees:** OpenRouter charges a fee when buying credits (about 5.5%; **not checked** on their pricing page). The config price table doesn't include it.
- **Service tier (flex):** `bobar-service-tier.js` adds a top-level `service_tier` to the chat-completions payload; whether OpenRouter passes it to OpenAI is **unverified**. The `:batch` model variants may be the OpenRouter way to get the discount (**unverified** that they work for interactive calls).
- **Host pinning (open models):** an open model has many hosts at very different prices, quantizations and speeds. A `models.json` entry with the same id as Pi's catalog entry replaces it (verified: Pi's vendor cost used our price), and `compat.openRouterRouting` is sent verbatim as OpenRouter's `provider` field (e.g. `{"order": ["z-ai", "together"], "allow_fallbacks": false}`). **verified** for GLM-5.3. Which host served a call: `GET https://openrouter.ai/api/v1/generation?id=<responseId>` with the key (`provider_name`); Pi logs `responseId` on each assistant message.
- **Privacy:** set the account's privacy settings to exclude providers that train on prompts (or require zero data retention) for private code.

### OpenAI (GPT-6.2 Sol, GPT-6.1 Terra, GPT-6 Luna)
Now reached through OpenRouter (above). Directly: Pi's built-in `openai` provider (`api: "openai-responses"`), key env `OPENAI_API_KEY`. The notes below are from direct use.
- **Catalog:** context 272k, max output 128k (6.1 Sol's values). Pi 1.5.2 doesn't ship 6.2 Sol, so BobarCode's agent-dir `models.json` adds it to the built-in `openai` provider (a `models` entry there adds a model and keeps the built-in ones and auth). Without the entry Pi would pass the unknown id through with no reasoning metadata. Drop the entry once Pi ships it. `pi update --models` refreshes catalogs; plain `pi update` doesn't.
- **Reasoning:** off/minimal → not sent; low/medium/high/xhigh/max → the same `reasoning.effort`.
- **Status:** Pi reports cache writes for it. Fractory used it as a reviewer; prices are **unverified** on openai.com.
- **GPT-6.1 Terra:** in Pi 1.5.2's catalog (context 272k, max output 128k, off/low/medium/high/xhigh/max). `terra` requests `medium`, like `sol`. **doc** (Pi catalog)
- **GPT-6 Luna:** in Pi 1.5.2's catalog with the same context, max output and thinking map as Terra. `luna` requests `medium` too. **doc** (Pi catalog)
- **Service tier:** keep the OpenAI project on the Standard tier. The priority ("fast") tier bills 2×. For a cheaper reviewer per request, set `"serviceTier": "flex"` on it in config.json and give its model `tierPrices.flex` (half the standard rates per OpenAI's pricing page; **not checked** per model): see §3. Flex is slower and may queue or return 429 when capacity is short, which the transient retry covers; raise `reviewerTimeoutMinutes` if long explorations time out.

### Google (Gemini 4 Hydrogen, Neon)
Now reached through OpenRouter (above). Directly: Pi's built-in `google` provider (`api: "google-generative-ai"`, `generativelanguage.googleapis.com/v1beta`), key env `GEMINI_API_KEY`. **doc** (Pi 1.5.2 source) The notes below are from direct use.
- **Catalog:** Pi 1.5.2 ships Gemini 4 Argon but not Hydrogen, so BobarCode's agent-dir `models.json` adds `gemini-4-hydrogen` to the built-in `google` provider, like 6.2 Sol. Drop the entry once Pi ships it.
- **Limits (third-party docs):** 1,048,576 context shared by input, thinking and output; 65,536 output tokens per request, thinking included.
- **Reasoning:** low/medium/high/xhigh. `minimal` returns 400, so the map sends nothing for off/minimal/max. Sources disagree on the default level, so `hydrogen` requests `medium` explicitly. `medium` is **verified** (Pi echoes it); `xhigh` is not.
- **Neon:** same treatment as Hydrogen (agent-dir `models.json` entry, same thinking map, `medium` requested). Third-party docs give low/medium/high (default)/xhigh and a 1,048,576 context; max output isn't documented, so `maxTokens` copies Hydrogen's 65,536. Implicit caching only. **doc** (third-party, 2026-11-20)
- **Free API tier:** exists, but Google may use free-tier prompts to improve its products. Use a billed key for private code.

### Baseten (no longer the default)
- Provider id `baseten`, key env `BASETEN_API_KEY`. **verified**
- **"Fast" variants:** same weights on dedicated capacity, at a separate price (2×) with their own rate limits.
- **Rate limits:** the Basic tier is 15–120 RPM and 100k–500k TPM; Pro is 120 RPM and 1M TPM. Fractory hit 429s, which is why DeepSeek moved to Lithos.
- **Reasoning levels (Pi catalog):**
  - DeepSeek V4.1 Flash 1017 (Fast): off/low/medium/high/max.
  - GLM-5.3 Flash: **low/high/max** only (medium → high).
- **Latency:** one GLM turn took 75 s for 84 output tokens and 0 reasoning tokens. Direct requests took 0.5–2 s. Most likely provider-side queueing or a cold start, not hidden reasoning.

### Together (Qwen4 Max, GLM-5.3, MiniMax M3)
- Provider id `together`, key env `TOGETHER_API_KEY`. Not used since 2026-11-20 (`qwen4` and `glm` moved to OpenRouter); the notes below are from direct use.
- **Qwen4 Max catalog:** Pi 1.5.2 doesn't ship it, so BobarCode's agent-dir `models.json` adds `Qwen/Qwen4-Max` to the built-in `together` provider, with the per-model `compat` copied from Pi's Together DeepSeek entry. The model page gives a 1M context but no max output, so `maxTokens` is a guessed 65,536. Text and image input. **doc** (together.ai model page, 2026-11-20)
- **Reasoning on Together:** Pi's `thinkingFormat: "together"` sends only `reasoning: {enabled: true|false}` (and `reasoning_effort` only when `supportsReasoningEffort`, which is off). So Qwen4 Max's levels are effectively on/off. The map marks minimal/low/medium unsupported, like Pi's Together DeepSeek entry, and `qwen4` requests `high`. Requesting `medium` gets bumped to `high` (Pi reports `medium -> high`). **verified** 2026-11-20 The model page says deep thinking is on by default and documents no effort levels. **doc** (Pi 1.5.2 source)
- **Tool calling for Qwen4 Max:** not documented on the model page. The smoke review found the bug from the diff alone, so it doesn't show whether tool calls work. **unverified**
- **GLM-5.3 and MiniMax M3:** both in Pi 1.5.2's Together catalog with the same Together compat and on/off-only thinking map as Qwen4 Max, so `glm` requests `high` (**verified**: high -> high). MiniMax M3 isn't actually deployed on Together (400 `endpoint_not_configured`, 2026-11-20), so the `minimax` shorthand was dropped the same day. Together's speed for them is unmeasured. Faster hosts exist but need new keys: GLM-5.3 on Baseten's Fast tier (`baseten/zai-org/GLM-5.3-Fast`, $2.10 / $6.60, about 283 tok/s per novita.ai) and MiniMax M3 on CoreWeave (about 306 tok/s per Artificial Analysis; not a Pi provider). MiniMax's own API runs M3 at about 84-109 tok/s. **doc** (Pi catalog, third-party, 2026-11-20)
- **DeepSeek-V4.1-Flash reasoning:** only **off** and **high** are effective; everything else clamps to high. **verified**
- **Model id:** Pi's catalog lists `deepseek-ai/DeepSeek-V4.1-Flash`. The `-1017` id works too, with a "custom model id" warning on stderr.

## 5. Windows process notes
- **Killing:** killing the whole process tree on timeout cleanly killed `pi.cmd → cmd.exe → node.exe`, with no orphans. **verified** In .NET: `Process.Kill(entireProcessTree: true)`.
- **Killed output:** it ends mid-stream with no terminal event (`result` / `agent_settled`). Treat a missing terminal event as killed or timed out.
- **Line endings:** `core.autocrlf=true` on this machine. For stable diffs use `git -c core.autocrlf=false diff --ignore-cr-at-eol`.
- **Prompts never go on argv**, which avoids the 32K command-line limit and `cmd.exe` quoting.
- **Toasts from the CLI** (§5a of the spec): Windows PowerShell 5.1 reaches WinRT (`[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]`), so `powershell.exe -Command -` with the script on stdin shows a toast with no extra dependency in about 1.1 s. **verified** (2026-12-15: the toast appeared, with Windows PowerShell's app id, when sent from a Claude Code session inside the MSIX-packaged Claude app.) An unpackaged process needs an app id (AUMID) for `CreateToastNotifier`. Windows PowerShell's own id (`{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe`) works without any setup and shows as "Windows PowerShell". A custom id becomes usable once `HKCU\Software\Classes\AppUserModelId\<id>` has `DisplayName` (and `IconUri`), with no Start menu shortcut needed: this is how the Windows Community Toolkit's compat layer registers unpackaged apps. **doc** A click with `activationType="protocol"` opens a URI scheme registered under `HKCU\Software\Classes\<scheme>`, with no COM activator needed. **doc** Processes started from the packaged Claude app see HKCU writes only in the app's private registry copy, so install.ps1 (run from a normal terminal) registers these keys, not the CLI.
- **Smart App Control** blocks unsigned local builds: `dotnet test` fails with "An Application Control policy has blocked this file (0x800711C7)" and the exes give "Permission denied". **verified** It is turned off on this machine (2026-11-17). Check with `Get-MpComputerStatus | Select SmartAppControlState`.

## 6. macOS notes
- **File locks:** .NET on Unix turns `FileShare` into advisory `flock`: `FileShare.None` → `LOCK_EX`, anything else → `LOCK_SH`, for readers and writers alike. So a writer that "shares only reads" doesn't keep out a second writer. **verified** (run.lock uses `FileShare.None` + `run.pid` there.)
- **Killing:** `Process.Kill(entireProcessTree: true)` killed `sh → sleep` with no orphans. **verified**
- **Launching the GUI:** `open -n -a BobarCode.app --env K=V --args …` returns at once and doesn't tie the app to the caller's stdout; launchd doesn't pass the caller's env, hence `--env`. **verified** on macOS 27.
- **Notifications:** `osascript -e 'on run argv' -e 'display notification (item 2 of argv) with title (item 1 of argv)' -e 'end run' <title> <text>` shows a banner, with the text passed as arguments (no quoting into the script). A click can't open a specific run. **doc** (not yet tried on the Mac.)
- **Pi:** `pi` on PATH is an npm symlink to the JS entry (with a `node` shebang); with fnm/nvm, `node` sits next to it. **doc**

## 7. Incremental reviewing (experimental)
`incremental: true` on a reviewer (spec §5) asks for one finding per reply and resumes the session for the next, instead of `report_finding`. It's for reviewers that hold every finding until they're nearly done: of the current reviewers, only the OpenAI ones (sol, terra) report findings early. **It is experimental: keep it off by default and turn it on per reviewer only after measuring that reviewer.** The reason: whether it helps depends on the model, and it always makes the round longer and pricier.

Measured 2026-12-20 with `scripts/smoke.ps1 -RepoDir <worktree> [-Incremental]`, one run each on the same diff (the prototype itself, uncommitted), both reviewers on Command Code at `high`. **verified**, but one sample per row, so the timings are rough:

| Reviewer, mode | First finding | Findings arrived at | Round | Cost |
|---|---|---|---|---|
| glm, normal (`report_finding`) | 426 s | 426–439 s (4) | 443 s | $0.77 |
| glm, batches ("return as soon as you have one", an earlier prompt) | 499 s | 499 s (4), 652 s (2) | 665 s | $0.87 |
| glm, one per reply | **228 s** | 228, 439, 638, 796 s (4) | 803 s | $0.98 |
| ds, normal | 178 s | all 4 at 178 s | 179 s | $0.11 |
| ds, one per reply | 176 s | 176–257 s (6) | 260 s | $0.20 |

- **glm** gives its first finding about 3 minutes sooner, then spends about 200 s per finding: it seems to explore again on each turn rather than report what it already checked. The round got 80% longer and 27% pricier.
- **ds** reviews everything before its first reply anyway, so nothing comes sooner; the rest just trickle in. The round got 45% longer and 78% pricier (each turn re-reads the cached context). Its reasoning trace (Pi logs it as `thinking` parts) showed why: it spotted its eventual first finding at 95 s, judged it too minor to lead with, and hunted for "the real" (it guessed "planted") bug until 272 s, by when it had done the whole review. The diff had no real bugs, only minor issues.
- Asking for "at least one, plus any you've checked" (batches) didn't work for glm: it surveyed first and returned 4 at once. Asking for exactly one did.

**Second test, 2026-12-20: real bugs and a lower bar.** The prompt now says to return the first finding "even if it's minor", that order doesn't matter and that nothing is lost (it used to say "a returned finding can't be taken back", which raised the bar). The diff was the prototype plus 3 planted bugs (an inverted comparison, minutes divided by 60 instead of multiplied, a stop-rule reorder that ignores `maxRounds`). ds at `high`, one run each, logs kept:

| ds, mode | Planted bugs arrived at | Other findings | Round | Cost |
|---|---|---|---|---|
| normal | all 3 at 137 s | none | 142 s | $0.09 |
| one per reply, new prompt | **7, 10, 56 s** | 3, at 151–220 s | 237 s | $0.16 |

- Both runs caught all 3. In the normal run ds had named all 3 in its reasoning by 1.2 s, then reviewed for two more minutes before reporting anything. In one-per-reply it returned the first at 3.6 s ("report the most clearly verified first").
- So with real bugs, ds's bugs reach the author minutes sooner; the stall in the first test came from a diff with nothing serious to lead with. Rounds still get longer and pricier, but the author is fixing in parallel by then.
- Unknown: how much of the gain is the new prompt and how much the real bugs (the old prompt wasn't run on this diff), and whether glm behaves the same.
- **The lower bar doesn't help `report_finding`.** Same diff, ds in normal mode, with the same wording in the tool prompt ("even if it's minor… order doesn't matter", no "can't be taken back"): all 3 bugs still arrived together at 195 s (round 218 s, $0.16, plus 2 lesser findings). Its reasoning named 2 of the bugs within its first step, never weighed the "report early" instruction, and at 174 s said "Let's now issue report_finding calls". ds treats reporting as the review's last step, so a mid-turn tool call goes against its habit, while ending a turn with an answer (incremental) goes with it. The wording was reverted.
- **Writing findings to a file instead: sooner, but still batched.** Same diff, ds in normal mode, with no `report_finding` tool. Instead it got Pi's `write` tool, and the prompt told it to save every finding so far to one file the moment it had checked it, and also to write a short note in its reply text. This was a throwaway experiment that broke the read-only rule, and it's reverted. All 3 bugs arrived in one write at 48 s, then the nits at 142 s (round 157 s, $0.13). By 25 s its reasoning had all 3 bugs, and at 30 s it said "Record findings as I go". It kept checking line numbers until 48 s, then wrote all 3 at once. It wrote no notes in its reply text. So the unfamiliar custom tool is part of why `report_finding` is slow: the same mid-turn side effect as a file write came about 3× sooner. ds still batches what it's sure of, though, so ending a turn per finding (incremental: 7, 10 and 56 s) remains the stronger lever for the first finding. Possible follow-ups: shape `report_finding` like a file write, or scope a write tool to one file.
- **Announcing findings in mid-turn text: slowest of all.** Same diff, ds in normal mode, with no `report_finding` tool. The prompt told it to put a `FINDING: severity | title | file:line | problem` line in its reply text before its next tool call, as soon as it had checked a finding. Its final reply was still the findings JSON. This was a throwaway experiment and it's reverted. All 5 findings, including the 3 bugs, came in one text-only message at 219 s (round 236 s, $0.15). Its reasoning listed all 3 planted bugs in its first step (1.6 s), and ended with "Announce." at 20 s and again at 65 s. At 109 s it said "I haven't announced yet! Need to announce immediately now", then kept reading files. At 219 s it wondered whether text sent alongside a tool call was allowed, and sent everything at once. So ds agrees with the instruction and keeps putting it off. Text next to tool calls doesn't break its read-then-report rhythm, and a file write does, partly. Of everything tried, only ending a turn per finding gets findings out one at a time. The experiment patches (`append-exp.patch`, `text-exp.patch`) and the planted-bug repo are in `D:\BobarTestRepos` on the dev machine.
- **Rerun with a neutral folder name, 2026-12-21.** The test repo had been named `plantrepo`, then `planted-bugs`. Its path is in every prompt, which hinted that bugs were planted, so it's now `review-sample`. Command Code's session-id header was also on (`sendSessionAffinityHeaders`). Same diff, ds incremental, one run: the 3 bugs arrived at 8.6, 19.3 and 46.1 s (earlier run: 7, 10 and 56 s). The other 4 findings came at 105–271 s, the round took 279 s over 8 turns, and it cost $0.18. The reasoning never mentions "planted" (the earlier run did 180 times), so the early first findings come from the turn boundary, not from a leaked hint. **verified**, one run.
- **Is it the trained tool-call batching? No.** DeepSeek's announcement for the current V4.1 Flash says it was trained to batch tool calls. So we tried the older `deepseek/deepseek-v4.1-flash-1017:nitro` on OpenRouter, pinned to `baseten/fast` with no fallbacks (OpenRouter confirmed `BaseTen` served it). It's in `models.json`, and in smoke as `-Reviewer ds-1017` (not in the default config). Price $0.60 / $2.40 / $0.014 cached, about 4× the cheapest hosts. Same `review-sample` diff, one run each. Times are from the model's first message, and "reasoning" is Pi's `usage.reasoning`:

| Model, mode | Bugs out at | Reasoning before the first | Round | Output (reasoning) tokens | Cost |
|---|---|---|---|---|---|
| ds (current), normal (`report_finding`) | all 3 at 137 s | n/a (earlier run, log not kept) | 137 s | — | $0.09 |
| ds (current), file mode | all 3 in one write at 48 s | 9.6k | 157 s | 31.5k (26.0k) | $0.13 |
| 1017, normal (`report_finding`) | 77–79 s (90% of the round) | 24.2k | 86 s | 30.5k (25.0k) | $0.15 |
| 1017, file mode | all 3 in one write at 8.5 s | 2.9k | 44 s | 30.0k (25.4k) | $0.12 |
| ds (current), incremental | 6, 16, 42 s | 0.2k | 271 s | 56.0k (51.0k) | $0.18 |

  1017 called `report_finding` one call per message, not in parallel, and only at the end. Its reasoning had both retry bugs marked "Report as bug" at 6.8 s. So the late reporting isn't multi-call batching: both models treat `report_finding` as the review's last step. Both wrote a file early, and 1017 very early, but both put everything they had into one write, probably because the prompt said to save the whole file each time. So the custom tool itself is what gets held back: the same 3 bugs left 1017 at 8.5 s as a file write, and at 77 s as `report_finding`. 1017 on Baseten fast is also quick: 44–86 s rounds.
- **One file per finding: slower, and the batching shows as parallel calls.** Same throwaway setup as file mode (no `report_finding`, Pi's `write` tool, final reply still the findings JSON), but the prompt said to create a new `finding-<n>.md` for each finding as soon as it was checked, and never rewrite one. Same diff, one run per model (patch kept on the dev machine as `D:\BobarTestRepos\files-exp.patch`):

| Model | First findings out at | Batches | Reasoning before the first | Round | Output (reasoning) tokens | Cost |
|---|---|---|---|---|---|---|
| ds (current) | 3 bugs at 84 s (single file: 48 s) | 3 + 1 + 2 | 17.7k (single file: 9.6k) | 211 s | 46.9k (40.5k) | $0.16 |
| 1017 | 3 bugs at 27 s (single file: 8.5 s) | 3 + 3 | 14.2k (single file: 2.9k) | 72 s | 44.2k (36.9k) | $0.17 |

  Both models made each batch as parallel `write` calls in one message. That's the trained tool-call batching, and 1017 has it too, though it didn't show with `report_finding`, which it called once per message. Separate files also delayed the first write: both spent much more reasoning first, gathering a set before writing any of it. With a single file, the first write carried whatever they had. So every single-turn mode batches in some form. A single file is the fastest, especially on 1017. Only incremental gets findings out one at a time.
- **sol and ds-ultrafast, 2026-12-21.** Same `review-sample` diff, one run each, times from the start of the round:

| Run | The 3 planted bugs out at | Other findings | Round | Output (reasoning) tokens | Cost |
|---|---|---|---|---|---|
| sol, normal (`report_finding`) | 21, 24, 32 s | 5, at 50–99 s, spread out | 112 s | 4.6k (1.6k) | $0.24 |
| ds-ultrafast, normal | 51, 52, 54 s (90–94% of the round) | 2, at 54–56 s | 57 s | 26.3k (21.9k) | $0.27 |
| ds-ultrafast, incremental | 4.8, 7.3, 10.4 s | 6, at 47–69 s | 71 s | 41.0k (35.3k) | $0.35 |

  Ultrafast batches like every DeepSeek in normal mode, but it is fast enough that the batch still comes at 51 s. In incremental mode it had the bugs out by 10 s and finished sooner than sol, at about 1.5× sol's cost. Incremental cost ultrafast +30% (plain ds: about +80%). Sol streams in normal mode, as before. All three runs found all 3 planted bugs.
- **ds-ultrafast incremental at `low`, 2026-12-21.** Same diff, one run, and Pi confirmed `low -> low`. The 3 bugs came out at 6.9, 9.8 and 11.8 s, plus 8 more findings at 57–83 s. Round 87 s, 36.1k output tokens (29.3k reasoning), $0.31. At `high` it was 4.8–10.4 s, 71 s, 41.0k (35.3k) and $0.35. So `low` cut reasoning by only about 17%, which fits DeepSeek's `low` being only somewhat lighter than `high` (effort probe above). It reported more findings, so the round wasn't cheaper or shorter. The extras were mostly real loose ends, a couple of them nits. Within the noise of one run, `low` gives no clear gain.
