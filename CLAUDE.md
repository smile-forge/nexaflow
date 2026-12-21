# Nexaflow — Claude Context

Nexaflow is a shell replacement for Windows — file explorer, terminal, editors, viewers, project management and
an AI assistant in one tabbed window. `.NET 10 / Avalonia / MVVM Community Toolkit`; solution `Nexaflow.slnx`, pinned x64.

This file is what every turn needs. Depth lives in the docs below — open one when the work enters its territory,
not speculatively.

## Operating principles

- **Deliver the requested outcome with the smallest sufficient investigation.** Do not map the repository, enumerate
  alternatives, or read neighbouring systems without a concrete reason.
- **Do not guess tool syntax.** `nfi` alone lists its verbs, `nfi graph help` the graph ones. One usage error is a
  signal to read the help, not to try another guess; syntax already confirmed in the session is reused.
- **Finish decisively.** Once the change works, its impact is understood and its checks pass, report what changed and
  what was verified — no speculative refactors, unrelated suites or hunting for hypothetical risks.

| When the work involves… | Read |
|---|---|
| the product tree — its shape and granularity, concerns, snaplinks, `validate` / `remap` / `pending` / `promote`, what the graph can answer | [docs/product-graph.md](docs/product-graph.md) |
| writing tests — usually once the change works: which suite, the journey + leaf-unit-test model, `[CoversNode]`, running them | [docs/testing.md](docs/testing.md) |
| scope (global / `Workspace` / `WorkspaceRuntime`), config paths + migration, elevation, contracts, large-file reading | [docs/Architecture.md](docs/Architecture.md) |
| a new feature or page kind | the `add-feature` skill · [docs/features.md](docs/features.md) |
| colours, styles, themes | [docs/theming.md](docs/theming.md) |
| anything under `external/` — **read first** | [docs/externals.md](docs/externals.md) |
| strings, help pages, language packs | [docs/localization.md](docs/localization.md) |
| a Mermaid diagram — adding one on the shared layout tree, or anything under `Markdown/Mermaid` | [docs/mermaid-diagrams.md](docs/mermaid-diagrams.md) · the `mermaid-diagram` skill |
| an AI tool — a network run for a person or an assistant, not a provider: the picture tools, and adding one | [docs/ai-tools.md](docs/ai-tools.md) |
| listing files anywhere — the file pane, a picker, a page's entries — or what a kind of place means (a file-system provider) | [docs/file-systems.md](docs/file-systems.md) |

## Build

```powershell
& $nfi build Nexaflow.slnx
dotnet run --project src/Nexaflow.Shell/Nexaflow.Shell.csproj
```

Build with `nfi build` — a project or a solution; `--property Configuration=Release` is `-c Release` — not `dotnet build`.
Every session's builds then share the one set of MSBuild workers nfi's resident process keeps and lets go, where each
`dotnet build` starts a machine-sized set of its own and leaves it running.

## `site/` — generated, and not yours to regenerate

`site/` is the published GitHub Pages site (smile-forge.github.io/nexaflow), written by
`tools/site/Build-Site.ps1` from the help pages the app ships plus the newest `docs/product/v*.json`.
`.github/workflows/pages.yml` only uploads it; nothing is built on the runner, because the figures are drawn by
the app's own renderer (Avalonia's text medium, headless).

**Leave it alone.** Editing a help page, adding one, or changing the product tree does **not** mean regenerating
`site/` — it is rebuilt when a release is cut, so the site matches the release somebody can actually download.
Regenerating it mid-cycle only puts a large, noisy diff in an unrelated change. The same goes for
`docs/images/showcase/` and `tools/site/Capture-Showcase.ps1`, which drive the real app to photograph it.

Two things follow from that, and both are already handled — do not re-solve them:

- Between releases the working tree is ahead of the download, so every page carries a notice saying so. The
  script decides that from whether HEAD stands on the newest tag; the app's version only changes when the
  release is cut, so the version alone cannot tell you.
- The site reads the newest committed **release snapshot** for descriptions and AI Ready badges, not the live
  gitignored `.product/tree.json`. A tree fix shows up when the next snapshot is exported, not before.

## Layout

```
src/
  Nexaflow.Shell/                     the app (Nexaflow.exe, what the installer ships), one for every OS: the shell over Host (NexaWindow, ribbon, panes, AI bar, Options, Configure, setup wizard, pickers), themes as theme variants, its own lifetime; what Avalonia cannot answer sits behind Platform/; the features, providers and location backends ship beside it from Nexaflow.Plugins.Deploy.targets, never referenced
  Nexaflow.Session/                   toolkit-free shell session: workspaces + runtimes and which each window shows, config, FeatureManager, providers pool, first-run setup and settings edits, ribbons, inbox, logs, help
  Nexaflow.Assistant/                 toolkit-free assistant: each runtime's AIService, agent loop, tools, the AI bar's requests, spoken conversations — uses Session, which never references it
  Nexaflow.Host/                      toolkit-free composition root (ShellHost): wires Session + Assistant; the app fills its ShellPlatform
  Nexaflow.Features/
    Nexaflow.Features.Common/         ALL contracts (interfaces + small DTOs) — no FeatureManager, that's Session
    Nexaflow.Features.<Feature>/      one assembly per feature (~30)
      …Compressed.{Modern,SecureZip,SharpCompress}/   codec backends — reference IO.Common ONLY
  Nexaflow.Interaction/               toolkit-free input vocabulary: KeyModifiers, drag payloads, IDropTarget + IPasteTarget, the async clipboard — the window's DropRouter and ClipboardRouter do the rest; and the toolkit-free view-model helpers (collections, undo history, the shell's questions)
  Nexaflow.Localization/              toolkit-free words in the user's language: Str, and the size / duration / time formatters
  Nexaflow.Fonts/                     toolkit- and OS-free: what a font's own tables say, read from their bytes — the sfnt container, names, character map, metrics' fields, MATH, and a glyph's outline from glyf or CFF; Skia or a file hands the bytes in
  Nexaflow.Visuals.Avalonia.Common/   shared Avalonia controls, behaviours, converters, theming — only what needs Avalonia; toolkit-free code goes in Interaction / IO.* / Media / Icons
  Nexaflow.Visuals.Avalonia.Icons/    the controls that draw icons, and every face the app ships (Fonts/)
  Nexaflow.Markdown/                  toolkit-free content pipeline: the syntax and layout trees, every language and builder, and the text engine (Engine/) that holds and decides everything a text surface shows and edits
  Nexaflow.Visuals.Avalonia.Text/     the text surface over that engine — NexaTextSurface paints and maps input; never hand-roll a text control
  Nexaflow.Visuals.Avalonia.Automation/ the text-pattern contract the text and terminal surfaces answer screen readers through; .Automation.Windows beside it is the UI Automation bridge the Shell's Platform/ installs
  Nexaflow.Terminal/                  the terminal engine, toolkit- and IO-free: the VT screen, its colours, and the display a terminal surface draws
  Nexaflow.Visuals.Avalonia.Terminal/ the Avalonia terminal surface (NexaTerminalSurface) over that display, handing what is typed to the page
  Nexaflow.IO.Common/                 toolkit-free, OS-free IO leaves: encoding, glob, hashing, codec/archive contracts, VFS, file watching, the caches of the shell's file types, icons and cloud statuses — and the interfaces for what only the OS answers
  Nexaflow.IO.Native/                 what this OS answers that .NET does not: IO.Common's OS interfaces implemented, a folder per OS (Windows/), made once as NativeSystem
  Nexaflow.IO.Terminal/               PTY host, shells, a shell's life as a TerminalSession, and the console's toolkit-free logic
  Nexaflow.Media/                     toolkit-free media: codecs carried as our own memory-safe source, a folder each with its licence (Jbig2, Jpeg, Jpeg2000), and the one path sound and video take — Audio (speech; any sound file decoded, converted and played, Ogg Vorbis and Opus by NVorbis and Concentus), Video (MP4 written) — over the OS's devices, decoders and encoders, handed in through IO.Common (Windows' in IO.Native)
  Nexaflow.Syntax/                    tree-sitter engine + StructuralEdit; grammars built from submodules (externals.md)
  Nexaflow.Services.Initiatives/      toolkit-free product tree + graph backend — never references a UI toolkit, the app or Features
  Nexaflow.Services.Initiatives.Cli/  nfi
  Nexaflow.Elevation/                 Elevation.Contracts (DTOs) + PrivilegeBridge (the elevated exe)
  Nexaflow.AiHost/                    the AI host: Contracts (pipe protocol, and IAiHostSystem — what the host needs of the OS) + Client (the app's side) + Catalog (the models it runs, and the planner that places them) + Provisioning (model files and their store) + Windows (IAiHostSystem on Windows) + the host exe — models Nexaflow runs itself
  Nexaflow.Languages/                 one resource-only pack per language
  Nexaflow.Providers/                 Providers.Common + OpenAICompatible (the chat-completions wire format) + Providers.Local (what a local provider offers) + one project per backend (Claude, Gemini, OpenAI, xAI, Ollama, Aria; AiHost — "Nexaflow")
  Nexaflow.Tests/                     one suite per subject — docs/testing.md
```

The feature inventory is deliberately not here — it is the product tree: `nfi find <term>`, `nfi tree <id> --full`.

## nfi — how this repository is read and changed

Find with `ask`, change with `graph edit`, prove with `test`. Each answer carries what the next step needs: the ids an
edit takes, the errors an edit introduced and what uses what it changed, the tests that cover it. A check ends on one
verdict, clean or not, that names what it covered, with anything wrong listed beneath it —
`compile: no new errors in 2 file(s) — Nexaflow.Shell (0.04s, all warm)`,
`0 node(s) - checked Nexaflow.Features.Json (41 C# file(s), 6 additional) by XamlAutomationIdAnalyzer`. That line is the
build's answer and needs no build behind it; `not checked` lines are what it could not give, and `nothing was checked`
is not a zero.

`$nfi` is `tools/graph-cli/nfi.exe` in the main checkout, or your own build at
`src/Nexaflow.Services.Initiatives.Cli/bin/x64/Debug/net10.0/nfi.exe`. It self-locates the tree (a worktree follows
its pointer to the main checkout), so it takes **no root argument**, and a resident process holds the graph between
calls — nothing to start or stop (`nfi daemon` says what it is doing). `nfi` alone lists every verb; `nfi graph help`
the graph ones. **In Git Bash, `export MSYS2_ARG_CONV_EXCL='*'` first** — MSYS rewrites anything that looks like a
path (a `// comment` passed as `--text` arrives as `/ comment`); payloads through `--file`/`--stdin` never touch the
shell.

### Find — `ask`

| You want | Run |
|---|---|
| where something is, what it is | `ask 'search <term>'` — falls back to a source search when nothing is *named* that |
| it, and its code | `ask 'search <term> \| source'` |
| everything about one node | `graph context <id>` — its source, neighbours, owning feature, and the grep for that feature |
| who uses it, and how | `ask 'node <id> \| callers \| source'` |
| what a type or a file offers | `ask 'node <id> \| members'` — every declaration with its signature, so no body has to be read to learn one |
| what the compiler or an analyzer reports | `ask 'diagnostics NXUI001 --project Features.Solver'` · for what you found: `ask 'node <id> \| diagnostics'` — a XAML finding comes with the `--at` path of its element |
| does anything still do X, and where | `ask 'grep <regex> \| files'` · just the number: `\| count` |
| a pattern inside one feature | `ask 'node product:<slug> \| owned \| grep <regex>'` |
| a pattern inside one file | `ask 'grep <regex> --from file:<relpath> \| source'` |
| near this code | `ask 'node <id> \| near 2 \| grep <regex>'` |
| to narrow what you just found | `ask '@ \| like <regex> \| files'` — every answer ends with its handle; `@3` is the third |
| the rest of a long answer — any command's | `more 3` · searched: `more 3 --grep <regex>` · whole: `more 3 --all` — a long answer prints what it concluded and folds its detail into a line naming its handle (`@3`), kept by the resident process; `more` takes the number bare, since PowerShell swallows an unquoted `@3` |
| a block's text | `graph code <id> [--lines A-B]` · a file: `graph cat file:<relpath>` (past 400 lines, its outline; `--all` for the whole) |
| a feature from the tree | `find <term>` · `describe <id> [--code]` · `tree <id> [--full]` |

`ask` chains stages with `|`, the set of nodes flowing left to right, and **only the last stage prints**:

- **start** — `search <term>` / `grep <regex> [--from <id>] [--scope owned|hops] [--hops <n>]` / `node <id>[,<id>…]` /
  `diagnostics [<id-regex>] --project <name>` / `@` / `@<n>`
- **narrow** — `callers` / `callees` / `members` / `owned` / `near <n>` / `grep` / `diagnostics` / `like <regex>` / `limit <n>`
- **print** — `ids [n]` / `source [n]` / `blocks [n]` / `files` / `count`

Several questions are several quoted arguments — `ask 'search A | source' 'grep B | files'` — each answered in the one
call, sharing one page. Quote a regex holding a `|`; inside it a backslash keeps a quote or a bar literal (`grep "say \"hi\""`), and a
question awkward to quote goes on stdin (`@' … '@ | & $nfi ask --stdin`, one per line). Stages are strict: an unknown flag or an id the graph lacks is refused, and a zero
names the stage that emptied the set.

**An answer is the size of its question**, because every turn re-reads everything already printed. `ids` gives each
declaration's signature under its shared file path; `source` after `grep`/`diagnostics` gives the matched lines with
two either side, inside their declaration; `blocks` gives whole declarations; `files` and `count` are for sweeps.
Past about 20,000 characters an answer is cut where a block ends, with the `@n more` that continues it. A pattern
search is `grep` too, never `grep -rn` — every hit names its owning member and feature, it reads docs as well as code,
and `--limit` trims the printout, never the search.

**Aim every search.** Names recur across features — `Status`, `Title`, `Load`, the same key shapes in every
`strings.json` — so a repository-wide `grep` buries the hits you want under every other feature's, and it is the
slowest thing nfi does: questions run side by side in the one resident process, so a sweep queues nobody behind
it, but each is a read of the whole repository sharing the disk and the CPU with every other session's. Start from
what you already know — one file (`grep <regex> --from file:<relpath>`), a feature
(`node product:<slug> | owned | grep <regex>`), the code around a node (`node <id> | near 2 | grep <regex>`) — and
read a file you can name with `graph cat` rather than searching for it. `| like` narrows the answer, not the search:
`grep X | like Json` still reads the whole repository. Sweep only when the question really is about the whole
repository ("does anything still call X"), and then print `files` or `count`. Fanning out agents, hand each its
files and its scope, or their sweeps slow each other down.

The graph keeps up with your tree on its own — files changed, added or deleted, by an edit, a pull, a merge or by hand,
are folded in before a query answers, and silence means current. Each worktree has its own graph. Node ids:
`product:<slug>` · `code:<relpath>#<astpath>` · `file:<relpath>` · `external:<name>`.

### Change — `graph edit`

What it guarantees, and why it is the only way files here are changed:

- **Addressed by what it is.** A declaration is found in the file as it is *now*; one that moved is re-found by name,
  and an edit is refused rather than guessed when the name is gone or several share it.
- **Nothing broken is written.** The result is re-parsed; `signature` proves the body unchanged and `body` the
  signature; a raw control character, a whole file handed to a declaration op, a find that matches twice and an edit
  that changes nothing are refused.
- **Compiled before it is written.** A C# edit is compiled in memory against the project's own build, and the answer's
  `compile:` lines list the errors it **introduced and fixed** — in its project and every project compiling against
  it; errors already there cancel out. A XAML edit is put to the analyzers its project hands the view, before and after
  (`views:` — an NXUI001 fix shows as `fixed`); the markup itself is compiled only by a build. A file delete is put to
  the product tree too — `snaplinks:` names every link left naming nothing. `--must-compile` refuses the write on
  either; `--no-check` skips it.
- **What it affects is in the answer.** A declaration whose outside changed (removed, renamed, re-signed) is followed
  by the compiler's binding: `impact:` names each user, and XAML that names it as text.
- **Several edits are one change** — `script` writes all the files or none.
- **Whitespace, endings, encoding and escaping are the tool's problem.** Write flush-left with `\n`; it lands indented
  for its destination with the file's endings and BOM. A single line written *with* leading whitespace is placed as
  written — that is how an aligned continuation is done. A line of the text that is a line of the find keeps the
  indentation the file gives it, so what is carried over — a conflict hunk's kept side, a closing brace — lands where it
  was, and a find that empties its line takes the line whole. Inside a string literal that spans lines nothing is placed:
  the find must match its whitespace exactly and the text lands exactly as written; a refusal there shows the lines
  with every space marked. `EditIndentationRuleTests` is the rule, case by case.

| To | Run |
|---|---|
| replace, re-sign, re-body or delete a declaration | `replace` / `signature` / `body` / `delete <id>` (`replace` keeps the doc comment unless yours has a `<summary>`; `signature` keeps the attributes unless yours opens with one) |
| add beside one, or into a type | `insert-before` / `insert-after` / `append <id>` |
| change a few lines inside one member | `substitute <id> --find … --text …` — its doc comment too; literal unless `--regex`, once unless `--all` |
| rename it | `rename <id> --to N` — **`--references`** carries it to every use, override and implementation the compiler binds |
| move it | `move <id> --to code:<file>#<type>` · to its own file: `--to file:<path>` (imports and namespace come along) |
| a new file | `create <relpath> --file …` |
| a file gone | `delete file:<relpath>` — with it out of the graph, so nothing still answers from it |
| a using | `import <file-or-id> --text 'using X;'` |
| something in no declaration, a doc, a text file | `substitute file:<relpath> --find …` |
| a git merge conflict | `resolve file:<relpath> --take ours\|theirs\|both` — the file's own lines, as they stand; `--hunk N` names one of several, `--all` takes every one |
| a XAML element, a project file | a XAML id (`T:`/`N:`/`K:`/`A:`) takes every op; `file:<path> --at "<xpath>"` any element, or `--at <line>:<column>` straight from a build warning; `set-attribute` / `remove-attribute --name` |
| several of the above | `script --stdin` |
| take it back | `undo` — the last edit, file for file; refused when anything changed since |
| see the result | `--show` prints the declaration as it now stands |

Text comes from `--text` (literal), `--text-escaped` (`\n`, `\t`, `\uXXXX`), `--file` or `--stdin`, and `--find` has
the same four. An edit is planned, parsed and compiled before it is written either way, so write it, read what it
printed, and `undo` if it is wrong — `--dry-run` only adds a call.

A script is one command per line, as it would follow `graph edit`, with multi-line text in blocks beneath, and a quoted
value's own quote written `\"`. Pass it on stdin so writing and running it are one call — with the PowerShell tool,
`@' … '@ | & $nfi graph edit script --stdin`. Not a bash heredoc: the Bash tool can run a command through `eval`, where a
heredoc holding an apostrophe fails to parse (`unexpected EOF while looking for matching '`). Failing both, write the
script to the scratchpad and pass `--file`:

```
substitute code:src/A.cs#T:A/M:Run
<<< find
Old(x);
>>>
<<< text
New(x, y);
>>>
move code:src/A.cs#T:Parser --to file:src/Parsing/Parser.cs
rename code:src/A.cs#T:A/M:Helper --to Assist --references
```

A find matches ignoring indentation and line endings, may start and end part-way along a line, and when it is not
there the refusal names where it is. `$1` is a backreference only with `--regex`. The `#N` in `T:C/M:Add#1` is that
overload's position, so an edit that adds or removes an overload says so — later edits re-list or pin with
`--expect`. `--with-trivia` stops at a blank line, so a section comment above a deleted member stays.

### Prove — `test`

`test <id>` builds and runs the tests that use the node, the tests of what uses it (three steps out, by the
compiler's binding) and the tests declaring `[CoversNode]` of its feature — every suite in one build, on the same pool.
`--list` shows the choice and why without building — use it when the selection's scope matters; `test --failed`
reruns exactly what failed. UI journey suites are
named with their filter, never run for you — run them in Windows Sandbox with `Nexaflow.Tests.Sandbox`, which can also
screenshot and drive the app there
([testing.md](docs/testing.md#running-journeys-in-windows-sandbox)).

### Working in few steps

Every step is a round trip that costs about 5 s before any output, whatever the tool does, so a job's time is set by
how many steps it takes far more than by how fast nfi is. Fewer, larger steps — never fewer checks.

- **Start from the task, not a survey.** Translate the request into the outcome or invariant that must change, find
  the owning node with its immediate contracts, callers and established pattern, and widen only when the evidence
  points past them.
- **Read in batches, and only what decides.** Every question a step needs goes in one `ask` (several quoted
  arguments, or `--stdin`); independent calls go out together in one message. Read a type's `members` before any
  body, then only the blocks the change needs (`graph code <id>`): a whole file is rarely worth its tokens, and
  re-reading one by habit never is — come back to it through its handle. A hook (`.claude/hooks/require-nfi-reads.ps1`) refuses `Get-Content`, `Select-String`, `cat`, `grep`,
  `rg`, `sed`, `git grep` and the Read, Grep and Glob tools on a checkout's files; build output and other ignored
  files, the submodules and anything outside the checkout pass, as does a filter fed by a pipe.
- **Do not repeat discovery.** Keep the node ids, paths, syntax and conclusions already established; re-query only
  when the code changed, the earlier answer was incomplete, or a new question needs it.
- **An answer is read whole.** A long answer prints what the command concluded — a build's verdict and first errors,
  an edit's `compile:` and `impact:` — and folds its detail into a line naming its handle; `nfi more <n>` reads the
  rest. So nfi's output is never piped through `Select-Object`, `Select-String`, `head` or `grep`: what a filter cuts
  is what the next call asks for again. An answer too noisy to read whole is an nfi defect — fix its output.
- **One script per change.** A change across several files is one `graph edit script`, not an edit per file; a
  mechanical change across many files is generated into a script, not typed out file by file. Read what it prints —
  `compile:` and `impact:` above all.
- **The edit's check is the build.** An edit's `compile:` lines are the build's answer for C#. `nfi build` is for
  what the check cannot see — XAML markup, project files, assemblies added or files moved between them — once per
  stage, not after every edit, on the narrowest affected project; the solution only when the change crosses it.
- **Test while working.** `nfi test <id>` for what a change touched — it chooses the suites, so its selection is
  never rebuilt by hand or swapped for raw `dotnet test`; whole suites once per stage, in the background, while the
  next step goes on.
- **A failing test is evidence, not an obstacle.** Work out whether the implementation, the expectation, the fixture
  or the environment is wrong. Never change an assertion just to go green, and never loosen an architecture test to
  fit a change — they exist to refuse the locally convenient.
- **Tests cover contracts and behaviour, not volume** — [testing.md](docs/testing.md)'s journeys, leaf units, pure
  seams, and `shouldnt` notes where a behaviour truly cannot be tested. No duplicated coverage, no asserting
  incidental detail, and no meaningful coverage skipped because the suite is large.
- **Plan from the reading, not before it.** Before presenting a plan, read the docs for its territory and the goals
  the user has stated for the area (features loading when used, say), and name each assumption about scope or
  structure in the plan. A design question goes to the user before the plan, not back as a rejection. A local,
  well-understood fix needs no plan at all.

## Hard Rules

**How work is done**

- **Discovery goes through `nfi` — never Grep/Glob/Read first.** "Where / what is X, who calls it, what owns it" and
  "which code looks like Y" are both `ask`; reading is `graph code` / `graph cat`, never hand-sliced line ranges.
  Chain a question into one `ask` rather than instalments. Sub-agents follow the same rule, reading included: point
  them at the exe or spawn `nexaflow-explorer`, hand each its files and its scope, and tell it to read `members` and
  the blocks it needs — never whole files to get its bearings.
- **Every change to a repository file goes through `nfi graph edit`** — never Edit/Write, `sed -i`, a heredoc or a
  redirect. Source, tests, docs, project files, this file. Only scratch files outside the repo are written otherwise.
- **A change is not complete until you've asked who depends on it**: read the edit's `impact:` / `compile:` lines,
  then `nfi test <id>`. For a package bump, `graph node external:<Name>` names every consuming project.
- **After touching `Nexaflow.Shell`, `.Session`, `.Assistant` or `.Host`, run their unit tests before committing**
  (`Tests.Core`, `--filter "FullyQualifiedName~Unit"` — [testing.md](docs/testing.md#fast-inner-loop)).
- **Before pushing a PR, or an update to one**: merge `origin/main` and build the solution in Release
  (`nfi build Nexaflow.slnx --property Configuration=Release`) — CI builds Release on top of main, so a reference main has
  since dropped only fails there. Then run `nfi test` for what changed plus the whole `Nexaflow.Tests.Agent` and
  `Nexaflow.Tests.Features.Architecture` suites — they catch the pinned tool surfaces and page rules a change misses. Not
  every suite: CI runs the rest. Name the suites that ran; "passes as CI does" only when `tools/ci/Invoke-UnitTests.ps1`
  ran `ci.yml`'s map. A brief for a delegated agent carries the same check.
- **Update the product tree as you build, not after merge** — concerns, snaplinks, descriptions. Snaplink edits on a
  branch land in `docs/product/pending/<branch>.json`; **commit it with the change**.
  [product-graph.md](docs/product-graph.md#snaplinks)
- **Design for performance and long-term maintenance.** Clean, extensible designs over shortcuts and hacks — and no
  more complex than the requirement demands.

**Architecture** — the reference and dispatcher rules are enforced by `ArchitectureRulesTests` (in
`Tests.Features.Architecture` and `Tests.Providers`); `FeatureTouchPointTests` names any missed add-a-feature step.

- Features depend only on `Features.Common` and `Nexaflow.Visuals.*` — never the app, rarely each other. Providers depend
  only on `Providers.Common` and `Providers.OpenAICompatible` (the chat-completions wire format several backends
  speak) — never the app, never each other. `Providers.Common` holds nothing of local models: a provider whose models run
  on this machine also references `Providers.Local` (its catalog, what this machine cannot run) and the AI host SDK
  (`Nexaflow.AiHost.*` — the model files and their store, `AiHost.Provisioning`); a cloud provider references neither.
- The shell never instantiates feature views or view-models — all tab and viewlet creation goes through `FeatureManager`. A
  feature advertises a page with an `IPageRegistration` (`PageKind` + `CreatePage`, plus `static string
  StaticPageKind`), discovered by reflection.
- Features reach the shell only through `IShellServices`: a feature's view-models, models and services **never touch the
  dispatcher** (`RunOnUiAsync`, `CreateUiTimer` / `CreateUiDelay`, and `WatchFile` for file watching), and **never elevate**
  (`RunElevatedAsync`, never `Process.Start` with `runas`). Its Avalonia views, controls and behaviours (`Views/`,
  `Controls/`, `Behaviors/`) may post to `Dispatcher.UIThread` with the priority they mean — never wait for a frame instead.
- **Features never hard-code colours** — palette/semantic tokens (`TextBrush`, `AccentBrush`, `SuccessBrush`, …), the
  `Swatch.*` bank, or a feature-owned token shipped via `IThemeContribution`. → [theming.md](docs/theming.md)
- **Every button carries an `AutomationProperties.AutomationId`** (`NXUI001`), **and every id is named by a journey**
  (`AutomationIdJourneyCoverageTests`, a ratchet over `automation-ids-without-a-journey.txt` that can only shrink). Ids
  only resolve reliably on `Control`s, not `Border`s or panels. → [testing.md](docs/testing.md#automation-ids-nxui001--automationidjourneycoveragetests)
- **Third-party dependencies are NuGet packages** wherever the published package will do. One that has to be built
  from source — the package is stale, broken, or lacks what we need — is a git submodule under `external/` from the
  smile-forge fork, consumed by `ProjectReference`, never vendored (native grammars compile via an MSBuild target
  instead). Read [externals.md](docs/externals.md) before touching one; use `git -C external/<name> …`.
- Shared non-contract code goes in `Nexaflow.Visuals.*` / `Nexaflow.IO.*` / `Nexaflow.Media` / `Nexaflow.Syntax`,
  never `Features.Common`.
- The OS is called from `Nexaflow.IO.Native` (a folder per OS), the Shell's `Platform/`, or a project that exists for
  one OS — nowhere else. What is portable takes the IO.Common interface, handed in by the host
  (`NativeCallsRatchetTests`, a ratchet over `native-calls-elsewhere.txt` that can only shrink).
- `Nexaflow.Visuals.*` renders: it never references `Nexaflow.IO.*` or a feature. What it needs read is a contract its
  engine defines (`IContentPictures` in `Nexaflow.Markdown`), filled by the feature through IO
  (`AssemblyBoundaryRatchetTests`, a ratchet over `rendering-reaching-io.txt` that can only shrink).
- NEVER substitute a simpler, "equivalent", or partial approach — not silently, and not with a note saying you did.
  If the specified design seems hard, wrong, or blocked, STOP and tell me why, with the evidence. Do not work around it.
- No placeholder implementations, stubs, TODO shortcuts, or hardcoded special cases unless I explicitly ask for them.
- Extensibility and performance are requirements. A version that "works" but can't be extended as designed is a failure, not a partial success.

### When uncertain
- Ask. A question costs me less than a rewrite.

## Scope

Feature settings = **global** (unless `[WorkspaceScopedConfig]`); persona, AI ability grid, provider configs,
conversations, ribbon, tabsets = **per-`Workspace`** (saved, under `%APPDATA%\Smile\nexaflow\Contexts\<name>\`);
`AIService`, provider instances, windows and tabs = **per-`WorkspaceRuntime`**. The `IShellServices` / `IAIService` a
feature gets are the active runtime's. The on-disk/IPC strings `workcontexts`, `Contexts\`
and `--context` are frozen compat names; `Profile` / `WorkContext` are never type or member names. Getting scope wrong is the easiest bug
to write: [Architecture.md → Ownership & Lifetime](docs/Architecture.md#ownership--lifetime).

## Key files

| File | Why you'd touch it |
|---|---|
| `src/Nexaflow.Shell/ViewModels/NexaWindowViewModel.cs` | a window's tabs, panes, ribbon, help pane and AI bar — the shell's busiest view-model, be careful |
| `src/Nexaflow.Host/ShellHost.cs` | the session's composition root, and `ShellPlatform` — what the UI app must supply |
| `src/Nexaflow.Session/Services/ShellServices.cs` | the `IShellServices` implementation |
| `src/Nexaflow.Session/FeatureManager.cs` | the feature system; what a feature's constructor can be given is `FeatureInjectables` |
| `src/Nexaflow.Session/Services/FeatureCatalog.cs` | cached feature discovery; Debug builds always rescan — never clear the cache by hand |
| `src/Nexaflow.Session/Services/WorkspaceManager.cs` | the saved workspace list: add / clone / rename / delete / persist — the live runtimes are `WorkspaceRuntimes` |
| `src/Nexaflow.Features/Nexaflow.Features.WindowsFileSystem/Services/FileSystemFeatureRegistry.cs` | discovery for `IFileAction` / `IFolderAction` / `IFileCreateAction` / `IFolderViewlet` / `IThisPcItemProvider` — not `FeatureManager` |
| `src/Nexaflow.Features/Nexaflow.Features.Common/*.cs` | contracts (`IPageRegistration`, `Page`, …) — changes here affect everything |
| `src/Nexaflow.Shell/Themes/Styles.axaml` · `Tokens.axaml` | the app's shared styles and palette tokens, reached from any feature's view by `{DynamicResource …}` |

## Style

- Terse commits. Say why it changed, not what.
- Docs describe the present. No "used to", "no longer", "was moved", before/after stories or dated counts — history
  is git's. When something changes, rewrite the sentence as it now stands.
- Prefer clean architecture over simplicity for an action. Design for good structure, then trust it — if something is
  hard or convoluted, the structure is wrong.
- Trust the DI. MVVM Toolkit patterns: `[ObservableProperty]`, `[RelayCommand]`, constructor injection. No static
  singletons in feature ViewModels.

## Naming
- avoid using ambigious simple names like "which" or "do" for method names.
- Before introducing any new name, check it for collisions with the graph tool.
- If a new name clashes with an existing one, change the NEW name. Never resolve a clash by renaming existing code.

## Working with the user

- Direct, short questions;
- One concrete recommendation over a list of options.
- Feature-branch work goes in a worktree, made before the first edit and branched off `origin/main` (local `main` is
  often behind), and merges via PR — group commits into a single PR when working on the same area. A branch I name,
  `main` included, beats this.