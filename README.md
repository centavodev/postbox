# Postbox

A tiny social-media post planner with a local web GUI and a terminal CLI,
written in C# / .NET 8.
Draft posts, schedule them, check them against each platform's character
limit, and export the week's plan — no accounts, no API keys, no cloud.
Everything lives in one local JSON file you own.

## Why

Posting consistently is mostly a planning problem, not a writing problem.
Postbox keeps the plan in one place: what goes out, where, and when — and
warns you before a post turns out to be 40 characters too long for X.

## Quickstart — GUI

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet run --project Postbox.Web
# then open http://localhost:5180
```

That's it: a local Blazor GUI (Today / Week / All posts / New & Edit with
live per-platform character counts and preview / Templates / Export),
bound to localhost only, no accounts and no API keys. Copy buttons put a
post (text + hashtags) on your clipboard ready to paste; release is still
copy-paste by design. Set `ASPNETCORE_URLS` if you want a different port.

The GUI and the CLI share one plan file (see Data below), so you can plan
in the browser and script from the terminal against the same posts.

## Quickstart — CLI

```sh
dotnet run -- add            # guided wizard — no flags to remember
dotnet run -- today          # due now / later today / tomorrow
dotnet run -- next           # the single next post, ready to copy
dotnet run -- copy 1         # copy post #1 (text + hashtags) to the clipboard
dotnet run -- done 1         # mark post #1 as posted (undo reverses it)
dotnet run -- add "Shipping something small today."   # defaults: all platforms, next free slot
dotnet run -- add "Friday release notes" --platform x,threads --at "friday 18:30" --tags buildinpublic
dotnet run -- template add launch "It's live — here's what changed:" --tags launch,buildinpublic --platform x,threads
dotnet run -- add --template launch --media ./screenshot.png
dotnet run -- due            # plain lines for scripts/cron reminders
dotnet run -- export --format md --out plan.md
```

First run greets you and offers sample posts or the guided wizard.
Posts are numbered in `list`/`today`/`week`, and the number works
everywhere an id does (`copy 2`, `done 2`, `preview 2`…).

Or build a binary once:

```sh
dotnet publish -c Release -o ./bin-publish
./bin-publish/postbox week
```

## Commands

| Command | What it does |
| --- | --- |
| `add` | Guided wizard: text → platform pick → when → hashtags |
| `add "text" [--platform x,threads\|all] [--at "tomorrow 9am"] [--tags a,b] [--media path] [--template name]` | Add a post. Defaults: all platforms, next free slot (tomorrow 09:00, skipping occupied hours); `--at none` = draft. Natural dates work: `tonight`, `friday 18:30`, `in 2 hours` |
| `list [--all]` | Upcoming posts, numbered, soonest first (`--all` includes posted) |
| `today` | Due now / later today / tomorrow |
| `next` | The single next post to release, full text ready to copy |
| `copy <n\|id>` | Copy text + hashtags to the clipboard (prints it if no clipboard tool) |
| `show <n\|id>` | Full details for one post |
| `edit <n\|id> [--text "..."] [--platform x] [--at "..."\|none] [--tags a,b]` | Change a post |
| `preview <n\|id>` | Character count (incl. hashtags) vs each platform's limit (exit code 2 if over) |
| `week` | Next 7 days grouped by day, plus draft/overdue counts |
| `due` | Posts due within 24h (incl. overdue), one plain line each: `2026-12-29T09:00 x,threads p3f9a text…` — script/cron friendly |
| `template list \| add <name> "text" [--tags a,b] [--platform x] \| remove <name>` | Reusable text + hashtag sets |
| `done <n\|id>` | Mark a post as posted |
| `remove <n\|id>` | Delete a post |
| `undo` | Reverse your last add, remove, or done |
| `export [--format md\|csv] [--out file]` | Export the upcoming plan |
| `seed` | Add sample posts (empty store only) |
| `selftest` | Built-in checks: limits, store round-trip, natural dates, next slot, numbering, undo (no test framework / NuGet needed) |
| `help` | Usage |

Ids are short (like `p3f9a`) and can be abbreviated to any unique prefix — or just use the list number.

## Platforms and limits

| Key | Platform | Character limit |
| --- | --- | --- |
| `x` | X | 280 |
| `threads` | Threads | 500 |
| `instagram` | Instagram | 2,200 |
| `linkedin` | LinkedIn | 3,000 |

`--platform all` targets every platform; comma-separated keys target a subset.

## Data

Posts are stored in `./postbox.json` in the working directory, or in
`$POSTBOX_HOME/postbox.json` when the `POSTBOX_HOME` environment variable is
set — handy for keeping one plan across directories:

```sh
export POSTBOX_HOME="$HOME/.postbox"
```

The file is plain JSON, written atomically, and safe to keep in git if you
want your posting plan versioned (it's gitignored by default here).

Media attachments: `--media path[,path]` stores local file paths on a post
(validated to exist; shown in `show`/`preview`/export). Nothing is uploaded —
v1 release is copy-paste from `preview`/`export`, by design.

Both front-ends resolve the store the same way, so run either from the
repo root (or set `POSTBOX_HOME`) and they see the same `postbox.json`.
The GUI reloads the file on every action, so CLI edits show up on refresh
and GUI edits are visible to the next CLI command.

Code layout: domain, store, platform-limit, planning (natural dates, next
free slot, numbering, undo), and shared text/export/seed logic live in
`Models.cs`, `Store.cs`, `Platforms.cs`, `Planning.cs`, and `PostText.cs`
with no Console/UI dependencies. `Program.cs` is the CLI shell;
`Postbox.Web/` is the Blazor Server GUI, linking those same core files
(not copies), so the two can't drift apart. `Postbox.sln` builds both.

## Roadmap

- ~~Blazor web UI reusing the domain/store layer~~ — done in v2 (`Postbox.Web/`)
- SQLite store (same model, better querying as the plan grows)
- Actual posting via platform APIs (Threads / LinkedIn first — friendliest APIs)
- Recurring posts ("every Monday 09:00"), alt-text reminders for media
- Multi-client support (separate plans per client/account)

## License

MIT — see [LICENSE](LICENSE).
