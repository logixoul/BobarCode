# BobarCode

A lightweight Windows and macOS tool that runs a review loop between a reviewer model and your live Claude Code session. Spec: [spec.md](spec.md). Decisions taken while building it: [DECISIONS_MADE.md](DECISIONS_MADE.md). CLI flags, provider quirks and prices: [INFRA_FINDINGS.md](INFRA_FINDINGS.md).

- `bobar-cli` runs the loop (Claude calls it from the `/breview` skill for code, or `/bplan` for a plan).
- `bobar` (BobarCode.app on macOS) shows the runs and is where you decide disagreements.

## Build and test

```
dotnet build
dotnet test          # FakeReviewer only, no model calls
```

## Install

```
powershell -File scripts\install.ps1
```

Publishes both exes into `dist\`, copies them to `%LOCALAPPDATA%\Programs\BobarCode`, adds that to your user PATH, adds a Start menu shortcut and installs the skills (`breview`, `bplan`, `bexplore-cleanup`, `bdiscuss`) to `~\.claude\skills\`, and to `~\.commandcode\skills\` when Command Code is installed. The skills work in either agent.

On macOS:

```
scripts/install.sh
```

Publishes both into `dist/`, wraps them in `BobarCode.app` in `~/Applications`, links `~/.local/bin/bobar-cli` to the CLI inside it (adding `~/.local/bin` to PATH in `~/.zprofile` if needed) and installs the skills to `~/.claude/skills/` (and `~/.commandcode/skills/` when Command Code is installed). Needs the .NET 11 SDK; `claude` (and `pi`, for Pi reviewers) must be on the PATH your Claude Code shell sees.

Then put your provider keys in `%APPDATA%\BobarCode\keys.env` (macOS: `~/Library/Application Support/BobarCode/keys.env`):

```
LITHOS_API_KEY=...
OPENROUTER_API_KEY=...
COMMAND_CODE_API_KEY=...   # the Command Code reviewers (sol, terra, glm, qwen4, ds; plan credits)
```

Reviewers live in `config.json` beside it (created with defaults on first use; "Open config file" in the app's Settings opens it). Upgrades leave an existing config unchanged: use its `reviewers` keys in place of the examples below, or edit it to add or rename keys. Older defaults use names like `ds` (on Lithos), `cc-sol` or `sol-cc` where the current ones are `ds-old` and `sol`. To add a Command Code reviewer, copy its definition and matching price from the current defaults in [`Config.cs`](src/Bobar.Core/Model/Config.cs) and set `COMMAND_CODE_API_KEY`; renaming an old provider's key alone does not change its provider.

To steer every review, in every repo, write reviewer instructions under "Settings" in the app (stored as `"reviewerInstructions"` in config.json), e.g. "Prefer lightweight designs.". Put rules for one project in that repo's `CLAUDE.md` / `AGENTS.md` instead: the reviewer reads them, and so does Claude when it writes the code. They win when the two conflict.

The reviewer instructions are also where you name the kinds of findings you want to decide yourself, e.g. "Ask me about anything that changes a public API." The reviewer marks those findings, and Claude asks you about them instead of fixing them. Claude may also ask about a finding when it's unsure. You get a notification, and you answer on the run's page in BobarCode whenever you like: the loop keeps going, and Claude picks up your answers in a later round.

## Use

In Claude Code, with uncommitted changes: `/breview ds-old` (or `sol-old`, `hydrogen-old`, `qwen4-old`, `glm-old`, `terra-old`, `luna-old`, `neon-old`, `opus`, or a Command Code one: `sol`, `terra`, `glm`, `qwen4`, `ds`, `ds-ultrafast`, `ergo`, `mimo-pro`, `mimo-flash`, `hy4`, `hy4-flash`). To also review the last 3 commits (say you forgot to review before committing): `/breview ds-old 3`. To try the loop without model calls: `/breview fake`.

To review a plan you've agreed on with Claude: `/bplan ds-old` (or `/bplan ds-old docs/plan.md`). Claude writes the plan to `plan.md` in the repo root, unless the file already exists, and the reviewer and Claude iterate on it in place. Run it again with another reviewer to review the improved plan. The plan file must stay uncommitted while it's being reviewed, so bplan stops if it's committed with no edits since. After the last plan review, commit, delete or .gitignore it, or it will show up in your next `/breview`.

To have several models discuss an open question (product design, or anything: speakers to buy, a gym routine): `/bdiscuss ds-old,opus <your question>`, with the command first and your question after it, word for word. `/bdiscuss ds-old,opus` alone makes Claude summarize the question you've been discussing. Add `--rounds=<n>` right after the models to change the number of rounds (default 4). Each model first answers on its own; then, every round, each sees the others' latest solutions and messages and revises its own (messages in all but the last round). Claude then reads the final solutions, settles the disagreements it safely can, asks you about the rest in BobarCode, and writes a report: merged final solutions, its recommendation, and the ideas it left out and why. In VS Code the models can read the project folder (read-only); in a Claude desktop session without a folder they get only web tools.

Every reviewer and discussion participant has **web tools**: Claude its built-in WebSearch/WebFetch; Pi reviewers `web_fetch`, plus `web_search` via the Brave Search API when keys.env has `BRAVE_API_KEY` (each search is priced at `webSearch.pricePerCall` in config.json, $0.005 by default).

**Incremental reviewing (experimental):** `"incremental": true` on a reviewer in config.json makes it return one finding per reply, resumed for the next, so the author can start fixing before the review is done. It's off by default because it's still being measured: on a diff with real bugs, ds's first bugs came in seconds instead of after 2+ minutes, but on a diff with only minor issues it helped glm and not ds, and it always makes the round longer and pricier. Measurements and details: INFRA_FINDINGS.md §7. Try one with `scripts\smoke.ps1 -Reviewer <name> -RepoDir <repo> -Incremental`.

After every run (except a cancelled one), Claude sends its **hindsight**: a 1–10 usefulness rating for the whole run, the findings it now thinks it shouldn't have fixed or rejected, and notes on what BobarCode should change. The app shows it under the run's Summary, puts the rating next to the run in the list, and the **Stats** button compares reviewers (average usefulness, cost and time per run) and collects all the notes.

By hand:

```
bobar-cli review start --reviewer fake --desc - <<< "what changed"
bobar-cli review next <run> --response - <<< '{"responses":[{"id":"R1.1","action":"fix","reasoning":"..."}]}'
bobar-cli review wait <run>
bobar-cli review show <run>
bobar-cli review cancel <run>
bobar-cli review hindsight <run> --input - <<< '{"usefulness":7,"acceptedWrongly":[],"rejectedWrongly":[],"notes":"..."}'
bobar-cli runs

bobar-cli discuss start --models ds-old,opus --slug my-topic [--dir .] [--rounds 4] --prompt - <<< "the question"
bobar-cli discuss ask <run> --questions - <<< '{"questions":[{"id":"Q1","title":"...","context":"...","options":[{"label":"A"},{"label":"B"}]}]}'
bobar-cli review wait <run>
bobar-cli discuss report <run> --input - <<< "# Report"
bobar-cli review hindsight <run> --input - <<< '{"score":8,"reason":"...","notes":"..."}'
```

## Smoke test (real model, opt-in)

```
powershell -File scripts\smoke.ps1                  # ds-old via Pi: a few cents
powershell -File scripts\smoke.ps1 -Reviewer opus   # Claude as haiku, on the subscription
powershell -File scripts\smoke.ps1 -Web             # the reviewer must search and fetch; fails unless both succeed
```

On macOS, run the same script with `pwsh scripts/smoke.ps1` (`brew install powershell`).

## App icon

The icon source is `src\Bobar.App\Assets\icon.png`. The app uses `icon.ico` beside it: it's built into `bobar.exe` and used for both windows. After replacing the PNG, regenerate the `.ico` and rebuild:

```
powershell -File scripts\make-ico.ps1
```

`BOBAR_CONFIG_DIR` / `BOBAR_DATA_DIR` override where config and runs live; `BOBAR_FAKE_SCRIPT` scripts the fake reviewer (see DECISIONS_MADE.md).
