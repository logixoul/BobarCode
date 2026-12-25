# BobarCode: spec

Working name. BobarCode replaces Fractory's review workflow with something much lighter.

## 1. What it is

A Windows and macOS tool with two exes built from one codebase. It runs a review loop between a **reviewer model** and the **author**: the live Claude Code session that wrote the code.

- `bobar-cli.exe`: headless. Claude calls it from the `/breview` skill (or `/bplan`, which runs the same loop on a plan file, see §12). It does all the work: it runs the reviewer, records everything and decides when the loop ends.
- `bobar-cli` also runs **discussions** (`/bdiscuss`, §8b): several models answer an open question independently, then revise over a few rounds after seeing each other's solutions and messages, and Claude writes the report.
- `bobar.exe`: the desktop app. You open it from the Start menu like any other app. It shows what is going on in all runs, and it is where you decide the disagreements left at the end. It never starts reviewers and never owns a run. If it isn't open, nothing breaks.

**There is no daemon.** The run directory on disk is the only channel between the two. The CLI appends events and writes files; the GUI watches the directory and redraws.

### Design principles
- **Lightweight.** No sandboxes, worktrees, snapshot gates, anonymization or judges. The author edits your working tree directly, the reviewer runs with read-only tools, and nothing is guarded beyond that. The one exception: reviewers read a plain copy of the round's tree, so the author can edit your working tree while they are still reviewing (§5).
- **The CLI owns the loop.** When to stop is decided by the code in §5, from the structured outputs. No model decides it.
- **JSON is the source of truth.** Every model output is validated JSON stored in the run dir. Markdown is only ever rendered from it.
- **Automated tests never call real models.** They use `FakeReviewer`. Real calls happen only in an opt-in smoke script.

### Out of scope
- Implementing features from a prompt: you do that in your Claude Code session.
- Reviewing arbitrary committed work (`--base`, or one older commit on its own). Only a range ending at HEAD is supported (`--from`, §6): its fixes land cleanly as uncommitted changes on top of HEAD.
- Running build/test checks: the author's session runs them with its own tools.
- Token or cost caps: the 5-round cap is the only limit.
- Linux (Avalonia keeps the door open, but nothing is promised).
- Fractory itself. Renaming its old flow to `review-legacy` is a separate task in the Fractory repo.

## 2. The loop as you see it

1. You finish a change in Claude Code, uncommitted.
2. You type `/breview ds-old` (or `/breview ds-old 3` to also review the last 3 commits, if you committed before reviewing).
3. Claude writes a short description of the change and calls `bobar-cli review start --reviewer ds-old --desc -`.
4. The reviewer (DeepSeek through Pi) reviews the uncommitted changes and returns findings.
5. Claude decides fix or reject for each finding, applies the fixes, and calls `bobar-cli review next <run> --response -` with its reasoning.
6. The reviewer re-reviews the new state. It sees the author's response, can withdraw or maintain the findings the author rejected, and can raise new ones.
7. Steps 5–6 repeat until the loop ends (§5): there are no findings, the author and reviewer are deadlocked, or the round cap is hit.
8. If disagreements are left, the CLI opens the GUI on the run. There you mark each one *fix it* or *dismiss* and optionally add a comment, then press Submit once. Claude, which was waiting on `bobar-cli review wait <run>`, gets your decisions and acts on them.
9. Once the run has ended (any way but cancelled, or an error before any review came back), Claude sends its **hindsight** with `bobar-cli review hindsight <run> --input -` (§7). This is a 1–10 usefulness rating for the whole run, the findings it now thinks it accepted or rejected wrongly, and notes on what BobarCode should change. It is a report only: nothing is reverted, and the run's outcome doesn't change. The GUI shows it with the run and compares reviewers by it (§11).

## 3. Repository layout

```
BobarCode.sln
Directory.Build.props          net11.0, nullable, warnings as errors, LangVersion latest
src/Bobar.Core/             class library: everything except UI and argv parsing
src/Bobar.Cli/              console exe, AssemblyName bobar-cli
src/Bobar.App/              Avalonia WinExe, AssemblyName bobar
tests/Bobar.Core.Tests/     xUnit; FakeReviewer only
skill/breview/SKILL.md       the author's skill (installed to ~/.claude/skills/breview/, and ~/.commandcode/skills/breview/ when Command Code is installed)
skill/bplan/SKILL.md           writes the agreed plan to a file and runs breview's loop on it (installed to ~/.claude/skills/bplan/)
scripts/smoke.ps1              opt-in real-model smoke test (cheapest reviewer by default)
scripts/make-ico.ps1           regenerates src/Bobar.App/Assets/icon.ico from icon.png (exe and window icon)
```

**Stack:** .NET 11, C#, Avalonia 12 (XAML, compiled bindings on by default via `AvaloniaUseCompiledBindingsByDefault`), CommunityToolkit.Mvvm, System.Text.Json with source-generated contexts, System.CommandLine for the CLI.

**Publish:** `dotnet publish` of both exes, self-contained single-file for win-x64, into one folder (`dist/`). Install = copy the folder, add it to `PATH` (so Claude can call `bobar-cli`), add a Start menu shortcut for `bobar.exe`. A `scripts/install.ps1` does all three. On macOS, `scripts/install.sh` publishes for osx-arm64/x64, wraps both binaries in `BobarCode.app` (in `~/Applications`) and links `~/.local/bin/bobar-cli` to the CLI inside it.

## 4. Data and config locations

| What | Where |
|---|---|
| Config (user-editable) | `%APPDATA%\BobarCode\config.json` (written with defaults on first use) |
| Secrets | `%APPDATA%\BobarCode\keys.env` (`NAME=value` lines; never printed or logged) |
| Runs | `%LOCALAPPDATA%\BobarCode\runs\<runId>\` |
| Deleted runs | `%LOCALAPPDATA%\BobarCode\trash\<runId>\` (moved there by the GUI's Delete run; purged after 7 days) |
| macOS | all of the above under `~/Library/Application Support/BobarCode/` |
| Pi's isolated agent dir | `%LOCALAPPDATA%\BobarCode\pi-agent\` (`settings.json`, `models.json`) |
| Pi sessions | `%LOCALAPPDATA%\BobarCode\pi-sessions\` |
| Reviewer picks | `%LOCALAPPDATA%\BobarCode\picks\<id>.request.json` and `<id>.answer.json` (`pick`, §8c; deleted once read) |

`runId` = `yyyy-MM-dd_HH-mm-ss_<name>`, e.g. `2026-11-25_14-30-05_Fractory`: the name is the repo dir name, or a discussion's `--slug`. A same-second collision gets `-2`, `-3`…. No spaces, since the id is typed into shell commands. Runs from before 2026-11-25 keep their old `yyyyMMdd-HHmmss-<repo>-<4 hex>` ids. Lists sort by the start time parsed from either format (`RunIds`). The GUI labels a run `yyyy-MM-dd HH:mm:ss - <name>`, from `run_started` (its time and `name`), never parsed from the id. A review started with `--name` (free text, e.g. "Sidebar grouping by git remote") records that as `name`; its id still uses the repo dir name.

### Run directory
```
<runId>/
  events.jsonl           append-only; the run's source of truth
  run.lock               held (OS file lock) by the CLI process while it works on the run; contains its pid
  run.pid                macOS/Linux only: the holder's pid (there run.lock is locked exclusively, so readers can't read it)
  cancel.request         written by a cancel while a CLI holds run.lock; the CLI notices it and ends the run (§5)
  (a discussion has its own files instead of desc.md and the round files: see §8b)
  desc.md                the description of the change
  round-1/
    tree.txt             git tree sha of the working state this round reviewed (§6)
    diff.patch           base..tree: everything uncommitted
    delta.patch          previous round's tree..this tree (round ≥ 2 only)
    history.md           earlier rounds' findings and author responses, rendered (round ≥ 2 only)
    prompt.md            the exact prompt sent to the reviewer
    reviewer.jsonl       raw reviewer stream (for the GUI's activity logs)
    findings.jsonl       streaming reviewers only, append-only: each finding as it was reported ({"id", ...finding, "t"}), and {"restart": true} where a retried call started over
    verdicts.jsonl       the author's verdicts declared before its response (`review verdicts`), one line per call ({"t", "fix": [ids], "reject": [ids], "ask": [ids]}); display only, except that an ask shows the user the question at once
    review.json          validated reviewer output plus CLI-assigned ids
    response.json        validated author response
    ledger.json          explore runs only: which earlier rejection each P id in the prompt stands for (§8a)
  round-2/ …
  (a parallel review, §5b: each round's prompt.md, history.md, reviewer.jsonl, findings.jsonl and review.json sit in
   round-k/<lane>/, one folder per reviewer; the snapshot, diffs, verdicts and response stay in round-k/)
  user-answers.jsonl     your answers to the author's questions during the loop (written by the GUI, append-only; §5a)
  decisions.json         your decisions (written by the GUI)
  hindsight.json         the author's hindsight on the finished run (§7)
```
State is never stored separately: both exes rebuild it by folding `events.jsonl` (one shared `RunState.Fold` in Core).

### config.json
```jsonc
{
  "maxRounds": 5,
  "reviewerTimeoutMinutes": 30,
  "openGuiOnDecisions": true,
  "reviewerInstructions": "",   // e.g. "Prefer lightweight designs."
  "webSearch": { "env": "BRAVE_API_KEY", "pricePerCall": 0.005 },   // Pi reviewers' web_search (§9); this is the default
  "reviewers": {
    "opus": { "model": "claude-code/claude-opus-5-6", "effort": "low" },
    "ds": { "model": "commandcode/deepseek/deepseek-v4.1-flash-fast", "effort": "high" }
  },
  "providers": {   // merged over the built-in ones
    "acme": {
      "api": "openai-completions", "baseUrl": "https://api.acme.ai/v1", "key": "ACME_API_KEY",
      "quirks": { "sessionHeader": true },
      "models": {
        "acme-large": {
          "context": 1000000, "maxOutput": 128000, "images": true,
          "efforts": { "low": "low", "high": "hard" },
          "price": { "input": 1, "output": 5, "cacheRead": 0.1 }, "tierPrices": { "flex": { "input": 0.5, "output": 2.5 } },
          "extraBody": { "some_field": 1 }
        }
      }
    }
  }
}
```
**How it's read:** `ConfigFile` is the file's shape. `ConfigResolver` merges its `providers` over the built-in ones (`src/Bobar.Core/Config/providers.json`, same format) and resolves each reviewer to a `ReviewerConfig` (kind, provider, model, effort, env...), which is what the code uses and what `run_started` records. Objects merge field by field, `null` removes, anything else (lists too) replaces. Built-in prices and models are never copied into the user's file, so they improve with BobarCode. An unknown field in a reviewer, provider or model is an error.

**Reviewers:**
- A reviewer's **shorthand is its key**. A new config.json has four (`opus`, `ds`, `sol`, `glm`); this spec's other examples (`ds-old`, `sol-old`...) are in `scripts/smoke-config.json`.
- `model` is `<provider>/<model id>`, split at the first slash.
- `effort` (optional): default `medium` if the model offers it, else `high`. A run may use another level with a **reviewer spec** `<shorthand>@<effort>` (e.g. `sol@high`) wherever a shorthand is taken (`--reviewer`, `--models`); the level must be one the model offers, and `run_started` records the config with it applied.
- `hidden: true` (optional): left out of the reviewer picker (§8c, §11); it can still be named.
- `incremental: true` (optional, any kind; experimental): the reviewer returns one finding per reply and is resumed for the next (§5, "Incremental reviewers"). For models that won't report a finding until they're nearly done.
- `serviceTier` (Pi only, optional), e.g. `"flex"`: the provider's service tier, set by a small Pi extension (INFRA_FINDINGS §3). It is priced by the model's `tierPrices`; without one the cost is unknown, never the standard price.

**Providers:**
- `api`: `openai-completions`, `openai-responses`, `anthropic-messages` or `google`, called through Pi; or `claude-code`, the CLI. Built-in providers without a `baseUrl` are ones Pi knows: its URL and model catalog apply, and ours only adds or overrides. Any other needs `api`, `baseUrl` and every model declared (Pi would give an undeclared one the first model's settings).
- `key`: the `keys.env` entry with the API key; `env`: more entries, for a provider that needs several. The reviewer's process gets those and only those.
- `command`: the executable instead of `claude` or `pi` on PATH.
- `quirks` (also per model): `sessionHeader`, `developerRole`, `maxTokensField` (`max_tokens` | `max_completion_tokens`), `effortStyle` (Pi's `thinkingFormat`: `openai`, `openrouter`, `deepseek`...). For a provider Pi doesn't know, every optional field is off by default, since some reject any they don't declare.
- `pi` (also per model): raw Pi settings (its docs/models-configuration.md), merged over what BobarCode generates. The only part of the format tied to Pi.

**Models:**
- `context`, `maxOutput`, `images`. On a provider Pi knows, a model with a `context` replaces Pi's entry; without one it only overrides what it names.
- `efforts`: the levels it offers, lightest first, from off, minimal, low, medium, high, xhigh, max (Claude: low to max). A map gives the value the provider takes for each. A list means they're the same, or, for a model Pi knows, only limits what's offered. `[]`: none. Default: low, medium, high; for a model Pi or Claude Code knows, all. The built-in lists come from the effort probes in INFRA_FINDINGS §4 (levels that make no difference are left out).
- `price` and `tierPrices`: USD per 1M tokens; sources and caveats in INFRA_FINDINGS §1.
- `extraBody`: extra top-level request fields (OpenAI-style APIs), e.g. OpenRouter's `provider` routing.

**Old files:** a config.json from before 2026-12-25 (reviewers with `kind`/`provider`/`thinking`/`env`, one `prices` table) is converted by `OldConfig` when the CLI or the Settings window first loads it, keeping only what differs from the built-in providers. The original is kept as `config.old-format.json`.

**The rest:**
- `reviewerInstructions` is your standing taste for every review, in every repo (empty by default). It goes into the reviewer prompt as its own section, which says the repo's `CLAUDE.md` / `AGENTS.md` wins on conflict. Project-specific rules belong there, not here: the author reads them too. It is also where you say which kinds of findings you want to decide yourself (e.g. "Ask me about anything that changes a public API"): the reviewer marks those `askUser` (§5a), and only those. The GUI's Settings window edits this field, and leaves the rest of the file (comments too) as it is; the rest is edited by hand (Settings → "Open config file").
- A `claude` reviewer on the subscription costs nothing in BobarCode's books. A missing price shows the cost as "unknown", never a guess.
- `webSearch`: the keys.env entry with the Brave Search API key (`env`), passed to every Pi reviewer, and the USD price per search (`pricePerCall`), added to the reviewer's cost. Without the key, Pi reviewers get `web_fetch` only, and the CLI warns once. With searches but no price, the cost is unknown.
- The config file is read fresh on every CLI call. The GUI re-reads it when it changes.

## 5. The loop: exact rules

Round *k* = one reviewer call plus one author response.

**Review k:**
- **k = 1:** the reviewer gets `desc.md` and `diff.patch`.
- **k ≥ 2:** it also gets `delta.patch` (what changed since its last review) and `history.md` (all earlier findings, each with the author's action and reasoning).
- **k ≥ 2 resumes the reviewer's round k-1 session** (its id is in that round's `review_received`), so it doesn't explore the repo again. The prompt is then short: the delta, the updated diff, `history.md`, the author's responses to round k-1 with their ids, the current `reviewerInstructions`, the earlier-findings rules and the output format. If the resume fails (other than by timeout), the round is redone once in a fresh session with the full prompt (`reviewer_retry` with `fresh: true`), and `prompt.md` holds that prompt.

**The snapshot:** before review k, the CLI checks out round k's tree into `%TEMP%\bobar-snapshots\<data-dir hash>\<runId>\` with a temporary index (`read-tree` + `checkout-index --prefix`; the real index is untouched). Every reviewer's cwd is that copy, which is deleted when they are done (also when the checkout fails). Git LFS files stay pointer files (`GIT_LFS_SKIP_SMUDGE=1`), and submodules aren't checked out: the copy has only their commit pointers. It is outside the run dir because it holds the repo's files unredacted; before each round, the CLI deletes any other run's snapshot under its own data dir's folder whose run no live CLI holds (`run.lock`), so one left behind by a killed or crashed CLI doesn't linger. The path is the same every round, because Pi and Claude resume a session only from the cwd it was recorded in. Ignored files (dependencies, build output) aren't in the copy, so reviewers don't see them.

**Streaming reviewers** (Pi): the reviewer reports each finding with a `report_finding` tool call as soon as it has checked it, and ends with `DONE` (§7). The CLI appends each reported finding to `findings.jsonl` as it arrives. `bobar-cli review stream` prints them, so the author can fix them in the working tree while the reviewer works on the copy. Nothing else changes: the round still ends when the reviewer does, `review.json` holds the reported findings in id order, and the author answers them all at once with `next`. If a reviewer call in a fresh session is retried (round 1's transient retry, or a fresh session after a failed resume) after reporting something, a `{"restart": true}` line is appended: the findings before it no longer count, and ids are reused. A call that resumes a session (a transient retry in round ≥ 2, a repair) keeps what was reported, since the session holds those calls, and numbering continues after them. Refs are made repo-relative before they are written, so the author is never pointed into the snapshot, and string values are redacted before serializing.

**Incremental reviewers** (`incremental: true`, any kind; experimental, see INFRA_FINDINGS §7): for reviewers that hold every `report_finding` call until they're nearly done. Instead of the tool, the prompt asks the reviewer to return its findings JSON (§7) with exactly one finding, as soon as it has checked it (a reply with several is still taken, as a batch). The CLI validates the batch (one repair turn, in the session), streams each finding exactly as above, and resumes the session with the ids it recorded, asking for the next batch. A turn that returns `{"findings": []}` ends the round. The round's review is every batch in order, under the round's session; usage, searches and time add up over the turns. The round timeout covers all its turns. A call in a fresh session (round 1's transient retry, a fresh session after a failed resume) starts the round over, as above. A transient retry of a call that resumes a session carries on from the last successful turn, sending the prompt that failed again rather than the round's prompt, so nothing is reported twice. Usage counts every successful turn of every attempt.

Each finding returned may carry `previousId`, meaning "this is my earlier finding X again". Every earlier finding the author rejected that the reviewer does not repeat counts as **withdrawn**.

**Stopping**, checked after each step:

| When | Condition | Result |
|---|---|---|
| after review k | 0 findings | **awaiting decisions** (questions) if a question is still unanswered, else **done: clean** |
| after response k | k = `maxRounds` and ≥ 1 rejected | **awaiting decisions** (cap) |
| after response k | k = `maxRounds` and 0 rejected | **done: cap** (the last fixes are not re-reviewed; the summary says so) |
| after response k | author accepted ≥ 1 | next round |
| after response k | author accepted 0, and every finding in round k it didn't ask about is **maintained** (its `previousId` points to a finding the author rejected in round k−1) | **awaiting decisions** (deadlock) |
| after response k | author accepted 0 and rejected 0 (it asked about every finding) | **awaiting decisions** (questions) if a question is still unanswered, else **done: decided** |
| after response k | author accepted 0, and some finding is new (or repeats a previously *accepted* one) | next round, so the reviewer can defend the newly rejected ones |

Findings the author asked the user about (`ask`, §5a) sit out the table: they are neither accepted nor rejected. The user's fix answers handed to the author with round k's findings count as accepted in round k (the author applies them with its own fixes, so the next review sees them). The cap rows count unanswered questions like rejections: k = `maxRounds` with ≥ 1 rejected or ≥ 1 unanswered question awaits decisions.

Severities are `bug | risk | design | nit`, and all of them count, nits included.

**Awaiting decisions:** the panel lists the findings the author rejected in the last round, each with its thread across rounds, and every question the author asked that the user hasn't answered yet (`awaiting_decisions.asked`). `bobar-cli review wait <run>` blocks until `decisions.json` exists, prints the decisions (and any answers the author doesn't have yet) and ends the run as **done: decided**.

## 5a. Asking the user

- **The flag.** A reviewer finding may carry `askUser: true`. The prompt allows it only when `reviewerInstructions` is set, and only for the kinds of findings those instructions say the user wants to decide; explorations never use it. The author may answer a flagged finding `ask` or `reject`, never `fix` (a validation error).
- **The action.** The author may also answer `ask` on any other finding, when it is honestly unsure and the call turns on the user's preferences. An `ask` needs a reasoning: what the user is deciding, and the author's view. `review verdicts --ask` declares it early.
- **Notification.** When an `ask` first appears (in `review verdicts`, or in the response if it wasn't declared), the CLI shows a desktop notification (a Windows toast through Windows PowerShell's WinRT access, shown as "BobarCode" once install.ps1 registered that app id, with a click opening the run through the `bobar:` scheme; a macOS banner via `osascript`). It doesn't open the GUI.
- **Answering.** The GUI shows each question as a card below the table while the loop goes on. Its Send appends `{"t", "id", "decision": "fix|dismiss", "comment"}` to `user-answers.jsonl`; the first answer per id counts. The GUI is the file's only writer, so this takes no lock (the CLI may hold `run.lock` for the whole review).
- **Delivery.** Each result that ends a review round or the loop (`findings`, `done`, `awaiting_decisions`, `decided`) starts with "## The user answered your questions" when there are answers the author doesn't have yet, and the CLI records them as `answers_delivered` with that round. In the loop the author applies the fix answers with that round's fixes; its response still answers only the round's ids.
- **Right away.** `review answers <run>` prints each answer within about a second of its Send, for an author whose agent has a tool that delivers lines as they arrive (Claude Code's Monitor), armed at the first `ask`. The author applies a fix at once, also while a review is running, since reviewers read a snapshot (§5). It is only a head start: it records nothing, and the next result repeats the answers as above, so §5 doesn't depend on it.
- **The reviewer** sees the asks and the user's answers in `history.md` and the resume prompt, and is told not to report asked findings again.

**Other endings:**
- **cancelled:** `bobar-cli review cancel <run>`, or Cancel in the GUI. If a CLI holds `run.lock`, cancel writes `cancel.request` in the run dir; the CLI polls for it, kills its reviewer tree and ends the run itself, so its caller gets `STATUS: cancelled` (with the reason and "don't retry") rather than a killed process. Only if it hasn't done so within 10 s is the CLI's tree killed.
- **error:** the reviewer failed twice, or crashed.

Both are final.

**After the end:** the hindsight (§7) is recorded after `run_finished`, for every outcome except cancelled, and except an error before any review came back (nothing to rate). It never changes the outcome or reopens the loop.

## 5b. Several reviewers in parallel

`review start --reviewer ds,sol@high` (up to 26, none named twice; explore runs take one) runs one **lane** per reviewer, with ids `a`, `b`, … in the order given. `run_started.lanes` lists them (id, shorthand, spec, resolved config); `reviewer` is the specs joined with ", " and `reviewerConfig` the first one's. A single reviewer keeps everything as before.

- **Rounds are synchronized.** Review k calls every lane still going, at once, on one shared snapshot; the round ends when all have returned. Each lane has its own session, history (its own findings and the author's answers to them), prompt and files (`round-k/<lane>/`). Finding ids carry the lane: `R2a.3`. No lane sees another's findings; the author answers all of them in one response and may fix a shared problem once.
- **A lane goes on** while §5's table, applied to its own findings and the author's answers to them, says "next round"; a lane with no findings is done (clean). The run goes on while any lane goes on and k < `maxRounds`. When none does, it ends: **awaiting decisions** with the rejects from each lane's last round (deadlock; cap if some lane would have gone on), or with open questions, else **done** (clean if every lane's last round was clean, else decided; cap if k hit `maxRounds` with nothing rejected).
- **A failing lane drops out** (`reviewer_dropped`: round, lane, reason) after its own retries; the others go on. If every lane fails, the run ends in an error.
- **Hindsight** adds `reviewers: [{"lane": "a", "usefulness": 1-10, "reason": "…"}]`, required for every lane that returned a review: each reviewer rated as if it had been the only one. `hindsight_submitted.lanes` holds those scores plus each lane's wrongly accepted/rejected counts.
- **The GUI** shows one row per lane in each round (the round number on its first), each with its own chips, counts, time, cost and Activity button; the Hindsight section lists each reviewer's rating.

## 6. Capturing "the uncommitted changes"

The working tree is snapshotted with a **temporary git index**, so your real index, stash and branches are never touched:

```
GIT_INDEX_FILE=<round dir>\index  git read-tree <base>
GIT_INDEX_FILE=<round dir>\index  git add -A
GIT_INDEX_FILE=<round dir>\index  git write-tree      → tree sha (tree.txt)
```

- `<base>` is where diffs start: `HEAD` at `start`, or with `--from <rev>` the first parent of `<rev>` (the empty tree for a root commit). The temp index is always seeded (`read-tree`) from `HEAD` at `start` (`seed`), not from the base: otherwise a file committed in the range that `.gitignore` matches would be skipped by `add -A` and show as deleted. Both are recorded in `run_started`.
- `--from <rev>` must be HEAD or an ancestor of it. The commits are `git log --reverse --first-parent <base>..HEAD`; their messages, oldest first, become `desc.md`, followed by `--desc` as the author's notes (optional with `--from`). Uncommitted changes are part of the review too, and fixes land uncommitted on top of HEAD.
- Every round diffs against that same base, so it doesn't matter if something gets committed mid-run (the skill tells Claude not to commit).
- `diff.patch` = `git -c core.autocrlf=false diff --ignore-cr-at-eol <base> <tree>`.
- `delta.patch` = the same between the previous round's tree and this one.
- `git add -A` respects `.gitignore` and includes untracked files. Its blobs go into the repo's object store as loose objects, which is harmless; `git gc` cleans them up.
- `start` fails with a clear message if the diff is empty (with `--from`: the range plus the working tree makes no net change).

All git and child processes are spawned with `ProcessStartInfo.ArgumentList` (never a command string). Process trees are killed with `Process.Kill(entireProcessTree: true)` on cancel, timeout or Ctrl+C.

## 7. Structured outputs

Every output is validated in code (required fields, enums, ids). On a validation failure the CLI does **one repair turn**: it resumes the reviewer session, sends the error text, and validates again. A second failure is an error.

### Reviewer output
```jsonc
{
  "findings": [
    {
      "severity": "bug",                       // bug | risk | design | nit
      "title": "Null deref when the list is empty",
      "explanation": "…what is wrong, why, and what to do instead…",
      "refs": ["src/Foo.cs:42"],               // repo-relative path:line; may be empty
      "previousId": "R1.3",                    // optional: this is my earlier finding R1.3 again
      "askUser": true                          // optional, §5a: the user decides this one
    }
  ]
}
```
**Streaming reviewers** (§9) don't return this JSON. They call `report_finding` once per finding, with the same fields, and end with the text `DONE`. The tool checks `previousId` and non-empty `title`/`explanation` itself (a failed call goes back to the model to correct) and numbers the findings: its reply is `Recorded as R<k>.<n>`. Their review output is the reported findings, in that order, once their final text is just `DONE` (any case, markdown and a full stop aside; "DONE, but…" doesn't count). Without `DONE`, a final text holding a `{"findings": [...]}` object is used as for any other reviewer, but only if nothing was reported. Anything else gets the repair turn: a refusal, prose, or reports without `DONE` (the review may be unfinished). The repair resumes the session with the tool on: findings already reported count, it is asked to finish and say `DONE`, and numbering continues.

The CLI assigns the ids `R<k>.<n>` and stores them in `review.json`. It doesn't validate refs beyond a warning (shown in the GUI) when a path doesn't exist. A `previousId` that doesn't name an earlier finding is a validation error.

### Author response (sent on stdin by Claude)
```jsonc
{
  "responses": [
    { "id": "R2.1", "action": "fix",    "reasoning": "Right; added the empty check." },
    { "id": "R2.2", "action": "reject", "reasoning": "The list is never empty here: Bar() guarantees ≥1 item (Bar.cs:17)." },
    { "id": "R2.3", "action": "ask",    "reasoning": "Renaming the public method breaks callers; I'd keep the old name as an alias." }
  ]
}
```
It must answer exactly the round's ids, each once. `ask` (§5a) isn't allowed in an exploration's answer. A mismatch → exit code 2 with the error on stdout, so Claude fixes it and calls again. No round is consumed.

### decisions.json (written by the GUI)
```jsonc
{ "decisions": [ { "id": "R3.1", "decision": "fix", "comment": "Agree, but keep the old overload." },
                 { "id": "R3.2", "decision": "dismiss" } ],
  "comment": "optional overall note" }
```

### hindsight.json (sent on stdin by Claude after the run ended)
```jsonc
{
  "usefulness": 7,                                                   // 1..10, anchors below
  "acceptedWrongly": [ { "id": "R1.2", "why": "Defensive null check; the caller guarantees non-null." } ],
  "rejectedWrongly": [ { "id": "R2.3", "why": "I talked the reviewer out of it, but it was right." } ],
  "notes": "…Markdown: why this rating, and what (if anything) BobarCode should change…"
}
```
- `acceptedWrongly` ids must be findings the author answered `fix`, in any round. Fixes the user ordered in the GUI aren't the author's calls, so they don't count.
- `rejectedWrongly` ids must be findings the author answered `reject`, in any round. That includes findings the reviewer then withdrew and ones the user sided with the author on.
- Each item needs a `why`, no id may appear twice, and `notes` must be non-empty.
- Failing any of these rules → `invalid_hindsight`, exit 2. Sending a hindsight again replaces the earlier one.

**The rating counts how many significant or severe issues the run caught, not just the worst one.** Wrong findings and churn pull it down; cost doesn't count (the GUI shows cost next to the rating). The anchors (`Hindsight.Anchors` in Core) are:

| | |
|---|---|
| 1 | Net harm: wasted time or pushed me into worse code |
| 2 | Nothing useful, only noise |
| 3 | Only nits |
| 4 | One or two minor improvements |
| 5 | Several minor improvements |
| 6 | Made useful suggestions |
| 7 | Caught a significant issue |
| 8 | Caught several significant issues |
| 9 | Caught a severe issue |
| 10 | Caught several severe issues, or a severe one plus significant ones |

The terms are defined as follows:
- **Severe:** wrong results, data loss, a security hole, or a crash on a main path.
- **Significant:** a real bug or design flaw worth fixing before merge.

## 8. CLI contract

Every command prints **one result to stdout**. It is Markdown for Claude to read, and its first line is machine-parsable: `STATUS: <status> run=<runId> [round=<k>]`. Progress lines (the same text as the GUI summary, §10) go to stderr.

| Command | Does | Result statuses |
|---|---|---|
| `review start --reviewer <spec> --desc <file\|->` and/or `--from <rev>` [`--repo <dir>`, default cwd] | creates the run and runs review 1 | `findings`, `done`, `cancelled`, `error` |
| `review next <run> --response <file\|->` | records the response, applies §5, then runs the next review if there is one | `findings`, `awaiting_decisions`, `done`, `cancelled`, `error`, `invalid_response` (exit 2) |
| `review stream [<run>] [--round <k>]` [`--repo <dir>`] | read-only, takes no lock: prints round k's findings as a streaming reviewer reports them (one `### R<k>.<n> [severity] title` block each), then a line starting `END` once the round's review is in or the run ended. A `RESTART` line means the reviewer started the round over. Without a run, it waits up to 2 min for the first run of `--repo` (default cwd) that starts after it was called, prints `RUN <runId> round=1` (so the author has the id for `review verdicts` before `start` returns), and streams round 1; so it is armed before `start`. Without `--round`, the run's latest round. A round that won't happen because the run is awaiting decisions also ends it. The skill streams it with a tool that delivers output lines as they arrive (Claude Code's Monitor) when the author's agent has one | n/a (exit 0, or 1 when there is no run) |
| `review verdicts <run> [--fix <ids>] [--reject <ids>] [--ask <ids>]` | lock-free: before applying fixes, the author declares which of the current round's findings (in `review.json`, or streamed so far) it will fix, which it rejects and which it asks the user about, appended to `round-k/verdicts.jsonl`. A later call overrides an earlier one per id; lines from before a streaming `RESTART` don't count. `--fix` on a finding flagged `askUser` is refused. Display only (the GUI shows them until `response.json` exists; a new ask notifies the user and shows them the question at once); never affects §5 | `verdicts_saved`, `invalid_verdicts` (exit 2), `error` |
| `review answers <run>` | read-only, takes no lock: prints each of the user's answers to the author's questions (§5a) that no result has delivered yet, as the user sends it, then a line starting `END` once the run awaits decisions or has ended | n/a (exit 0, or 1 when there is no such run) |
| `review wait <run>` | blocks until decisions exist (or the run is cancelled) | `decided`, `cancelled` |
| `review cancel <run>` | asks the CLI holding `run.lock` to stop (killing it after 10 s) and ends the run (§5) | `cancelled`; the run's own finished status (`done`, `decided`, `error`) if it had already ended or ends before the cancel takes effect |
| `review show <run>` | prints the current state, e.g. after a lost session | any |
| `review hindsight <run> --input <file\|->` | after the run finished (not cancelled): validates and stores the author's hindsight (§7) | `hindsight_saved`, `invalid_hindsight` (exit 2), `error` |
| `runs` | lists recent runs | n/a |

`findings` output: a header line with counts, then one block per finding:
```
### R2.1 [bug] Null deref when the list is empty   (maintained from R1.3)
src/Foo.cs:42
…explanation…
```
then a reminder of the response format and the exact `next` command line. `awaiting_decisions` output: "the user is deciding in BobarCode; run `bobar-cli review wait <run>` in the background". `decided` output: each decision and comment, plus "apply the findings marked fix; then report to the user".

Concurrency: a command on a run that another process holds `run.lock` on fails at once with a clear message.

## 8a. Explore runs

A one-shot exploration of the whole repo, used by the `bexplore-cleanup` skill (§12). Same run dir, events, reviewers, streaming and hindsight as a review, but one reviewer call and no diff.

| Command | Does | Result statuses |
|---|---|---|
| `explore start --reviewer <spec> --prompt <file\|->` [`--repo <dir>`] | creates the run (`kind: "explore"`, maxRounds 1): snapshots the working state, writes the task to `desc.md`, and makes one reviewer call | `findings`, `done` (no findings), `cancelled`, `error` |
| `explore finish <run> --response <file\|->` | the author's answer: `{"responses": [{"id", "action": "fix"\|"reject", "reasoning"}]}`, where `fix` means accepted (the author implements every accepted finding), every finding is answered, and a reject needs a reasoning. Ends the run `explored` | `done`, `invalid_response` (exit 2), `error` |

- Finding ids are `E.<n>`. `review next` refuses an explore run, and `explore finish` refuses a review run or an explore run that isn't waiting for the author (answered, cancelled). `review show`, `stream`, `verdicts` (display only: "accept"), `cancel` and `hindsight` work on both; their messages point an explore run at `explore finish`.
- There is no user-decisions step: the author's answer is final, and the GUI shows it.
- **Prompt:** the task, the repo's `CLAUDE.md` / `AGENTS.md`, `reviewerInstructions`, the rule that each title names the symbol it is about (line numbers drift), and the **past rejections**: one line per record, `P<n>  <paths>  <title> - rejected: <reason>`, with "don't propose these again unless you have a new argument; if you do, set `previousId` to its P id". `previousId` must name one of them.
- **The ledger** (`ExploreLedger.Build`, pure) is built from the files of every finished (`explored`) explore run of the same repo, oldest first by start time: each rejected finding becomes a record (refs without line numbers, title, reason). A finding whose `previousId` names a P id (resolved through that run's `ledger.json`) replaces the record it re-proposes, so only the latest verdict of each chain counts: a re-proposal the author accepted drops the old rejection. All records go in the prompt, with no cap.
- `review start --plan` marks a review of a plan file (`/bplan`): it runs as any review, recorded as `kind: "plan"`; the GUI's sidebar badge shows PLN instead of REV.
- `review start --name <text>` gives the run a human-readable name for the GUI (whitespace collapsed to single spaces; blank or absent: the repo dir name). The skills have the author make one up from the change under review.

## 8b. Discussions

Several models (the **participants**) discuss an open question as peers, over a fixed number of rounds. Claude (the author) then writes the report. Used by the `bdiscuss` skill (§12). Content is free-form Markdown in a thin JSON wrapper; nothing is scored or arbitrated between participants.

| Command | Does | Result statuses |
|---|---|---|
| `discuss start --models <a,b,…> --prompt <file\|-> --slug <slug> [--dir <dir>] [--rounds <n>] [--image <file>]…` | creates the run (`kind: "discuss"`) and runs every round | `discussed`, `cancelled`, `error` |
| `discuss ask <run> --questions <file\|->` | once per run, after the rounds: stores the questions and opens the GUI (if `openGuiOnDecisions`); says whether it opened | `awaiting_answers`, `invalid_questions` (exit 2) |
| `review wait <run>` | on a discussion: blocks until `answers.json` exists, then prints the answers | `answered`, `cancelled` |
| `discuss report <run> --input <file\|->` | the author's Markdown report; ends the run as `reported` | `reported`, `error` |
| `review show`, `cancel`, `hindsight`, `runs` | as for reviews | as now |

- `--models`: at least two configured shorthands, each optionally `@<effort>` (§4). They become dir names, so only `[A-Za-z0-9_-]+`, distinct ignoring case, and no Windows reserved names. `--slug`: `[a-z0-9-]{1,40}`. `--rounds`: 2–10, default 4. `--dir` must exist; it needn't be a git repo.
- **Images:** `--image` (repeatable) attaches images, e.g. screenshots, to the question. Each must be PNG, JPEG, GIF or WebP, judged by its first bytes (both Claude Code's `Read` and Pi's `read` take these natively, INFRA_FINDINGS §2–3); anything else fails the start before a run exists. They are copied unchanged to `<run>/attachments/<n>-<name>.<ext>` (binary, so not through the redactor) and listed in `run_started.images`. Round 1 and every fresh-session prompt list their absolute paths under the question and ask the participant to look at each with its read tool, or to say so if it can't see images. The GUI shows them as thumbnails under the question; a click opens one in the OS viewer.
- **Rounds:** round 1: each participant answers on its own, in a fresh session. Round k ≥ 2 resumes its own session and gets everyone else's latest solution (a dropped-out participant's marked as its last). From round 3 on, it also gets every message sent in round k−1, labeled from → to, with one to an unknown, dropped-out or self recipient shown as undelivered. The task: consider the others' views, adopt what's useful (only when actually persuaded: don't merge just to agree), and write the full revised solution. Messages may be sent in rounds 2 to R−1; any sent in round 1 or the final round are ignored. All live participants run in parallel; the next round starts when all have replied or dropped out.
- **Output:** `{"solution": "<markdown>", "messages": {"<participant>": "<markdown>"}}`, as Claude's structured output or Pi's final JSON. It gets the usual retry, fresh session after a failed resume, and one repair turn. A participant that still fails **drops out** (`discusser_dropped`), and the others carry on.
- **Ending (code decides):** after round R; or early, after any round, when fewer than two participants are left. If any participant ever produced a solution, the run waits for the report (`discussed`, with each participant's latest `solution.md`). Otherwise it ends `error`.
- **Tools:** with `--dir`, cwd = that folder, read-only file tools plus web tools. Without it, cwd = `<run>/cwd/` (empty) and web tools only, plus the read-only file tools when images are attached (to view them). The prompt includes neither `reviewerInstructions` nor the repo's `CLAUDE.md` (participants are told to read it if present).
- **Run dir:** `prompt.md` (the question); `attachments/` (the images); `round-k/<shorthand>/{prompt.md, reviewer.jsonl, output.json, solution.md}`; `questions.json`, `answers.json` (written by the GUI, atomically), `report.json` (`{"markdown"}`), `hindsight.json`.
- **Questions:** `{"questions": [{"id", "title", "context", "options": [{"label", "description"}]}], "decided": "<markdown>"}`, with 2–4 options each and unique ids. **Answers:** `{"answers": [{"id", "option": <0-based index>, "comment"}], "comment"}`. Every question gets an option or a non-empty comment.
- **Hindsight:** `{"score": 1-10, "reason", "notes"}`, with no anchors; accepted only after `reported`. Discussions don't count in the Reviewers stats.

## 8c. Picking the reviewer

| Command | Does | Result statuses |
|---|---|---|
| `pick [--for <purpose>] [--multi]` | asks the user in the GUI which reviewer (with `--multi`, which models, at least two) and at what effort, and prints `PICKED: <spec>[,<spec>…]` for the author to pass to `--reviewer` / `--models`. `--for` (`[a-z0-9-]{1,40}`, default `review`) names what it's for, e.g. `breview`: the GUI preselects the last pick made for it | `picked`, `cancelled` (the user cancelled; exit 1), `error` |

It writes `picks/<id>.request.json` (purpose, multi, `until`: when it stops waiting) in the data dir and starts `bobar --pick <id>` (handed over the pipe to a running GUI, §11), always, whatever `openGuiOnDecisions` says. Then it polls for `picks/<id>.answer.json` (`{"picks": ["sol@high"]}` or `{"cancelled": true}`) for up to 30 minutes, checks the specs resolve (§4), and deletes both files on its way out, including when interrupted or timed out; a hard-killed CLI's files are swept by the next `pick` after a day. Like `decisions.json`, files are the only channel; no run exists until `start`. The skills call it when the user names no reviewer (§12).

## 9. Reviewer adapters

Interface (Core):
```csharp
interface IReviewer {
  Task<ReviewerResult> RunAsync(ReviewerCall call, CancellationToken ct);
  Task<ReviewerResult> RepairAsync(ReviewerResult previous, string error, CancellationToken ct);
  bool StreamsFindings => false;   // true: reports findings through call.OnFinding (report_finding), §5
}
// ReviewerResult: final text, parsed JSON (or null), usage {input, output, cacheRead, cacheWrite}, requested/resolved model, session id, duration.
```
`FakeReviewer` returns scripted outputs per round, for tests. With `streams: true` (or `BOBAR_FAKE_STREAM=1` for `--reviewer fake`), it reports each scripted finding through `OnFinding` and returns `DONE`.

**Common to both adapters:**
- The prompt goes over **stdin**, never argv.
- cwd = the round's snapshot (§5).
- Tools: read-only (read/grep/find/ls), never a shell, plus web tools: Claude's `WebSearch`/`WebFetch` (pre-approved with `--allowedTools`); Pi's `web_fetch`, and `web_search` (Brave) when the key is set, from the `bobar-web.js` extension. Tools are chosen per call (`ReviewerCall.FileTools`): a discussion without a folder gets web tools only. Claude's `--json-schema` is per call too (findings, or a discussion turn).
- The reviewer reads `diff.patch` etc. from the round dir by absolute path.
- The prompt tells it to read the repo's `CLAUDE.md` / `AGENTS.md` if present. Harness context loading is off, so both kinds behave the same.
- The prompt includes `reviewerInstructions` (§4) when set (a resume prompt repeats the current ones as replacing earlier ones, or says there are none now), and from round 2 on tells the reviewer that new findings should be as serious as round-1 ones, not ever smaller edge cases (problems the fixes introduced still count).
- The full raw stream goes to `reviewer.jsonl`.
- Requested and resolved model ids and reasoning levels go into the `review_received` event.

The flags below were verified in Fractory; details, provider quirks and prices are in `INFRA_FINDINGS.md`.

**Pi (`kind: "pi"`):**
```
<node> <pi's cli.js> --mode json --provider <p> --model <m> --thinking <t>
  --no-extensions --no-skills --no-prompt-templates --no-mcp --no-context-files
  --tools read,grep,find,ls,report_finding -e <pi-agent dir>\bobar-report-finding.js
  --session-dir <pi-sessions>
  [--session <id>]   (round ≥ 2 and repair turn)
env: PI_CODING_AGENT_DIR=<pi-agent dir>, BOBAR_ROUND=<k>, BOBAR_EARLIER_IDS=<ids, comma-separated>,
     plus the provider's `key` and `env` entries (§4)
```
- **Launching:** on Windows `pi` is an npm `.cmd` shim. Resolve it to its `node` + JS entry and spawn that directly; going through `cmd.exe` mangles arguments. On macOS it is a symlink to the JS entry, resolved through the link.
- **Agent dir:** before each call, write `models.json`, generated from the configured providers (`PiModels`, §4; keys appear only as `$NAME`), the retry settings (`settings.json`) and our extensions.
- **Streaming:** Pi reviewers stream (§5). `report_finding` comes from a small extension that BobarCode writes into the agent dir (`PiReviewer.ReportExtension`), loaded with `-e` through Pi's own extension API (`pi.registerTool`). Explicit `-e` paths load despite `--no-extensions`. The tool writes nothing: it validates and numbers the finding and returns it in `details`. The adapter picks it up from the successful `tool_execution_end` events in the stream, and the engine writes it, redacted, to `findings.jsonl`. Pi has no `write` tool here.
- **Output:** the final message is `DONE`. A Pi reviewer that ignores the tool and returns the JSON object instead is still handled (§7): the adapter takes the text of the last assistant `message_end`, strips a code fence if any, and parses it.
- **Failure:** a last assistant message with `stopReason` `error`, `aborted` or `length` is a failure, even with exit code 0.
- **Usage:** sum `message_end(role=assistant).message.usage` (never `message_update`).
- **Effective reasoning level:** `message_end.message.thinkingLevel`.
- **JSONL framing:** split on `\n` only.

**Claude (`kind: "claude"`):**
```
claude -p --output-format stream-json --verbose --model <m> --effort <e>
  --session-id <uuid> | -r <uuid> (round ≥ 2 and repair)
  --tools Read,Grep,Glob --permission-mode dontAsk
  --setting-sources "" --strict-mcp-config --add-dir <run dir>
  --json-schema <reviewer schema>
```
- **Env:** delete `ANTHROPIC_API_KEY`, `ANTHROPIC_BASE_URL`, `ANTHROPIC_AUTH_TOKEN` from the child env. **Never `--bare`.** Fail the call unless `system/init.apiKeySource == "none"`, so it never bills an API key.
- **Output:** `result.structured_output`.
- **Quota:** a `rate_limit_event` with a status other than `allowed*` (and no overage in use) is reported as "Claude quota exhausted until <resetsAt>".

**Transient errors** (429, overloaded, network): Pi retries internally (agent dir settings). On top of that, the CLI retries a failed reviewer call **once** after 60 s, or after the Retry-After from the error text if there is one (cap 15 min). The retry is shown in the summary feed.

**Timeout:** `reviewerTimeoutMinutes` kills the process tree, which is an error.

**Cost** = tokens × `prices["<provider>/<model>"]`, computed by the CLI. Vendor-reported cost is ignored. While a Pi round is in progress, the GUI shows its cost so far (`LiveCost`: the per-message usage in that round's `reviewer.jsonl` × the same price table, retried attempts included) in the round's row and in the total. Display only, never recorded.

## 10. Events and the summary feed

`events.jsonl` lines are `{ "t": "<ISO time>", "type": "...", ... }`:

| type | fields |
|---|---|
| `run_started` | repo, base, seed, commits (sha + message; `--from` only), reviewer shorthand + resolved config, maxRounds; `kind: "explore"` for an explore run, `"discuss"` for a discussion, `"plan"` for a plan review (`--plan`) (absent: a code review); `name`, the display name (a review's `--name`, else the id's name part); `project`, the main checkout's folder name from `git rev-parse --git-common-dir` (the same for all of a repo's worktrees; absent outside git) |
| `review_requested` | round, lanes (a parallel review, §5b: the lanes called) |
| `reviewer_retry` | round, reason, delaySeconds, fresh (a failed resume redone in a fresh session); lane, in a parallel review (as for `reviewer_repair` and `review_received`) |
| `reviewer_dropped` | round, lane, reason: a parallel review's lane that failed (§5b) |
| `review_received` | round, counts by severity, maintained/new/withdrawn counts, durationMs, usage, costUsd (or null), models, reasoning, sessionId |
| `author_responded` | round, fix counts by severity, reject count, asked count; lanes (fix and reject count per lane, §5b) |
| `awaiting_decisions` | round, ids, reason (`deadlock`\|`cap`\|`questions`), asked (the ids among them that are open questions) |
| `answers_delivered` | round, fix ids, dismiss ids: the user's answers (§5a) the CLI handed to the author |
| `decisions_submitted` | fix/dismiss counts |
| `run_finished` | outcome (`clean`\|`cap`\|`decided`\|`cancelled`\|`error`\|`explored`), message |
| `hindsight_submitted` | usefulness, acceptedWrongly and rejectedWrongly counts (after `run_finished`; the last one wins). A discussion's score is in `usefulness` |
| `discuss_round_started` | round, live (the participants called) |
| `discusser_replied` | round, discusser, durationMs, usage, costUsd, models, reasoning, repaired, sessionId, webSearches, solutionChars, messagesTo |
| `discusser_retry` / `discusser_repair` | as `reviewer_retry` / `reviewer_repair`, plus discusser |
| `discusser_dropped` | round, discusser, reason |
| `discussion_ended` | round, live, early |
| `questions_asked` / `answers_submitted` | count |

Secrets never appear in events: a single redactor masks every `keys.env` value in anything written to the run dir.

`Summary.Lines(RunState)` in Core is a pure function that turns the state into the feed. The CLI prints it to stderr as it goes. For example:

```
Requesting review from ds-old (DeepSeek-V4.1-Flash-ultra)…
Reviewer returned 6 findings: 1 bug, 2 risk, 1 design, 2 nit.        1m48s · $0.004
Author will fix 1 bug, 1 risk, 1 nit; rejects 3 (and is now acting on them…)
Sending the author's response to the reviewer and requesting re-review…
Reviewer returned 2 findings: 1 risk (maintained), 1 nit (new); withdrew 2.   2m03s · $0.005
Author will fix none; rejects 2.
Sending the author's response to the reviewer and requesting re-review…
Reviewer returned 1 finding: 1 risk (maintained); withdrew 1.         0m55s · $0.003
Author will fix none; rejects 1.
Reviewer and author disagree on 1 finding. Waiting for your decision…
You decided: fix 1. Ending review session.
```

- The line for a step in progress carries a live "…" with the elapsed time. The GUI's round table also shows the time since the last reviewer activity ("Reviewing… last activity Ns ago"). That is how a stuck model shows up.
- "(and is now acting on them…)" stays on until the next event arrives.

## 11. GUI (`bobar.exe`)

**Single instance:** a named mutex. A second launch passes its arguments (e.g. `--run <id>`, `--pick <id>`) over a named pipe to the first instance, which comes to the front, and then exits.

**Reviewer picker** (`--pick <id>`, from `bobar-cli pick`, §8c): a small window, owned by the main one but not modal, listing the config's reviewers that aren't `hidden`: a radio button (checkboxes with `multi`), the shorthand, the model, the price per 1M input / output tokens, and an effort dropdown with the reviewer's levels (plain text for a single level), preset to the configured effort. The last pick for the same purpose (kept in `gui.json`) is preselected, else the first reviewer (nothing with `multi`). Choosing an effort (closing a row's dropdown) ticks its row. OK (Enter; needs one reviewer, or two models with `multi`) writes the answer and remembers it; Cancel, Esc or closing the window answers cancelled. An answer it couldn't write is shown in the window, which stays open. It closes by itself once the request file is gone or its `until` has passed (the CLI stopped waiting, or was killed). A single pick (not an explore's) notes at the bottom that a parallel run (§5b) takes the list on the skill's command line instead.

**Window:**
- **Menu:** a hamburger button flush with the window's top-left corner (on macOS, right of the traffic lights), full title-row height, so when maximized the screen's top-left pixel opens it. Its entries: **Settings**, **Model stats** and **Quit** (closes the window).

  **Model stats**, a modal with three tabs:
  - **Reviewers:** one row per reviewer shorthand, kind, provider and model, over finished runs (cancelled ones excluded). Each row shows runs, rated runs, average usefulness, average cost and time per run (error runs excluded: the failed call's time and cost aren't recorded), and "N of M fixes" accepted wrongly / "N of M rejects" rejected wrongly, over rated runs (`ReviewerStats.Build` in Core, pure). The first column is the user's own 1–5 star rating of the row (click a star to rate, the same star again to clear), kept in `gui.json` keyed by reviewer and model; rows sort by it, highest first, unrated last, keeping `Build`'s order within a rating.
  - **Leaderboard** (`Leaderboard.Build` in Core, pure, derived from the runs, nothing persisted): reviewers compared head to head in parallel reviews (§5b). A reviewer here is its provider (`anthropic` for Claude), model, effort, service tier and incremental flag, not its shorthand. Each pair of lanes in a run gives one observation per axis: strength (the difference of their per-reviewer hindsight ratings), time (ln of the duration ratio) and cost (ln of the cost ratio; reviewers with no price, e.g. Claude's subscription, are left out). Error runs count for strength only, dropped lanes for none, cancelled runs not at all. Per axis and per connected group of reviewers, least squares fits one score per reviewer (mean 0), with σ² from the residuals (floored: 1 point, 0.25, 0.25); A is clearly better than B when the gap exceeds 2 standard errors of the difference. That partial order is shown as tiers (longest chain of reviewers clearly better), with the score (±1 SE; time and cost as ×ratio to the group's typical reviewer) and whom each clearly beats. **Pareto layers** combine all three axes on the point estimates: layer 1 holds the reviewers no other dominates (at least as good on all three, better on one), and so on; reviewers missing an axis are listed apart.
  - **Notes:** every hindsight, newest first: rating, repo, reviewer, the regret counts and the notes.

  **Settings**, a modal that picks the theme (System, Light or Dark) and, on Windows, the backdrop both panes show through (Blurred wallpaper, Mica or Acrylic, all composed by Windows so they keep up with a moving window; the run pane's tint is denser): each previewed at once, kept in `gui.json` on Save, reverted on Cancel; it also edits `reviewerInstructions` (§4), saving config.json (rewritten from the parsed config, so comments and unknown keys are dropped; a broken file is never overwritten). Its **Open config file** button opens `config.json` with the system's default app for `.json` (`Process.Start` with `UseShellExecute = true`); the config is created with defaults first if missing.
- **Title bar:** none of its own: the sidebar shows the menu button and the app's name (no icon) there, and the selected run's header rises into it beside the window buttons. The status line and **Undo** (after a delete) sit at the sidebar's foot.
- **Left pane:** the runs, grouped by project (`run_started.project`, so a repo's worktrees share a group; older runs: the repo folder's name, or for `<checkout>/.claude/worktrees/<name>` the checkout's), newest first. Each shows a status badge (running, waiting for author, awaiting decisions, done, error, cancelled; for a discussion: discussing, awaiting answers, awaiting report, reported), its type (REV code review, PLN plan review, DSC discussion, EXP exploration), plus the usefulness rating ("7/10") once the hindsight is in. A run that isn't finished and has no `run.lock` holder for over an hour is shown as *idle*. Right-click a run for **Delete run** (disabled while a bobar-cli works on it): it moves the run dir to `trash` at once, with no confirmation, and the sidebar's foot offers **Undo** until the next delete or restart. The GUI purges runs trashed over 7 days ago when it starts. CLI commands and the explore ledger see only `runs`.
- **Right pane, for the selected run:**
  - **Summary**: a table with one row per round (`SummaryTable.Build` in Core, pure): severity chips for what the reviewer found (marked maintained/repeated, plus withdrawals, retries and repairs), the author's fix/reject counts, time and cost. While a streaming reviewer is still on a round, its chips and findings come from `findings.jsonl` (after the last restart), so they appear as they are reported; `review.json` replaces them when the round ends. Until the author's response, its declared verdicts (`verdicts.jsonl`) show as the fix/reject counts and as "fixing"/"rejected" on each finding, with "N to decide…" while some are undeclared. Click a round to list its findings (id, severity, title, fixed/rejected), from `review.json`/`response.json`; click a finding to expand it, showing what it repeats or maintains, the reviewer's explanation and refs (with warnings), the author's reasoning, and your decision if there was one. A "You" row shows a pending or submitted decision, a Total row sums findings, fixes, time and cost, and the outcome sits below the table. The run's status is a badge next to its id. Colours are theme resources (light and dark). Below the outcome, a **Hindsight** section shows:
    - the rating and its anchor;
    - the findings accepted or rejected wrongly, each with its severity, title and why. Click one to expand it, showing the reviewer's explanation and refs, what the author answered, and your decision if there was one;
    - the notes, as plain text.

    Before the hindsight arrives, the section says it hasn't been sent yet. It isn't shown for cancelled runs.
  - **Activity**: each round's row has an Activity button that opens that round's raw reviewer activity from `reviewer.jsonl` (text, thinking, tool calls with their arguments, errors) below the table, tailing live; click it again or Close to hide it.
  - **Cancel** button (unfinished runs): runs the `cancel` logic.
- **A discussion's right pane:** the question (collapsed); a table with one row per round and one column per participant (time, cost, messages, dropped/retry marks; a live timer while one works), with per-participant totals. Click a participant's cell to read its solution and messages, or its raw activity (live while it works), below the table. Then the outcome; the **questions panel** while the author awaits answers (one card per question: its context, radio options, Add comment; an overall comment; Submit, enabled once each question has an option or a comment; writes `answers.json` and appends `answers_submitted`); your submitted answers; the report; and the hindsight (score, reason, notes).
- **Questions panel** (below the table while the loop goes on and the author has asked something, §5a): one card per asked finding, like a decision card (with "Fix it" / "Don't fix it" and why it is asked: the reviewer's flag, or the author unsure) plus its own **Send**. Once answered, the card shows the answer and whether a result has delivered it to the author yet. The round table shows "ask N" next to the fix/reject counts, "asked"/"asking" on findings, and the answer as "You decided".
- **Decisions panel** (below the table while the run awaits decisions): one card per rejected finding, and per question still open, showing severity, title, explanation, refs, the author's reasoning and the earlier thread. Each card has:
  - a two-way toggle: **Fix it** (side with the reviewer) / **Dismiss** (side with the author);
  - an **Add comment** button that reveals a textarea.

  Below the cards are an optional overall comment and **Submit**, enabled once every card has a choice. Submit writes `decisions.json` atomically (temp file + rename) and appends `decisions_submitted`.

**Live updates:** a `FileSystemWatcher` on the runs dir, plus a 1 s poll as a fallback (watchers drop events). Watcher events are gathered into one refresh per 200 ms, posted to the UI thread below input priority, and `reviewer.jsonl` is read incrementally (`LogTail`): a streaming reviewer writes tens of lines a second to a multi-MB log, and refreshing in full on each froze the window. The GUI only reads, except for `decisions.json`, `user-answers.jsonl`, the cancel action and Settings (config.json).

**MVVM:** CommunityToolkit.Mvvm (`[ObservableProperty]`, `[RelayCommand]`), with view models over the Core `RunState`. No ReactiveUI.

**Rendering:** model-written text (findings' explanations, the author's reasoning, hindsight notes, a discussion's question, solutions, messages, report and question context, decision cards, the Reviewers window's notes) is rendered as Markdown by `MarkdownView`: Markdig parses, the view maps the basics to native controls (bold, italic, inline code, fenced code blocks, headings, lists). HTML is not parsed; links and images show as their source text. A text that is only paragraphs is one selectable block; otherwise each block is its own, so selection stops between them. Each model-written string gets its own view, and GUI labels and the user's own text are never parsed: view models keep them apart (e.g. a discussion message and its recipient, a discussion hindsight's reason and what should change). Ids, refs, outcomes and logs stay plain. Diff rendering can come later.

**Zoom:** the selected run's body (not the toolbar, runs list, run header or other windows) zooms with Ctrl+wheel and Ctrl +/-/0 (Cmd on macOS), 50–300%, via a `LayoutTransformControl`; past its unzoomed minimum width the body scrolls sideways. The level is kept in `gui.json` in the data dir: GUI-only state the CLI never reads, so not in `config.json` (which Settings rewrites).

## 12. The skill (`skill/breview/SKILL.md`)

Every skill takes its model(s) as an optional argument, each an optional effort included (`sol`, `sol@high`; `/breview sol high` also works). Without one, the skill runs `bobar-cli pick --for <skill>` (`--multi` for bdiscuss, whose first token counts as the models only when it is a comma-separated list) and uses the `PICKED` spec; a cancelled pick stops the skill.

A fourth skill, `skill/bdiscuss/SKILL.md` (`/bdiscuss [models] [--rounds=<n>] [prompt…]`), runs a discussion (§8b). The prompt is passed verbatim (with a separate "context from the conversation" section only when it relies on the conversation), or summarized from the conversation when absent. `--dir` is the session's folder whenever it has one. Images the user attached are passed with `--image` when the author knows their paths (a pasted image has none: it asks for one, or describes the image). The skill reads every final solution, settles what it safely can, asks the rest with `discuss ask`, writes the report (final solutions, recommendations, rejected ideas), and sends the hindsight.

A third skill, `skill/bexplore-cleanup/SKILL.md` (`/bexplore-cleanup [explorer]`, picked at the start while the user is there when not given), is meant to run unattended overnight: it stops on a dirty working tree, runs `explore start` with a cleanup task, accepts or rejects each finding (one-sentence rejects, since later explorations see them; rejecting all is a valid outcome), sends `explore finish`, implements every accepted finding one at a time (full tests and typecheck, then one commit per finding on the current branch, never pushed; a finding that turns out wrong is undone and skipped), then sends the exploration's hindsight. No review loop. Design notes: plan.md (while it exists) and DECISIONS_MADE.md.

A second skill, `skill/bplan/SKILL.md` (`/bplan [reviewer] [file]`), writes the plan agreed in the conversation to an uncommitted file (default `plan.md`, kept as it is if it exists) and runs this skill's loop on it with a `--desc` saying to review it as a plan. It defers the loop to this skill instead of repeating it. Design notes: DECISIONS_MADE.md.

The skill itself is `skill/breview/SKILL.md` (not repeated here). It is written for any coding agent with a shell tool, bash or PowerShell (Claude Code, Command Code): text goes to `bobar-cli` as a file path (a quoted heredoc on stdin is fine in bash; the CLI's output shows that form), long commands run in the background with a completion notice or are waited on with the agent's background-output tool, and streaming (`review stream`, `review answers`) is used only when the agent has a tool that delivers lines as they arrive. The other skills follow the same conventions.

## 13. Tests

All tests use `FakeReviewer` and temp git repos. They cover:
- §5's stop table, row by row, and the round cap.
- Withdrawn/maintained counting, `previousId` validation, response id matching (exit 2, no round consumed).
- The temp-index snapshot: untracked files included, ignored files excluded, the real index unchanged, a mid-run commit handled.
- Event folding and `Summary.Lines` (golden text).
- The repair turn, the transient retry, timeout tree-kill (with a fake child process), and the redactor.

`scripts/smoke.ps1` runs one real `ds-old` review on a tiny scratch repo (opt-in, a few cents). `-Reviewer sol-old|opus` is behind a flag. `opus` there uses `--model haiku` unless Opus behaviour is under test.

## 14. Milestones

Stop for review after each, with `dotnet build` and `dotnet test` green.

1. **M1: core + CLI on FakeReviewer.** Config, run dir, events/fold, snapshots, §5 loop, all CLI commands, summary lines, tests. Plus a `--reviewer fake` shorthand, wired from an env var, for trying the skill end to end without model calls.
2. **M2: real reviewers.** Pi and Claude adapters, `keys.env`, the redactor, retries, cost, the smoke script, the skill and `install.ps1`.
3. **M3: GUI.** Single instance, run list, Summary, Details modal, Open config, Cancel, live updates.
4. **M4: decisions.** The decisions panel, `wait`, `openGuiOnDecisions` (the CLI launches `bobar.exe --run <id>`), polish.

At the end of each milestone, append a section to `DECISIONS_MADE.md` with the judgement calls made in it (the choice, why, what changing it affects).
