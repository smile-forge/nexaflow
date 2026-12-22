# Testing

How the Nexaflow test suite is structured, how the shared sample-file dataset works, and how to
add coverage for a new viewer or fixture.

## What a feature's tests look like

Tests back the product tree: each node's `tests` concern names the test that proves it, so the tree stays an honest,
mechanically-checkable map of **what exists** and **what's tested**. How the tree itself is shaped — the UI /
Functionality / AI backbone, panels and state nodes, concerns by role, granularity — is
[product-graph.md](product-graph.md); this section is the tests that back it.

Two tiers, matching the two node roles:

1. **One UI journey per feature**, tagged `[CoversNode("<the feature's UI node>")]`. It launches the app once
   (a launch and its teardown cost about 20 s, which is most of a small journey) and drives the interactive
   controls in a single pass — the *integration* test at the UI level. Its job is to poke every control and show
   that nothing crashes, so one `[TestMethod]` per feature is made of **steps**: `RunStep("<what it shows>", body)`
   runs one scenario in the app that is already up, records a failed assertion, an exception or an
   `Assert.Inconclusive` under the step's name and goes on to the next, gives each step its own `JourneyBudget`, and
   brings the app back to where the journey began (`ReturnToBaseline`: the modal question answered, Options closed,
   popups dismissed, the tabs the step opened closed). A feature's other pages open inside the same app
   (`OpenPageViaSlash`) rather than in a journey of their own. See `TextJourneyTests`, `SystemInfoJourneyTests` and
   `UiJourneyTestBase` (soft `CheckPresent`/`CheckInvoke`/`Check` so one broken control doesn't hide the rest).
   A key is tapped with `Keyboard.Type(key)`: FlaUI's `Keyboard.Press(key)` sends only the key going down, which leaves it held
   in the operating system after the run — a held Escape cancels every drag begun afterwards, in this run and the next
   (`JourneyKeyboardRulesTests`).
   Interactive-desktop only (`TestCategory=UI`), and it lives in `Nexaflow.Tests.UIJourneys`.

   **A feature gets a second launch only when** (a) its steps together take longer than 120 s, or (b) there is a
   genuinely second complete state to check — projects enabled and disabled, the models present and absent. Anything
   else is a step of the feature's one journey. The second launch's test method carries
   `[SecondLaunch(SecondLaunchReason.OverTwoMinutes | SecondLaunchReason.SecondState, "what makes it so")]`
   (`Nexaflow.Tests.Fixtures`), and `JourneyLaunchRulesTests` (in `Tests.Features.Architecture`) enforces it: a
   `[TestMethod]` is a launch, so is each `[DataRow]`, a feature is its folder under `Features\`, and a launch past the
   first without the attribute fails. Features not yet folded are listed in `journey-launches-still-to-fold.txt` with
   the launches they still owe — a ratchet, like the automation-id one, that can only shrink. The shell (`Core\`) is
   not a feature: its handful of general journeys is held to `ShellJourneyLaunches`, changed on purpose.
2. **One unit test per leaf control**, tagged `[CoversNode("<leaf-id>")]`, driving the **view-model** command
   or state behind the control (NOT a UI test). One method may cover several leaves — tag each. This is where
   the real per-control assertions live; the journey just proves the wiring holds end-to-end.

**Functionality** behaviours are VM unit tests too — everything under `Functionality` should be unit-testable,
or explicitly declared `shouldnt`.

### Before declaring a leaf untestable, look for the pure seam

The commonest reason a leaf "can't be tested" is that its *rule* is buried inside a control alongside the
caret, the selection and the document rebuild — not that the rule is untestable. Lifting the rule out is
usually a few lines and leaves the control thinner:

- **Markdown's formatting** — the heading / quote / code-fence text rule is `MarkdownBlockFormat` (pure
  `(block, …) → (newBlock, caret)`); the surface only finds the block the caret is in and writes the result.
- **Markdown's scroll-to-heading deep link** — the interesting part is matching a `>`-joined heading path
  against the document's outline (so duplicate names under different parents stay distinct), not the scroll, so it
  is `ContentOutline.Titled`, asked through the engine that laid the document (`ContentEngine.Titled`).
- **Code's colours** — the capture→role map is `SyntaxTokenMap`, not the colourizer that paints with it, so every
  capture a query names is asked of it without a window.
- **SysInfo's list filters** — the Services and Environment Variables pages narrow their rows by one rule,
  `NamedRowFilter<T>` (an agent's pins, then a `?` query, then the typed text), so what each keeps is asserted
  without a page, and the box and `?` can never disagree.
- **Block-level undo** — no seam to extract, but `Undo()` is `public` (as `TextBox.Undo()` is), so the step
  *granularity* — one step per block session, not per keystroke — is assertable.
- **3D camera moves** — turntable / orbit / turn / roll / zoom / pan, the framing and the glide between views are
  `CameraMath`, pure `CameraPose → CameraPose`, applied by the page's own `StageCamera`; the stage only draws the pose it
  holds. Every gesture and AI camera tool is assertable without a GPU, and a glide lands on a clock the test steps.
- **Pan/zoom canvases with an overview minimap** — cursor-anchored zoom, centring, and the canvas↔minimap
  mapping and its inverse live in `Visuals.Viewport`'s `PanZoomMiniMap`, which `ImageView` pans and zooms with.
  "Zooming keeps the point under the cursor still", "the minimap only appears when something is off-screen" and
  "clicking the minimap centres the viewport there" are asserted once, there. The Avalonia `PanZoomSurface` — the
  Scratchpad's board — reckons with the same rules in `Nexaflow.Interaction`'s `PanZoomGeometry`, asserted in
  `Tests.Visuals.Avalonia`.
- **Resizing a rotated post-it** — the rule is that the corner you are *not* dragging stays put, which needs
  the drag projected onto the note's own axes: `PostItGeometry.Resize`, outside `PostItControl`. Unrotated
  resizing is arithmetic nobody gets wrong; the rotated case is what the tests are for.
- **Fitting content into a viewport** — the DICOM stage cannot lean on an image control's `Stretch`, because the
  measurement overlay is drawn in *screen* space (so strokes stay one width at any zoom) and the view
  therefore owns the matrix; the SVG canvas cannot either, because it re-tessellates rather than scaling a
  bitmap. `Visuals.Viewport`'s `ViewportFit` holds fit, actual-size and cursor-anchored zoom for both. Its tests
  are about the edges: fit letterboxes rather than crops, 1:1 lets oversized content overflow rather than being
  clamped, and a viewport layout has not measured yet yields the identity instead of an infinite scale.
  `Visuals.Avalonia.Common`'s `ViewportFit` says the same rules as an Avalonia matrix, and is tested the same way.
- **What a typed line is** — two decisions, both pure. In the console Enter is always the shell's, so
  `TerminalEnterRouting.Decide` takes only what was typed at a prompt, if at one, instead of reading state only a live
  pseudo-console sets. In the AI bar `CommandClassifier.JudgeLine` takes the line and what the shell knows by name, and
  its corpus is the test: a sentence must never come out a command, nor a command carrying a secret anything else.
  What only a real shell proves — clearing a half-typed line, the output the assistant is given — is `LiveShellTests`.
- **A panel's listing order** — the terminal's Files panel deliberately lists files *before* folders, the
  opposite of Explorer, because the panel exists to drag a path onto the console. That inversion is the kind
  of thing a later "fix" quietly reverts, so it is pinned in `TerminalFileList.Enumerate`.
- **An editor's rename semantics** — the console environments editor pins folders to an environment *by
  name*, so a rename is the moment every pin can silently stop resolving. `ConsoleEnvironmentEditing` holds
  the three rules that fail without a symptom: pins follow a rename unless another environment still owns the
  old name, a new environment must not collide, and the last one cannot be removed.

Reach for this before reaching for `shouldnt`. Prefer changing the abstraction's shape over adding a
test-only hook — and when the *second* feature needs the same seam, that is the signal it belongs in
`Visuals.Common` rather than twice over in two code-behinds.

A **device** is not automatically an excuse either. Audio's engine only exists after the first play, so
"every transport command is safe before it exists" — the half that actually breaks — is unit-testable even
though playing a sound is not. Split the leaf's rule from the device call and test the half you can.

Some leaves are only reachable through the real control (a laid-out surface, a key pressed into a
live surface). Those get a control-level test in an off-screen window (`MarkdownEditorHarness`) tagged
`TestCategory=UI` — still one test per leaf, just not headless.

### When a node genuinely can't be unit-tested

**`tests=shouldnt` + a `note` saying why and who covers it.** Recurring cases:
- **Clipboard command forwarders** (cut/copy/paste, a right-click menu) — need a *focused* control;
  no VM state to assert. Covered by the UI journey's presence check.
- **Passive displays** with no distinct VM behaviour.
- **Live-pipeline / STA-render tools** — WebView2 capture/scroll, `PngBitmapEncoder`/`RenderTargetBitmap`
  image capture, a live media/3D viewport, a live PTY/`cmd.exe`. Test the graceful *no-surface* error path if
  there is one; declare the real behaviour `shouldnt`.

Don't loop trying to test the genuinely-hard ones — mark `shouldnt` + note and move on.

### Testing a feature that acts on the machine

Processes, SysInfo, Installed Apps and Win Registry all kill, uninstall, reconfigure or overwrite real
system state, so "drive the control and assert the outcome" is not available. The pattern that replaces it:
**assert the gate, not the effect.**

- Every destructive leaf's test declines its confirmation (or its UAC prompt) and asserts that *nothing*
  reached the bridge / the background queue — a passing test therefore proves the guard exists, and it can
  never damage the machine it runs on.
- Where the action goes through `IShellServices.RunElevatedAsync`, assert the **request**: the right
  operation name carrying the right target (`service.stop` on `Spooler`, `env.set` with `Target=Machine`).
  That pins the wiring without a privileged run.
- A **declined** elevation must be silent and a **failed** one must surface — assert both; they're easy to
  collapse into one path by accident.
- The UI journey stays on the read-only controls and says in its summary why the rest are excluded.

### The feature pass

Every feature gets the same pass — model it in the tree, then back each node with the right kind of test:

1. `add-node` the backbone: `UI`, `Functionality`, `<feature>-ai` (+ `-ai-context` / `-ai-act` / `-ai-preview`).
2. Read the view. `add-node` a **panel** per visual region; a **control** leaf per button/display; a **state**
   node for a state-gated group of controls.
3. `add-node` the **Functionality** behaviours (the non-UI / non-AI logic).
4. Set concerns by role ([product-graph.md → Concerns, by role](product-graph.md#concerns-by-role)): panels
   `theming`; leaves `theming`+`tests`; state nodes none; `AI Ready` only on the feature root. `remove-concern`
   anything that auto-attached wrongly.
5. Give every command-bound control in the view an `AutomationProperties.AutomationId` — the journey can
   only reach a control by its id, and an untagged button is invisible to it (see *Automation ids* below).
6. Write the **one UI journey** (`[CoversNode("<ui>")]`) + **a unit test per leaf/behaviour**
   (`[CoversNode("<leaf>")]`); extract the pure seam where one is hiding; `shouldnt` + note the rest.
7. Snaplink each `done` leaf → its **unit** test; `ui` → the **journey**.
8. `doctor` + `validate` + `lint --under <feature>`; build + run the feature's unit tests (and the UI
   journey on a desktop).

One thing the pass keeps turning up, so look for it: a node claiming `tests=done` (or a `theming=done` over
a hard-coded colour) that nothing actually backs. The lint's `TestsDoneWithoutSnaplink` finds the first kind;
the second only shows up by reading the view. Both are worth fixing while you are in the feature — that is
the point of the pass. A feature without the backbone also tends to carry generic ids and stray duplicate
roots — see [product-graph.md → The shape of a feature subtree](product-graph.md#the-shape-of-a-feature-subtree).

The features below all follow the model and lint clean — read whichever is closest in shape to the feature you're
working on:

| Reference | Read it for |
|-----------|-------------|
| **Text Viewer** | the canonical shape: many toolbar controls, a state-gated group (`Edit_mode`), pop-over panels |
| **Code** | a feature whose UI lives in a *shared* control (`NexaTextSurface`, in `Nexaflow.Visuals.Avalonia.Text`) — the panels/leaves are modelled on the Code tab even though the XAML is elsewhere |
| **Tabular** | the widest UI: five panels, a state node for the header context menu, and a Functionality subtree (detection/parsing) deeper than the UI one |
| **Markdown** | the smallest UI over the largest shared control — and the worked example of *extracting a pure seam* so a leaf becomes unit-testable |
| **Processes** | a feature spanning **two tabs** (the list and the per-process details page) under one UI node, plus a Functionality subtree for the sampling/reconciliation/tree-building behind the grid |
| **SysInfo** | a feature spanning **three tabs** (Dashboard / Services / Environment Variables) — one panel per page — over a system-probe layer |
| **Installed Apps** | the shape of a *destructive* row menu: the safety gate is the leaf's test, and the journey never opens the menu at all |
| **Win Registry** | a feature where every write routes through an in-tab overlay — the overlays are their own panel, and the leaves are tested at "the right prompt opened, seeded correctly, and the guard fired" |
| **Log Viewer** | a *live* surface: the file watcher, pause and follow are three separate leaves because their test states differ, and the status bar is a panel of one-line readouts |
| **Images** | four mutually-exclusive content surfaces, each its own panel under one UI node, with the shared floating tools as a fifth — and the collage's pan/zoom maths pulled out as a pure seam |
| **Audio** | the shape of a feature over a *device*: the readouts either side of playback are unit-tested, the device-bound half is `shouldnt` with a note naming what covers the rest |
| **3D Model** | the same again for a live viewport — the camera maths is `CameraMath`, outside the code-behind, so every gesture and AI camera tool is assertable without a rendered scene |
| **Video** | what to do when the whole feature sits on a native engine: the window *before* the engine exists is the tested one, because that is where the tab is actually exposed |
| **Scratchpad** | a canvas rather than a document, on the shared Avalonia pan/zoom surface; what a drop or a paste becomes is the view-models', so it is asserted with no view, and the view's own gestures are driven headless in `Tests.Shell` |
| **Projects** | two tabs plus two file-explorer viewlets under one UI node, over an operations layer that carries most of the tests |
| **Notebook** | the smallest complete example — two panels, four behaviours |
| **Win Search** | a feature whose core (the index query) genuinely cannot run headlessly, so everything either side of it is what carries the tests |
| **AI Chat** | the hardest `shouldnt` calls: approvals and interjections only exist inside a running agent turn, so the note has to say what covers them instead |
| **DICOM** | the retrofit reference — read it for the feature-prefixed ids and single root a feature brought onto the backbone has to establish |
| **Console** | a feature whose logic almost all lives in shared libraries (`Nexaflow.Terminal`, `IO.Terminal`, `Visuals.Avalonia.Terminal`), so its leaves snaplink outward, and its one irreducible decision — where a typed line goes — sits outside the live PTY so it is testable at all |
| **Win File System** | the largest subtree, and the reference for an action strip: most buttons end in a shell call or the clipboard, so the tests sit on the *gate* and the `shouldnt` notes have to say where each rule is actually asserted |
| **Hex** | one AI test per tool, so each of eight act leaves names its own method rather than one omnibus test |
| **Json** | where the guard is the whole story: the document is held windowed, so Save and Format have to refuse while any part is unread, and that refusal is what the leaf's test asserts |
| **SVG** | the smallest complete example — one canvas, three toolbar controls — sharing the fit/zoom seam (`ViewportFit`) with DICOM |
| **Email** | a UI subtree built by reading the view, over a parse / VFS / AI layer |
| **Virtual Disk** | the reference for a viewer that deliberately opens nothing — content is reached by browsing the image, so a file inside has one open path rather than two |
| **Compressed** | the widest Functionality subtree — one backend assembly per container family — and an action bar where every destructive action goes through a choice or password overlay, so the leaf tests are all "cancelling leaves the archive byte-for-byte as it was" |
| **Product** | the multi-view reference: three views (five planned) as panels under one UI node, one shared Functionality subtree, and *one* AI node — because the views are views of one tree. Also where `get_context` splits per view while the tool set stays shared |

### The four journey suites

The journeys are four suites, each a folder of `Nexaflow.Tests.UIJourneys` named for `JourneySuite` (`Nexaflow.Tests.Fixtures`),
each run against the Avalonia app:

| Suite | Folder | The user it stands for, and what it proves |
|---|---|---|
| Mouse | `Mouse/` | Works with the mouse and their eyes: every viewer opens the right page for its files, every page that opens without a file opens, and the shell's areas — tabs, panes, the ribbon and its editor, Options, workspaces, messages — are used, and nothing crashes |
| Keyboard | `Keyboard/` | Never touches the mouse: the same items, reached by keys alone, and nothing crashes |
| UX correctness | `Ux/` | Does what each feature offers through its UI, menus included, and gets what it says: content made is checked, not only made, and a setting changed changes what it governs. What a unit test proves whole is not done again |
| AI correctness | `Ai/` | Asks the app's AI bar, on a local model (`NEXAFLOW_TEST_STORE`), for what each feature offers a model, and the tool is used — read from the run's transcript (`NEXAFLOW_AI_TRANSCRIPTS`) and the page's state. A tool [the agent suite](#the-agent-suite) proves needs no AI journey |

What each suite must cover is a set of keys, `kind:name`, taken from where the items are defined: `viewer:.pdf` for each
extension the bundled `default-filemap.json` opens by default, `page:<PageKind>` for each page of the ribbon catalog (opened
without a file), `shell:<id>` for each child of the product tree's `core-ux`, `node:<id>` for each feature's Functionality
behaviours and each part of a shell area, `config:<Config>.<Property>` for each setting a feature saves, and `ai:<id>` for each
leaf under a feature's `…-ai-act` node. A journey names what it covers with `[JourneyCovers("<key>")]`; what none covers yet is
listed in its suite's `still-to-cover.txt`. `JourneySuiteLedger` holds the two together, and the list is a ratchet that only
shrinks: an item no journey covers and the list does not name fails, and so does a listed key that a journey now covers or that
names nothing. The UX suite's `left-to-unit-tests.txt` holds what a unit test already proves whole, each entry naming that test.

`JourneySuiteCoverageTests` (Architecture) holds the viewers and settings everywhere, and the tree's items where the live tree is
(`LiveProductTree`, which follows a worktree to its main checkout; `.product/` is gitignored, so CI says nothing of them).
`JourneySuitePageCoverageTests` (Tests.Core) holds the pages, which only the feature manager can name. The AI suite's `ai:` keys
are held by `AgentCoverageTests` (Tests.Agent), since an agent test proves them as well as a journey: a tool's own node — titled
with the tool's name — is proved when an agent test covers the tool of that name offered by an assembly the feature's node links,
and a facet beneath one when an agent test that exercises it names it, `[AgentCovers("ai:<leaf>")]`.

### The agent suite

The AI journeys cannot make a model's answers consistent, and most of what a page offers a model is the page's own code, so what a
page tells a model and what its tools do is proved without one: `Nexaflow.Tests.Agent` opens a page as the app does —
through the feature manager from its registration, drawn by the view the catalog marks for it and shown in a headless window, which is
when a page reads what it shows (`OpenedPage`, over the `PageSample` of `PageSamples`: a file of the shared sample corpus, or a folder,
repository (`GitFixture`), .NET project (`DotnetFixture`) or product (`ProductFixture`) the test makes under its own temp folder; the page says
it has read it with `IPageViewModel.IsContextReady`, which the assistant waits on before it sends a request) — and asks
the agent loop the app runs (`AIService`) to work on it, answered by a scripted model (`ScriptedLlmProvider`; `ModelPlays` writes the
parts: call these tools, or decide each step from what the last call answered). A scripted model picks the tool it is about to call
when asked which the step needs, so a call it makes is one it was offered. What the session suites build the session with —
`TestRuntimes`, `UiTurns`, `TestSession`, the scripted model and the person approving — is `Nexaflow.Tests.Runtimes`, shared with
`Nexaflow.Tests.Core`. A test asserts, on the page, three things:

- **context** — the request the loop builds holds what the page tells the model of itself, true to the sample and to what the user has
  done to the page since;
- **tools** — each tool a page offers (`AIService.PageToolsOf`: its own, and the search a searchable page gets) is called by the model
  and does what it says, read from the page's state and from what the model is told the call answered;
- **parity** — where a user can do the same by pressing a button, the tool leaves the page as the button — found by its
    AutomationId in the page's own view — does.

  A tool that is not a page's own is reached the same way, through the loop on an open page: a viewlet's on the file pane over a folder it
  shows over (`PageSamples.Viewlets`), and the window's own in a window that draws nothing (`AgentTest.Windowed`), with a model put in the
  workspace's other rows (`OpenedPage.Rows`) where a tool needs one. Nothing a test does leaves the machine or the temp folder: the
  models are the test's, a repository's remote is a folder, a project's packages come from a folder, and every tool that saves is told
  where.

What each page must have proved is a set of keys made from the code (`AgentCoverageKeys`): `context:<PageKind>` and `open:<PageKind>`
for each page the feature manager offers, `tool:<PageKind>/<tool>` for each tool an opened page offers, `open:viewlet:<Type>` for each
viewlet surface and `tool:viewlet:<Type>/<tool>` for each tool it adds, `tool:standing/<tool>` for each tool offered on every page,
`tool:shell/<tool>` for each the workspace offers on every page (the shell's, what it can make, what it can work through),
`tool:files/<tool>` for each a run is given to work on a folder's files through their own pages (`RunPages`), and
`action:<Owner>/<AutomationId>` for each id the views declare
(`AutomationIdInventory`, the one inventory the journeys' `AutomationIdJourneyCoverageTests` also holds its list against). A test names
what it proves with `[AgentCovers("<key>")]`; what none proves yet is in `still-to-cover.txt` of the project,
and the ids that no tool does for the model what they do for the user are in `actions-without-a-tool.txt` — `gap` (it should have one),
`no-tool:` and why not, or `unreviewed`. Both are ratchets that only shrink (`AgentLedger`, held by `AgentCoverageTests`): a key no test
covers and no list names fails, and so does a listed key a test now covers or that names nothing. A page the suites cannot open yet
(`open:` still listed) shows no tools, so its tool keys appear the day it is added to `PageSamples`.

---

## Projects

All under `src/Nexaflow.Tests/`:

| Project | Target | Covers | References |
|---------|--------|--------|------------|
| `Nexaflow.Tests.UIJourneys` | `net10.0-windows10.0.19041.0`, MSTest exe | **Every test that launches the app.** `Core\` for the shell, `Features\<Feature>\` for the rest | `Nexaflow.Tests.Fixtures` **and nothing else** — a journey knows the app as a running process, never as an assembly |
| `Nexaflow.Tests.Sandbox` | `net10.0-windows` exe | Not a test project: [runs the journeys in Windows Sandbox](#running-journeys-in-windows-sandbox) and drives the app there | FlaUI + `Nexaflow.Tests.Fixtures` **and nothing else** — like the journeys, it knows the app as a running process |
| `Nexaflow.Tests.Agent` | `net10.0-windows10.0.19041.0`, MSTest exe | The agent over the real pages: each page opened as the app opens it, and the app's agent loop run on it against a scripted model — what the page tells a model, that each tool it offers does what it says, and that a tool leaves the page as the button a user presses does ([the agent suite](#the-agent-suite)) | `Nexaflow.Shell`, the features whose view-models it names, `Nexaflow.Tests.Runtimes`, `Nexaflow.Tests.Fixtures`; everything the app ships lands beside it (`TestHost/ShippedBesideTests.targets`) |
| `Nexaflow.Tests.Runtimes` | `net10.0-windows10.0.19041.0` class library | **Shared support.** Not a test project: what the session suites build the session with — `TestRuntimes`, `UiTurns`, `TestSession`, the scripted model and the person approving | `Nexaflow.Shell`, `Nexaflow.Tests.Fixtures` |
| `Nexaflow.Tests.Core` | `net10.0-windows10.0.19041.0`, MSTest exe | The session, assistant and composition root the app runs over, on the app's own UI thread (`UiTurns`: the Shell's application on Avalonia's headless platform): config/workspaces, the feature catalog and DI, shell services, the agent loop, the `?` search route, help and language packs | `Nexaflow.Shell` (and through it `Nexaflow.Host`, `.Session`, `.Assistant`), the features it names, `Nexaflow.Tests.Fixtures`; everything the app ships lands beside it (`TestHost/ShippedBesideTests.targets`) |
| `Nexaflow.Tests.Shell` | `net10.0-windows10.0.19041.0`, MSTest exe | The app (`Nexaflow.Shell`) on Avalonia's headless platform with its own application — Fluent, its styles, its themes — drawing with Skia: every theme shown live, every scene built and painted, the controls it restyles; its own controls (ribbon, tab strip, breadcrumb, ticker), view-models (the ribbon editor, overlays and prompts, panes and the help pane, Options and the AI grid, local models) and services (page views, timers, pickers, drops, binding errors, placement); the key translation and the lifetime. One session serves the assembly (`HeadlessShell`) | `Nexaflow.Shell`, the features whose views it draws, `Nexaflow.Tests.Fixtures`; everything the app ships lands beside it (`TestHost/ShippedBesideTests.targets`) |
| `Nexaflow.Tests.Visuals` | `net10.0-windows`, MSTest exe | The content engine as the text surface shows it — markdown/LaTeX/music rendering, every language's builder and the layered layout, the inline editor, the medium and painter, and the editor-side highlighting — on Avalonia's headless platform with its own application (`VisualsSession`), drawing with Skia | `Visuals.Avalonia.Common/.Icons/.Text/.Automation`, `Syntax`, `Search`, `IO.Common`, `Features.Common`, `Nexaflow.Tests.Fixtures` — **never the app** |
| `Nexaflow.Tests.Visuals.Avalonia` | `net10.0-windows`, MSTest exe | The `Nexaflow.Visuals.Avalonia.*` libraries on Avalonia's headless platform, drawing with Skia: Avalonia.Common's controls and behaviours, the pan/zoom surface and the toolkit-free geometry it draws with, the faces Avalonia.Icons ships, and Avalonia.Text — how its medium sets words, its painter, a surface's editing and text pattern, and the XPS pages it prints — and Avalonia.Terminal, the terminal surface: its keys, drawing, following, selection and text pattern. One session serves the assembly (`AvaloniaSession`) | `Visuals.Avalonia.Common/.Icons/.Text/.Terminal`, `Interaction`, `Icons`, `IO.Common`, `Localization`, `Nexaflow.Tests.Fixtures` |
| `Nexaflow.Tests.Visuals.Avalonia.Automation` | `net10.0-windows`, MSTest exe | The UI Automation bridge for Avalonia windows, its providers asked through their COM vtables as UI Automation asks them | `Visuals.Avalonia.Automation.Windows` (and the text-pattern contract it answers from), `Nexaflow.Tests.Fixtures` |

| `Nexaflow.Tests.Components` | `net10.0-windows`, MSTest exe | The shared component leaves that are neither IO nor UI: `Nexaflow.Syntax` (tree-sitter, structural edit), `Nexaflow.Search` (query syntax/terms), `Elevation.Contracts`, `Nexaflow.Interaction` (drag payloads, drop staging), `Nexaflow.Media` (its codecs, and sound and video played and made over the OS's devices, decoders and encoders — Windows' in `IO.Native`), `Nexaflow.Terminal` (the VT screen, its colours, the display), `Nexaflow.Fonts` (a font's tables, and its glyphs' outlines) | those + `IO.Common` + `IO.Native` (what the OS answers them) + `Nexaflow.Tests.Fixtures` — **nothing else**, and no UI toolkit |
| `Nexaflow.Tests.Features` | `net10.0-windows10.0.19041.0`, MSTest exe | The shell-adjacent features: AI chat, console, network discovery, OneDrive, Product/Projects, scratchpad, This PC, web — plus the folder viewlets (Git, Dotnet) and the generic search plumbing | those feature projects + `.Common` + `Nexaflow.Tests.Fixtures` — **never the app** |
| `Nexaflow.Tests.Features.Viewers` | same | Every viewer/editor/player — Audio…Video, plus the sample-file corpus. A feature registering no page is not a viewer: the Git and Dotnet viewlets live in `.Features` | the viewer feature projects + `.Common` + `Nexaflow.Tests.Fixtures` |
| `Nexaflow.Tests.Features.WindowsOS` | same | The features that inspect and drive Windows: file system, registry, search index, installed apps, processes, system info, USB devices and their live tools, the serial terminal | those feature projects + `.Common` + `Nexaflow.Tests.Fixtures` |
| `Nexaflow.Tests.Features.Architecture` | same | The whole-repo guards: reference/dispatcher rules, the session's assemblies reaching no UI toolkit and stacking one way (`SessionAssemblyRulesTests`), add-a-feature touch points, solution membership, the views' automation ids, `[CoversNode]` declarations | the suites above **and** `Tests.Initiatives` (for their **output**, not their API) |
| `Nexaflow.Tests.Features.Common` | `net10.0-windows10.0.19041.0` class library | **Shared support.** Not a test project — `AsyncPump`, `RepoRoot`, `DicomTestFiles`, the `ISearchable` and viewer-`IFileAction` conformance contracts | FlaUI + `Features.Common` + `Nexaflow.Search` + `Nexaflow.Tests.Fixtures` — **no feature** |
| `Nexaflow.Tests.IO` | `net10.0-windows`, MSTest exe | `Nexaflow.IO.*` — the toolkit-free IO leaves: `IO.Common`, `IO.Protocol` (DynamicProtocol + the ten-protocol corpus), `IO.Network`, `IO.Usb` | those four + `Nexaflow.Tests.Fixtures` — **nothing else** |
| `Nexaflow.Tests.Initiatives` | `net10.0`, MSTest exe | `Nexaflow.Services.Initiatives` + its CLI — the product tree, the knowledge graph, `SnaplinkValidator`, `ProductTreeOps`, the verb parser | `Services.Initiatives`, `Services.Initiatives.Cli`, `Nexaflow.Tests.Fixtures` — **nothing else** |
| `Nexaflow.Tests.Maths` | `net10.0`, MSTest exe | `Nexaflow.Maths` — the LaTeX parse tree, its printer, the command table, grids. Runs the 238k-formula corpus in seconds because nothing here is drawn | `Nexaflow.Maths`, `Nexaflow.Tests.Fixtures`, and AngouriMath **as an oracle** (it writes LaTeX and knows what structure it wrote) |
| `Nexaflow.Tests.EngineContract` | `net10.0`, MSTest exe | The content engine's public contract, proved from outside it: content shown, typed and pasted into, scrolled, searched and painted through nothing but what `Nexaflow.Markdown` makes public, on a headless medium of its own (`HeadlessMedium`) — the face a text control in any toolkit is built on. Nothing grants it the engine's internals, and nothing may: a test here that needs one has found a hole in the contract, mended in the contract | `Nexaflow.Markdown`, `Nexaflow.Tests.Fixtures` — **nothing else**, and no internals |
| `Nexaflow.Tests.Providers` | `net10.0-windows`, MSTest exe | Provider clients — network-free provider surface, config round-trips, `PromptComposer`, `LlmAttachment`, Aria wire protocol | the provider projects, `Nexaflow.Tests.Fixtures` |
| `Nexaflow.Tests.AiHost` | `net10.0-windows`, MSTest exe | The AI host — its pipe protocol, the client's lifecycle and watchdogs against a host faked in-process, and the real `Nexaflow.AiHost.exe`, copied into `AiHost\` beside the tests as it sits beside the app | `AiHost.Contracts`, `AiHost.Client`, the host exe (`HelperFolder`), `Nexaflow.Tests.Fixtures` |
| `Nexaflow.Tests.Fixtures` | `net10.0` class library | **Generates the sample dataset**, plus `UiFixtures` (the material the journeys open), `ViewerMap`, [`TestTemp`](#files-a-test-writes-testtemp) (where every test's files go), [`TestAppData`](#what-the-app-itself-writes-testappdata) (where a test host's configuration, drafts and cache go), and how the built app is found and started for a journey (`BuiltOutput`, `AppLaunchRecipe`). Not a test project — no MSTest, no `[TestClass]` | nothing (deliberately dependency-free) |

**TeX's own layout rules are tested in `Nexaflow.Tests.Visuals`, under `Markdown/Latex/Typesetting/`** — where an
integral's limits go, which face a letter comes from, how far a sized delimiter grows — measured on what the builder
sets, and run in CI with the rest of the suite.

No `Nexaflow.Tests.Features*` suite references the app (they mirror the architectural rule that features
don't depend on it). The sample-data generator therefore lives in its own dependency-free library,
`Nexaflow.Tests.Fixtures`, so the test projects can share it without one test exe dragging in another
(and without pulling the app's x64 RID into the feature tests).

### Why the feature tests are four projects

The feature suites are split by **subject**, so a viewer change rebuilds only `Viewers` — one project referencing
~50 feature assemblies would rebuild everything for any test edit. Two consequences worth knowing:

- **`Search/` follows the split.** It is one `<Feature>SearchableTests.cs` per feature, each in its feature's suite,
  because a single search folder would reference nearly the entire graph — exactly the cost the split exists to
  remove. Only the feature-agnostic ones (query syntax, term parsing, the conformance guard) sit together.
- **`Architecture` is the heaviest project on purpose.** Its guards reflect over every
  `Nexaflow.Features.*.dll` *and* every suite DLL matching `FeatureTestSuites.Patterns`, so it references
  the suites to bring both sets into its output directory rather than guessing at sibling `bin` paths that
  shift with configuration and target framework. It is also the project nobody edits while working on a
  feature. **A new suite must be added to `Patterns`** — that is the one place the discovery is spelled out,
  and a suite missing from it silently drops out of the `[CoversNode]` guard.

Namespaces don't follow the project: a test in `Viewers` is `Nexaflow.Tests.Features.Audio`. That keeps the
folder→feature convention `CoverageGuardTests` enforces readable across all four assemblies.

**Which project a test belongs in is decided by its subject, not its imports.** A test whose subject is an
IO library goes in `Tests.IO`; one that merely reaches through an IO library on its way to a feature —
`Text` opening a file via `EncodingDetector`, `Compressed` browsing through the VFS — stays with the
feature. The rule is worth stating because the second kind is far more common, and placing those in `Tests.IO`
would drag the whole feature graph into a project whose value is that it has none of it.

**The same rule places `Tests.Initiatives`.** Its subject is a toolkit-free backend library, like `Tests.IO`'s, so the
suite is plain `net10.0` — no shell, no desktop — which also keeps the `initiatives`
[mutation target](#mutation-testing-strykernet) cheap and safe to run. The ProductManager *feature* — its model, the
view-models and the AI client tools — is tested in `Tests.Features`, and its Avalonia views in `Tests.Shell`. A test
belongs in `Tests.Initiatives` when its subject is `Nexaflow.Services.Initiatives(.Cli)`; one that reaches it through
the feature stays with the feature.

## Running

```powershell
# Build + run a project's tests (MSTest runner exe):
& $nfi build src/Nexaflow.Tests/Nexaflow.Tests.Features/Nexaflow.Tests.Features.csproj
$exe = "src/Nexaflow.Tests/Nexaflow.Tests.Features/bin/x64/Debug/net10.0-windows10.0.19041.0/Nexaflow.Tests.Features.exe"

& $exe --filter "TestCategory!=Desktop&TestCategory!=Interactive"   # what CI runs
& $exe --filter "TestCategory=UI"                        # UI tests — needs an interactive desktop
& $exe --filter "TestCategory=Interactive"               # calls real OS services — dev machines only
& $exe --filter "FullyQualifiedName~SampleFileDetection" # one class
```

`nfi build` is `dotnet build` on a shared pool: every session's builds run on one set of MSBuild workers that nfi's
resident process keeps — half the machine's cores, reused from build to build, let go after ten idle minutes — where
each `dotnet build` starts a set the size of the machine and leaves it running for a quarter of an hour. With several
sessions at work, that is the difference between one set of build processes and dozens. Several `--project` entries
build side by side, so what they share is built once, and an entry is restored only when something its restore reads
— a project file in its closure, what those import, a `Directory.*`, `NuGet.config` or `global.json` above them — has
changed since it last restored. The compile host's design-time builds, which edit checks wait on, run on a second,
two-worker pool, so they never queue behind a long build of the same tree.

### Fast inner loop

Features don't depend on the app, so feature work never needs the solution build: build only the feature csproj you
touched, then the one suite that owns it, and run it with `--filter "FullyQualifiedName~<Class>"` — the suites are split
by subject, so editing a viewer test rebuilds only its own suite. `nfi test <node-id>` chooses and runs the tests for you
(CLAUDE.md → *Prove*). Output is under `bin/x64/<Config>/` — the solution is pinned x64, so a
`bin/<Config>/` without `x64` is not this build's output; delete it.

After any change touching `Nexaflow.Shell`, `.Session`, `.Assistant` or `.Host`, run their unit tests before committing:

```powershell
& $nfi build src/Nexaflow.Tests/Nexaflow.Tests.Core/Nexaflow.Tests.Core.csproj
src/Nexaflow.Tests/Nexaflow.Tests.Core/bin/x64/Debug/net10.0-windows10.0.19041.0/Nexaflow.Tests.Core.exe --filter "FullyQualifiedName~Unit"
```

UI journeys are never part of the inner loop — they take over the mouse and keyboard. Run them last, after the other
suites (which build the fixtures they open), either [in Windows Sandbox](#running-journeys-in-windows-sandbox) or on a
machine you are not using:

```powershell
src/Nexaflow.Tests/Nexaflow.Tests.UIJourneys/bin/x64/Debug/net10.0-windows10.0.19041.0/Nexaflow.Tests.UIJourneys.exe
```

The journeys drive the app the installer ships — `Nexaflow.exe`, built from `Nexaflow.Shell` (`BuiltOutput.App`) — with
its contract: the launch switches, the AutomationIds, the crash and binding logs, and the `MainWindow` window.

### Running journeys in Windows Sandbox

`Nexaflow.Tests.Sandbox` runs the journeys inside Windows Sandbox, so the real mouse and keyboard input they send lands
on the sandbox's desktop instead of yours. It also launches the app there to look at and drive — by hand in the
sandbox's window, or through its verbs, which is how an assistant takes a screenshot or clicks while debugging a
journey. Build the solution, then:

```powershell
$sbx = 'src/Nexaflow.Tests/Nexaflow.Tests.Sandbox/bin/x64/Debug/net10.0-windows/Nexaflow.Tests.Sandbox.exe'
& $sbx start                                  # copy the build, boot it; its window opens maximised beside your work
& $sbx run "FullyQualifiedName~HelpJourney"   # follow the console; the exit code is the runner's
& $sbx launch --tab SystemInfo                # the app, started exactly as a journey starts it
& $sbx shot --window                          # prints the PNG's path
& $sbx tree RibbonBarControl --depth 2        # control type, name, #AutomationId, bounds
& $sbx click Ribbon_Processes                 # a target is an AutomationId, name:<text>, or x,y
& $sbx type "hello" --into AiInputBox
& $sbx key ctrl+a
& $sbx stop
```

- **The window stays open.** The sandbox has a desktop only while its window is connected: closed, there is nothing
  to capture or drive, and `show` reopens it. `start` puts it on the first monitor that is not the primary
  (`--monitor DELL` names one) and hands the foreground back, so your typing stays on your desktop.
- **One exe is both ends.** On the host it starts and stops the sandbox through `wsb`; inside, `agent` serves the verbs
  from the session folder, `TestResults\sandbox\<started>\` (git-ignored), which also holds each run's console and TRX
  (`runs\`), the screenshots (`shots\`) and the agent's log. Drive it through the verbs, never by writing those files.
- **A session runs the build `start` copied.** `start` copies three output folders — the app's, the journey suite's and
  this tool's — into the session's `build\`, each at its path in the checkout, says what it copied and how long it took,
  and starts the agent from the copy; `status` names it. A binary run from inside a copy finds its builds there
  (`BuiltOutput.Root`, marked by the copy's `built-output-snapshot.json`), so `launch` and every journey `run` start the
  copy's app, and the whole session tests exactly what was built when it began. Rebuild the checkout whenever you like
  while a run goes on; the next `start` picks the rebuild up. The one output a build cannot replace meanwhile is this
  tool's own, on the host, while a verb is running from it — `run` follows its console until the run ends, and Ctrl+C
  stops following without stopping the run. `stop` removes the copy, and `start` removes any an earlier session left.
- **What the sandbox shares**: this checkout, mapped writable at `C:\nexaflow`, so the journeys run from the session's
  copy of the build, read the checkout's sources and fixtures, and write `test-samples` and their results back exactly
  as on the host; your .NET, read-only; and the host's Visual C++
    runtime and Edge WebView2 runtime, which the clean image lacks. WebView2 is mapped read-only where a per-machine
    install puts it, and the sandbox's `BrowserExecutableFolder` policy points every app at it — the loader finds no
    runtime by that folder alone or by `WEBVIEW2_BROWSER_EXECUTABLE_FOLDER`, but takes the policy — so the Web viewer and
    its journeys run there. Not the clipboard, printers or camera — and the microphone only
    with `start --audio`. It has the host's GPU unless `start --no-gpu` takes it away — a PC with no NVIDIA card, where Nexaflow's own models run on the CPU. It gets 16 GB unless `--memory` says otherwise.
  - **The `NEXAFLOW_TEST_*` variables set where you `start` it go with it**, so a journey finds the models and media it
    finds on your desktop: a path outside the checkout is mapped read-only under `C:\nexaflow-host\<variable>` and the
    value rewritten to match, a path in the checkout is rewritten to its place in the mapping, anything else is passed
    as it is.
- **Smart App Control follows the host.** The clean image boots with it on, which refuses an agent freshly built here,
  unsigned and with no reputation yet. Off on your machine, `start` turns it off in the sandbox before the agent starts;
  on, the sandbox keeps it, and an agent rebuilt since the last `start` can be refused there.
- **A `start` that gives up leaves the sandbox up.** Without an agent after four minutes it says so and exits, and the
  sandbox and its window stay for you to look at; `stop` them. The window shares no handle with `start`, so a caller
  reading `start`'s output sees it end when it ends.
- **Input waits for a run.** While a run drives the desktop, `run`, `launch`, `click`, `type` and `key` are refused;
  `shot`, `tree` and `status` still answer, so a running journey can be watched.
- **What differs from your desktop**: no USB passthrough, so the USB journeys have nothing to drive; and the sandbox
  user is an administrator with UAC off, so an elevation never prompts.
- It needs the Windows Sandbox feature and its app's `wsb` command.

### What a failed journey leaves

A journey failure is diagnosed from what the run kept, not by running it again until it repeats — a failure that
shows one run in four, or only under some load, may not come back on demand. So every failed check records the
moment it failed (`JourneyEvidence`, through `UiJourneyTestBase`'s checks and `RunStep`), into
`TestResults\journey-logs\<test>-<time>\` in the checkout — which the sandbox shares, so a sandbox run's evidence lands
on the host:

- **`NN-<check>.png`** — the window as it looked.
- **`NN-<check>.txt`** — the failure, what had focus and which window was in front, and the window's whole UI Automation
  tree in the *raw* view: collapsed and off-screen parts too (marked `offscreen`), since a search walks past them.
- **For a control that was not found**, the failure itself says what happened next: `appeared 1.4 s after the check
  gave up` — the journey waited on the wrong thing or too little — or `still absent 5 s after` — the app never
  exposed it. The tree is taken before that look, so it is the tree the failed search saw.

The first five failures of a test are captured; later ones are mostly consequences of the first. The capture's time is
not charged to the journey's budget. The app's own logs of a failed run (crash logs, binding errors, its log folder)
go to the same folder.

### Flaky tests in CI

CI runs the suites through `tools/ci/Invoke-UnitTests.ps1`, which reads each suite's TRX report rather than its
console, and gives every failed test one re-run, by name, in the same job:

- **Failed twice** — an `::error` annotation titled with the test's fully qualified name and carrying its message,
  so the PR check names the test. The job fails.
- **Failed, then passed** — a `Flaky test` `::warning` naming it, and the job stays green. The test is added to
  `flakes.json` (test, project, commit, run id, message) in the run's `test-results` artifact, beside the TRX
  reports. The run's summary page lists both kinds.
- **A suite exits non-zero with no failed test in its report** — a crash, an abort, a filter that matched
  nothing — fails the job on the suite's exit code, with nothing re-run.

The runner has 4 cores to a developer machine's 32, so a test that leans on real time — a file watcher's or a shell
notification's debounce window, a `Thread.Sleep` waiting for something to settle — can pass every time at a desk and
fail there. The re-run keeps it off pull requests that never touched it; it is not the fix. A flake is fixed one at a
time by making the test deterministic: give the code under test a `TimeProvider` and let the test move the clock
itself (`GpuSchedulerTests.ManualClock` fires its timers on `Advance`), or wait on the event the code raises rather
than on a duration. Never by a retry attribute, a longer sleep or a wider timeout — those only move the threshold the
slower machine falls over.

To run it locally against your own Release build:

```powershell
./tools/ci/Invoke-UnitTests.ps1 -Suites ([ordered]@{ 'Nexaflow.Tests.IO' = 'net10.0-windows' }) -ResultsDirectory "$env:TEMP\test-results"
```

### What the app itself writes (`TestAppData`)

A test never touches the user's own drafts, cache or configuration. Every test host is set apart as it loads:
`src/Nexaflow.Tests/Directory.Build.targets` compiles `TestHost/TestHostIsolation.cs` into each project that references the
MSTest runner, and its module initializer points `NEXAFLOW_CONFIG_DIR` at a folder of the host's own (`TestAppData`). A suite
arranges nothing, and `TestHostIsolationRulesTests` refuses test code that moves the variable.

### Files a test writes (`TestTemp`)

A test never writes into the machine's `%TEMP%` itself. `TestTemp` (`Nexaflow.Tests.Fixtures`) gives each test host one
folder, `%TEMP%\nexaflow-tests\<suite>-<pid>-<id>`, claimed on first use and deleted with everything in it when the host
exits:

| You want | Use |
|---|---|
| a folder that exists | `TestTemp.Root` |
| a fresh, empty folder | `TestTemp.CreateSubdirectory("prefix-")` |
| a fresh, empty file | `TestTemp.CreateFile(".ext")` |
| a path to write yourself | `Path.Combine(TestTemp.Root, $"name-{Guid.NewGuid():N}.ext")` |

Deleting what a test made is still worth doing for anything large, but forgetting costs nothing past the run. A host
that dies without exiting cannot delete its folder; the next host to start does, because the lock file beside each
folder is held only by a live host. `TempHygieneRulesTests` (Architecture) fails on `Path.GetTempPath()`,
`Directory.CreateTempSubdirectory()` or `Path.GetTempFileName()` anywhere in test code.

### Categories

- **Unit / non-UI** — fast, headless, no desktop. The default for CI.
- **`TestCategory("Desktop")`** *(`Tests.Core`, `Tests.IO`, `Tests.Visuals`)* — needs the interactive desktop
  session: the shell's change notifications, its icon caches, or a surface driven as a person drives it. Never run
  in CI, and carries **`[DoNotParallelize]`**: what it leans on is machine-wide, so two at once interfere, which
  surfaces as a *different* test failing on each run rather than as anything resembling a real bug.
- **`TestCategory("OwnedModel")`** *(`Tests.Core/AiPaths`, and `OwnedModelTests` in `Tests.AiHost`)* — the agent loop
  and the AI host on a real model, Gemma 4 E4B, where a machine has it. The AI-path suite checks the app's own paths, so
  it runs the model greedy (`NEXAFLOW_AI_GREEDY`) and each run gives the same replies as the last; `OwnedModelTests`
  checks the model's sampling itself, drawing on fresh hosts so a seed repeats. The model comes from **the test store**,
  `NEXAFLOW_TEST_STORE`: one model store, laid out as the AI host keeps it (the machine's own `%ProgramData%\Smile-Forge\Models`,
  or a copy), each model under its catalog folder and the CUDA pack under `runtime\<id>`, which every suite on a real model
  shares. A test names a model by its catalog id and its part, as an app does; its host keeps the test store and downloads
  nothing, and a part built for the GPU runs where the store holds the CUDA pack this machine runs — Gemma runs on CUDA
  there and on the CPU otherwise. Reference data — the makers' readings a port is held to — is named apart, by a
  `NEXAFLOW_TEST_*_REFERENCE` variable of its own. Without the store they are **inconclusive**, which is what
  they are in CI. One host and one loaded model serve a run, so the classes do not parallelise. They assert what the
  harness owns — the tools called and their arguments, what was asked for approval, the page's state afterwards, the
  reply's language, and that the run ended by answering within a bounded number of corrected tool blocks — never the
  wording, which varies between models and runs; the one content check is a fact only a recording holds, spoken by
  the machine's own voice. `NEXAFLOW_TEST_TRANSCRIPTS` names a folder to write every run's turns to — what to read
  when one fails. The app does the same for its own runs when started with `NEXAFLOW_AI_TRANSCRIPTS` naming a folder:
    one file a run, every message the model was sent and everything it wrote back, whole — what to read when a journey
    on the real models goes wrong.
  - **Journeys on a scripted model** *(`Tests.UIJourneys`, `AssistantJourney`)* — what the assistant does through the UI, on
    answers written in advance: the app's own OpenAI provider, its base URL pointed at a `ScriptedModelServer` the test
    process runs. Only the model is not real, so the journey chooses what it says, which tool it calls and how long it goes
    on answering, and reads back what the app sent it. They need no model, no key and no network, and run wherever a
    journey does. A provider's own reading of the wire format is tested against the same server (`OpenAICompatibleServerTests`).
  - **Journeys on the app's own models** *(`Tests.UIJourneys`, `TestCategory("OwnedModel")`: `BackgroundTasksJourneyTests`,
    `VoiceConversationJourneyTests`, `MarkdownDocumentWorkJourneyTests`)* — the real app on Gemma 4 E4B and whatever else
    the journey's workspace assigns. The app is started on the test store, `NEXAFLOW_TEST_STORE`, as its `NEXAFLOW_AI_DIR`,
    the store holding those models, each file verified; seeded into the journey's own config, the workspace's grid names
    them. Unset, they are **inconclusive**. A journey's app downloads nothing, so the store holds
    every part the journey meets — a journey that makes pictures needs the picture safety check too
    (`tools\image-safety-classifier-m`), which every picture made passes, and `OwnedModelFolder` makes it inconclusive,
    naming the part, where it is missing; a part the app offers for download on screen ends the journey there, inconclusive,
    through `NeedsHere`, rather than leaving the rest to wait out timeouts on a model that cannot arrive. A seeded grid
    sets `"LocalSeeded": true`, so the app's first-run setup gives no other model the store holds a job the journey did
    not — HiDream for high-quality pictures beside Z-Image, say. They run in Windows Sandbox like any journey — it forwards
    the variable and maps the store in read-only — and assert the shape of what a model made, never its wording. A
    journey that meets a model without being about one — Convert to Markdown in the PDF and image viewers — starts its app
    on an `EmptyModelStore` instead: a model folder and a temp folder of its own, empty, so it meets the same app on every
      machine whatever that machine's store holds. A reading under way is not driven there: a real one ends sooner than a
      journey can be sure to press Pause, so `PagesToMarkdownTests` holds one open.
    - **Apps sharing the AI host** *(`SharedHostMeasurements` in `Tests.AiHost`, `TestCategory("OwnedModel")`)* — on the GPU,
      with the test store's CUDA pack, and `NEXAFLOW_TEST_ARIA_MODEL` naming the background app's model where one is used.
      Several apps join one service run in the test (`ServiceUnderTest`: its supervisor in the test process, its worker the
      host executable on the test store), each under a name of its own as apps join the machine's service: Nexaflow's voice
      beside another app's thinking and a third app asking of the model Nexaflow holds; an app that asks and stops reading
      (`UnreadClient`, a bare connection below the SDK, whose client reads every reply off the pipe however slowly its caller
      takes them) beside one that reads, whose replies come as fast as alone; and a picture one app draws on a card made
      tight (`GpuBallast`, device memory held through the pack's CUDA runtime) sending another app's conversation model away
      and back. `NEXAFLOW_TEST_MEASUREMENTS` names a file their numbers are appended to.
    - **The AI host service, installed** *(`AiHostServiceJourneyTests` in `Tests.UIJourneys`, `TestCategory("Machine")`)* —
      installs the built `aihostSetup` and `aihostServiceSetup` MSIs, so it runs only in Windows Sandbox and is inconclusive
      anywhere else; build the solution and `aihostServiceSetup` (which builds `aihostSetup` too) first, and name the test store, `NEXAFLOW_TEST_STORE`, holding Gemma 4 26B A4B and the CUDA
      pack. From the outside, as a machine gets it: the model and the pack, copied into the sandbox user's earlier model
      folder, are moved into the service's store as it installs; the service runs with the machine under its own account and
      keeps the store, every user reading; Nexaflow — started as a journey's app, yet joining the service
      (`NEXAFLOW_TEST_JOIN_SERVICE=1`) — answers from it, and Settings show the service's memory share, read-only; the SDK's
      sample, given no host of its own, answers from the same service; a worker killed under them is replaced; with the
      service stopped, the AI's line says Nexaflow's own models cannot run, and why (`AiBar_LocalAiNotice`), and the sample
      has no host — none of its own in the service's place; back, the line clears and Nexaflow answers again; and
      uninstalling the service gives the store back to every user, an app's own host then running what the store holds. What each tool it
      ran said is written to `TestResults\aihost-service\`.
- **`ImageModelTests`** *(`Tests.AiHost`, `TestCategory("OwnedModel")`)* — the host drawing with Z-Image Turbo's real
  graphs, `z-image-turbo` from the test store, on the CUDA pack there — the model is built for the GPU only. They assert a
  drawing's shape: its
  steps, its size, a picture rather than a flat field, the same picture from the same seed, a stop between steps, and
  the prompt encoder's tokens against Hugging Face's; the fox one draws is attached to the run's results to look at.
    Unset, each is **inconclusive**. How the build compares with PyTorch is `tools/ai-models/z-image-turbo/check_z_image.py`.
  - **`HiDreamModelTests`** *(`Tests.AiHost`, `TestCategory("OwnedModel")`)* — the same for HiDream-O1's graph:
    `hidream-o1-image` from the test store, on the CUDA pack there.
    They assert its fifty steps, its size, a picture rather than a flat field, a stop between steps, a size it was not
    trained on refused, and the prompt read as HiDream's processor reads it; the fox it draws is attached to the run's
    results. Unset, each is **inconclusive**. How the build compares with PyTorch is
              `tools/ai-models/hidream-o1/check_hidream_o1.py`; the sampler's port is held to HiDream's own by `HiDreamSamplerTests`.
  - **`MossImageModelTests`** *(`Tests.AiHost`, `TestCategory("OwnedModel")`)* — the same for MOSS-Image's parts:
    `moss-image` and its LoRAs from the test store, on the CUDA pack there. They assert its fifty guided steps, the same
    picture from the same seed, a negative prompt and a style LoRA each changing the picture, the distillation's own
    eight steps, and what a model takes not refused before anything loads; the pictures are attached to the run's
    results. Unset, each is **inconclusive**. How the build and each LoRA compare with PyTorch is
    `tools/ai-models/moss-image/check_moss_image.py` and `check_moss_loras.py`; the sampler's port is held to the
    recipe's loop by `MossSamplerTests`.
    - **`VideoModelTests`** *(`Tests.AiHost`, `TestCategory("OwnedModel")`)* — the host filming with Wan2.2-TI2V's real
      graphs, `wan2.2-ti2v-5b` and `fastwan2.2-ti2v-5b` from the test store, on the CUDA pack there. They assert a clip's
      shape — FastWan's three steps and the full model's fifty, each latent frame decoded, an H.264 MP4 of the size and
      length asked for (read by `Mp4Reader`), a clip from a picture, a stop between steps, a length the model does not make
      refused — and the prompt tokenised as UMT5's tokenizer reads it; the clips are attached to the run's results to
      watch. Unset, each is **inconclusive**. How the build compares with PyTorch is
      `tools/ai-models/wan2.2-ti2v-5b/check_wan.py`; the sampler and the prompt's cleaning are held to Wan's own by
      `WanSamplerTests`.
- **`OllamaToolCallTests`** *(`Tests.Providers`)* — native tool calling against the Ollama server on this machine:
  `NEXAFLOW_TEST_OLLAMA_MODEL` names a pulled model whose capabilities include tools (it must call the tool offered,
  then answer what came of it), `NEXAFLOW_TEST_OLLAMA_PLAIN_MODEL` one without (it must not be offered them natively).
  Unset, each is **inconclusive**. The cloud providers' tool mapping is pinned without a network in `RequestMappingTests`.
- **`CloudGenerationTests`** *(`Tests.Providers`)* — pictures and clips from the real OpenAI and Gemini APIs, each
  billed: `NEXAFLOW_TEST_OPENAI_KEY` / `NEXAFLOW_TEST_GEMINI_KEY` with `NEXAFLOW_TEST_<OPENAI|GEMINI>_IMAGE_MODEL` (it
  must draw a picture, then work from it where the model takes pictures) or `…_VIDEO_MODEL` (it must make an MP4 at
  the model's shortest length). Unset, each is **inconclusive**; how a request is put and an answer read is pinned
  without a network in `GenerationProviderTests`.
- **The French and German phonemisers on real replies** *(`Tests.AiHost`)* — `NEXAFLOW_TEST_LEXICONS` names a folder
  holding the built lexicons (`fr.tsv.gz`, `de.tsv.gz`, from `tools/ai-models/kokoro-lexicons`) and espeak-ng's
  readings of real reply sentences (`context-fr-sentences.jsonl`, `context-de-sentences.jsonl`).
  `PhonemizerAgainstEspeakTests` counts the sentences that come out with espeak-ng's sounds;
  `SpeechModelTests` hear spoken turns through `nemotron-whisper-turbo`'s listening models, Whisper large-v3-turbo
  among them, and speak through `kokoro-82m`, both from the test store.
  `PhonemizerReadBackTests` (`TestCategory("OwnedModel")`, with the test store too) speaks them through Kokoro,
  hears them back through Whisper and fails when ours is understood worse than espeak-ng's own reading. Unset, they are
  **inconclusive**; the rules themselves are pinned without models in `SpeechNormalizerTests` and `LexiconPhonemizerTests`.
- **`TestCategory("UI")`** — means two different things by suite, so CI excludes `Nexaflow.Tests.UIJourneys` as a
  whole assembly rather than filtering on the category. In `Tests.Visuals` and `Tests.Core` it means only *lays out
  and draws on Avalonia's headless platform* — no window on screen, safe to parallelise and safe on a runner, so those
  run in CI. In
  **`Nexaflow.Tests.UIJourneys`** it means driving the real app (`BuiltOutput.App`) via FlaUI: each test launches a fresh app
  against an **isolated config root** (`NEXAFLOW_CONFIG_DIR` → a throwaway temp dir), so it neither depends on nor
  pollutes the developer's real `%APPDATA%` config. See `UITestBase`.

  The journeys live in one assembly so a run has one launcher and one prompt: separate assemblies would start
  separate test hosts, each asking for the machine and launching its own app, and the instances would steal one
  another's clicks. `UiTestGate` adds a machine-wide semaphore so even a concurrent host cannot put a second app on
  screen.

  **They reference nothing but the built app.** A journey that constructed its own input would be linking
  the assembly it is meant to drive through the UI — preparing and asserting with the same code. So
  anything that cannot be clicked into being (a git repository, a disk image, a seeded workspace config)
  is built into `test-samples/ui/` by the suite that owns that format, as part of that suite's normal run,
  and looked up through `RequiredFixture`. A missing fixture is **inconclusive**, not a failure: it means
  the corpus has not been built on this machine, which says nothing about whether the app works.
  **Run the other suites first.**

  > **They ask before taking the machine.** The first launch in a run puts up a confirmation
  > (`UiTakeoverPrompt`), because these drive the real mouse and keyboard: started while you are working
  > they interrupt you *and* flake themselves, since a click meant for the app lands wherever focus
  > actually went. Answer no and every UI test in that run reports inconclusive rather than re-asking.
  > It is asked once per process at the first launch — not at assembly load — so a headless run never
  > sees it, and it is suppressed entirely on CI (`CI`, `TF_BUILD`, `GITHUB_ACTIONS`, `JENKINS_URL`,
  > `TEAMCITY_VERSION`) or with **`NEXAFLOW_UITESTS_NOPROMPT=1`** for a deliberately unattended local
  > run. An unanswered prompt proceeds after thirty seconds, so nothing can stall on an absent human.
- **`TestCategory("Interactive")`** — calls a real Windows service instead of a fake, to prove our use
  of an external API is actually correct. Read-only and safe to run on any developer machine, but the
  results depend on that machine's state, so CI never runs them (the workflow filters out both this
  and `Desktop`). The worked example is `AqsTranslatorInteractiveTests`, which exercises the Windows Search
  COM interop: the interop declarations are a hand-transcribed vtable, and only a real call can prove
  the layout is right — a wrong slot is an access violation, not a failed assertion. Such a test
  asserts on the *contract* (a clause came back naming the property asked for), never on what happens
    to be indexed, and calls `Assert.Inconclusive` when the service isn't running.
  - **`TestCategory("Wsl")`**, always beside `Interactive` — the WSL backend against this machine's default
    distro: the location contract (`WslLocationContractTests`, working under `/tmp/nexaflow-contract`, since the
    contract works at the root), owners read by name, a change made inside Linux reaching a watch, a save keeping a
    script runnable, and the shell reporting its folder (`WslDistroTests`). Starting the distro is what they cost; they
    are `Assert.Inconclusive` where WSL has no distro. Run them alone with `--filter "TestCategory=Wsl"`. Journeys
    cannot reach WSL — Windows Sandbox has none — so this is where a real distro is proven.

### Reference corpora and snapshots (opt-in, never in CI)

Five tests compare rendered output against material that is deliberately **not** in the repository, and
are `Assert.Inconclusive` until an environment variable points them at it. They show up as skips in every
normal run, which is intended.

| Variable | Test | What it compares against |
|---|---|---|
| `NEXAFLOW_BARCODE_IMAGES` | `BarcodeReferenceImageTests` | Barcodes drawn by an unrelated generator — the only check that can catch a wrong pattern table. |
| `NEXAFLOW_LATEX_PICTURES` | `LatexPictureSweepTests` | A LaTeX corpus. |
| `NEXAFLOW_DIAGRAM_SNAPSHOTS` | `DiagramSnapshotTests` | *Our own* previous render of every diagram in the sample corpus. |
| `NEXAFLOW_METAFILE_CORPUS` | `MetafileCorpusTests` | Every metafile under `files\` — EMF, EMF+ and WMF, as Word documents keep them — played and held against GDI+'s playing of it (`gdiplus\<name>.png`, onto white at 96 to the inch, each one's size in `gdiplus\refs.csv`): how many of the small cells either inks come out alike. GDI+ draws a metafile's GDI text heavier than GDI or Word does, so the score ranks rather than gates. Writes `results\` beside them — `summary.txt`, `metafiles.csv`, and each below 0.90 ours beside theirs in `pages\`; `NEXAFLOW_METAFILE_CORPUS_ONLY` takes names and writes each one's laid tree. |
| `NEXAFLOW_PSD_CORPUS` | `PhotoshopCorpusTests` | Every `.psd` / `.psb` under the folder: each read, drawn and compared with the merged image Photoshop saved, then written back, read again and compared layer for layer. |
| `NEXAFLOW_DOCX_CORPUS` | `DocxCorpusRoundTripTests` | Every `.docx` under `documents\docx\` saved again as the Writing page saves it — unchanged, and after a run of a reader's edits drawn at random but the same for each document every time (typing, Enter, Tab, Backspace and Delete, stretches picked out with the keys and typed over or set bold, the formatting bar's controls, undo and redo), each made through the engine where the page draws words. Held against the package it was opened from: every entry back, every part nobody wrote in the same text and everything else the same bytes; every part reading as XML, every relationship a written part names still held, every part typed as it was, and none reading worse; the edit that first breaks a part named, with the markup before and after it kept in `broken\`. With `NEXAFLOW_DOCX_ROUNDTRIP_WORD` set to `all` or a number, Word opens that many edited saves and must open each whose original it opens. `NEXAFLOW_DOCX_CORPUS_ONLY` and `_LIMIT` narrow it. Writes `docx-roundtrip\` beside the corpus — `documents.csv` with every document's edits, `summary.txt`, and each edited save in `saved\`. |
| `NEXAFLOW_ODT_CORPUS` | `OdtCorpusFidelityTests` | Every `.odt` under `documents\odt\`, laid into its pages, its first page held against LibreOffice's (`renders\libreoffice\odt\<id>.p1.png` and `.p1.pdf`): the words each sets on it, the words it draws anywhere, and how alike the two pages' ink is. Writes `odt-fidelity\` beside the corpus — `documents.csv`, `summary.txt`, `index.html` and every first page, ours beside theirs; `NEXAFLOW_ODT_CORPUS_ONLY` takes ids, `NEXAFLOW_ODT_CORPUS_TREES=1` writes each first sheet's tree and both readings of its words. |
| `NEXAFLOW_ODT_CORPUS` | `OdtCorpusRoundTripTests` | Every `.odt` under `documents\odt\` saved again as the Writing page saves it — unchanged, with a word typed into its first paragraph, and through a flat document and back — and held against the package it was opened from: every entry back as it was, every word still said, every picture still there. Fails on anything lost; notes what the original itself broke. With `NEXAFLOW_ODT_ROUNDTRIP_SOFFICE` naming `soffice`, LibreOffice opens every edited save too, in a profile of its own, and must read the word typed. Writes `odt-roundtrip\` beside the corpus — `documents.csv`, `summary.txt`. |

`PhotoshopCorpusTests` logs each file as it finishes — its size, outcome and how long each step took — to
`NEXAFLOW_PSD_CORPUS_LOG` (default: the test's own temp folder), and writes the full report beside it as a `.tsv`.
A file is **Matched**, **Undrawn** (it holds what the Artist does not draw — adjustments, effects — or has no real
merged image, so it is only round-tripped), **Refused** (a colour mode the Artist does not edit, or a file cut
short) or **Failed**. Build it in Release first: a Debug build runs it several times slower.

```powershell
dotnet build src/Nexaflow.Tests/Nexaflow.Tests.Features.Viewers -c Release
$env:NEXAFLOW_PSD_CORPUS = "D:\datasets\psd"; $env:NEXAFLOW_PSD_CORPUS_LOG = "D:\datasets\psd-runs\full.log"
dotnet test src/Nexaflow.Tests/Nexaflow.Tests.Features.Viewers -c Release --no-build --filter "FullyQualifiedName~PhotoshopCorpusTests"
```

The last is a **before/after tool, not an absolute one**, and that is why its images are not committed:
text rasterisation depends on the machine's fonts and DPI, so a shared set would fail for reasons unrelated
to the change under test. Use it around a change:

```powershell
# on the base commit
$env:NEXAFLOW_DIAGRAM_SNAPSHOTS = "C:\snapshots"
$env:NEXAFLOW_DIAGRAM_SNAPSHOTS_WRITE = "1"
& $exe --filter "FullyQualifiedName~DiagramSnapshotTests"    # captures the "before"

# after the change
$env:NEXAFLOW_DIAGRAM_SNAPSHOTS_WRITE = ""
& $exe --filter "FullyQualifiedName~DiagramSnapshotTests"    # names every diagram that moved
```

A failure writes the new render beside the old one as `<name>.actual.png` so the two can be compared. Snapshot names are **positional** (`<sample>-<fence index>-<theme>.png`), so inserting a fence into a sample renumbers every fence after it and they all report as differences — re-capture rather than reading anything into that. **A
reported difference is not automatically a regression** — a deliberate improvement moves pixels too. It is a
prompt to look and decide, which is the step that is easy to skip without something insisting on it.

Reach for it whenever a change touches shared rendering rather than one diagram type. The unit tests assert
what a renderer was *asked* to draw; they cannot see a label drawn behind a box, a legend appended below the
visible area, or a group dropped before it reached the canvas — a before/after render can.

### Measuring markdown layout (opt-in, by hand)

`MarkdownLayoutBench` times laying a document out, step by step, over the sample corpus and
`docs/MarkdownSupport.md`: what **opening** a document costs laid whole, what **opening it as a page** costs — shown at the
room with a screen of it on screen, which lays a long document only as far as that (`opened`, how many pieces that laid, and
what the page holds once the rest has been read behind it) — what **one keystroke** in the middle of it costs, and
each step on its own — the reading, every stage the document is read by, the builder (nested languages apart from
markdown's own), painting (a fresh tree — all of it, and a screen of it — the same tree again, and what a keystroke laid where the page
was painted before it), and memory (what opening, a keystroke and each paint allocate, and what a document laid and painted
holds on to, and for the largest document each layer it holds and what opening it and typing in it allocate by type) —
with corpus totals for every nested language, every stage of each language's own
pipeline, and every kind of block. Rich text (RTF) is laid through the same steps — its samples and one long document
written as a word processor writes one — and totalled on its own (`rtfTotals`), so the markdown totals compare with every
run before it. And what **reading** a long document costs once it is open (`reading`), timed on a `NexaTextSurface` in a
window until the window is idle, since that is where it is paid — a screen down at a time from the top, the thumb dragged
anywhere, a turn of the wheel at three depths, the pointer's cursor and the block it is over, a drag down a screen, and
picking everything out — over a generated lecture script about a megabyte long and full of formulas, and
`docs/MarkdownSupport.md`. Each is a median, the step nine in ten come under, and the worst. It writes one JSON file per run
and asserts nothing.

What **writing** costs is its own test and its own file (`WhatWritingInADocumentCosts`, `markdown-writing-bench-*.json`),
because an edit laid as a changed string pays for laying out and painting and nothing else. Its keys go in as the window's
do (`ContentEngine.Input`), to a `NexaTextSurface` in a window, each timed until the window is idle, so the edit, the history
kept, the host told, laying out and painting are all in it. Over generated prose and C# at 50 KB, 1 MB and 50 MB, and prose
holding a 1 MB and a 5 MB C# fence, it times a keystroke at the top, middle and end (in and after the fence), taking back
the last step, taking back fifty one at a time, pasting a megabyte and carrying a word down the screen, each with what it
allocated, and says what fifty steps of history hold. It is bounded, since today's costs are what it measures: a size whose
opening, scaled from the size before it, would take over a minute is skipped, as is a place whose laying down to (timed as `reachMs`, scaled as the square of the distance from the size before) would, a step stops being repeated once its repeats
pass a minute, and fifty steps that would hold over 2 GB are not written — each recorded with why. The run is written again
after every document, with a `.log` beside it naming each step as it starts, so a stopped run keeps what it finished.

```powershell
tools/bench/Run-MarkdownBench.ps1 -Label "what changed"     # Release; runs kept in %LOCALAPPDATA%\Nexaflow\markdown-bench
tools/bench/Run-MarkdownBench.ps1 -Part Writing             # only what writing costs; -Part Layout for only the rest
tools/bench/Run-MarkdownBench.ps1 -Part Writing -Only fence # only the documents whose names hold "fence"
```

Compare runs taken on one machine in one configuration; the absolute numbers mean little on their own. Release is the
default because a Debug build checks every pipeline stage's output against its input, which a user never pays for.



### Measuring JPEG 2000 decoding (opt-in, by hand)

`JpxDecodeBench` measures the JPEG 2000 images in PDFs, sampled to a fixed few of each size (`-PerSize`, six by
default) or named (`-Only`, parts of their names separated by semicolons), with `Nexaflow.Media`'s decoder — the
managed JPEG 2000 decoder the PDF reader decodes them with — beside libopenjp2, the C library it follows, called in
process from the same bytes. The PDFs are
the 151 JPX test documents of the PDF filter Nexaflow used to build, which the script fetches at a pinned commit,
and the baseline PDF corpus `NEXAFLOW_PDF_CORPUS` names (`-PdfCorpus`) when it is set; `-Corpus` names other
folders instead. Every PDF is scanned for its JPEG 2000 images first, keeping only where each is, and only the
sample's bytes are read, so a corpus of any size costs little memory. It is two measurements, each a process of
its own:

- **Timing** sets both decodes side by side sample for sample first, and times only an image both decode alike:
  the managed decode on one thread and with its own threading, the reader's whole `JPXDecode` filter, and
  libopenjp2 on one thread and on one per processor, with totals per size of image so a fixed cost and a per-pixel
  cost show apart, and what each managed decode allocates. The sample is decoded over and over for some seconds
  before anything is timed, so the JIT has replaced the decoder's first code with its optimised code — without it a
  small image is timed in the few runs before that happens, several times slower than it decodes.
- **Profiling** samples the managed decode through EventPipe and puts each sample to a stage — tier-1 code blocks,
  tier-2 packets, the inverse wavelet, the inverse colour transform, the tile coder, codestream parsing, image
  output — on every thread, with a thread waiting on the jobs it handed out told apart from one working: once for
  the filter as the reader runs it, once for the serial decode. It runs with `DOTNET_ReadyToRun=0`, because a
  precompiled framework method (a wait, a copy, an allocation) carries no name in a sample, and its time would be
  counted to the code that called it. It counts allocations by stage and type from the collector's allocation
  ticks. A stage's share is sound; within a stage, the method a sample names is not: a thread is sampled where it
  can be stopped, so a loop's time shows on the next call it makes — a clear, a copy — and a change inside a stage
  is weighed by timing it, not by its samples.

Each writes one JSON file, and a log of how far it has got, and asserts nothing.

```powershell
tools/bench/Run-JpxBench.ps1 -OpenJpeg <folder> -Label "what changed"   # Release; runs kept in %LOCALAPPDATA%\Nexaflow\jpx-bench
```

`JpxComparisonSweep` (`-Compare`) is the check that the managed decoder matches libopenjp2: it decodes **every**
JPEG 2000 image in the corpus with both, from the same bytes, and sets their components side by side; the managed
decoder decodes it again with its own threading, as the reader does, and that is held to its serial decode. An image
they disagree on is kept as a file beside the run's `jpx-compare-*.json`, and the script prints the disagreements
grouped by what `opj_dump` says the codestream uses — wavelet, code-block style, precision, colour transform, tiling,
palette — so a cause shows as one group rather than thousands of images. Images go out one a thread on threads of
the sweep's own, not the thread pool the decoder hands its code blocks to. A change to the decoder is not done
while a sweep finds a disagreement.

```powershell
tools/bench/Run-JpxBench.ps1 -OpenJpeg <folder> -PdfCorpus <folder> -Compare
```

`-OpenJpeg` is an OpenJPEG checkout outside the repository: cloned at `-Tag` when it is absent and built with MSVC
when it has no `openjp2.dll`, so the baseline is a release build of the library a run names. As with the markdown bench, compare
runs taken on one machine in one configuration.

### Measuring JPEG decoding (opt-in, by hand)

`DctDecodeBench` measures the JPEG (`DCTDecode`) images in PDFs, sampled to a fixed number of each size (`-PerSize`,
forty by default) or named (`-Only`), with `Nexaflow.Media`'s decoder — a port of libjpeg-turbo, which the PDF reader
decodes every JPEG with — beside libjpeg-turbo's TurboJPEG library, called in process from the same bytes, and beside
Windows' own codec. The PDFs are the baseline corpus `NEXAFLOW_PDF_CORPUS` names, or the folders `-Corpus` names;
the corpus is scanned and sampled as the JPEG 2000 bench scans it, through the same `PdfImageRun`. Each image is
decoded by ours and by libjpeg-turbo and their samples set side by side first, and only an image both decode alike
is timed: ours serially and with its own threading, the reader's whole `DCTDecode` filter, libjpeg-turbo with its
SIMD code (which decodes on one thread), and — for a grey or RGB image — WIC, decoded and converted to bytes as a
reader would ask it, with whether WIC's samples match libjpeg-turbo's. It records what each of ours allocates, and
totals per size of image.

```powershell
tools/bench/Run-DctBench.ps1 -LibJpegTurbo <folder> -Label "what changed"   # Release; runs kept in %LOCALAPPDATA%\Nexaflow\dct-bench
```

`DctComparisonSweep` (`-Compare`) is the check that the decoder matches libjpeg-turbo: it decodes **every** JPEG in
the corpus with both, with libjpeg's default output and none of the PDF's colour rules, and sets the samples side by
side; ours decodes it again with its own threading, and that is held to its serial decode. Two outcomes agree in all
but name and are counted apart: an image whose components no TurboJPEG pixel format holds (two), and one libjpeg-turbo
fails on only after writing its output, where ours keeps that output with a warning. Any other disagreement is kept as
a file beside the run's `dct-compare-*.json`. A change to the decoder is not done while a sweep finds a disagreement.

```powershell
tools/bench/Run-DctBench.ps1 -LibJpegTurbo <folder> -Compare
```

`-LibJpegTurbo` is a libjpeg-turbo checkout outside the repository: cloned at `-Tag` (3.1.1, the release the decoder
was ported from) when it is absent, and built with MSVC and NASM — its SIMD code required — when it has no
`turbojpeg.dll`.

### Measuring JBIG2 decoding (opt-in, by hand)

`Jbig2DecodeBench` measures the JBIG2 (`JBIG2Decode`) images in PDFs, sampled to a fixed number of each size
(`-PerSize`, forty by default) or named (`-Only`), with `Nexaflow.Media`'s decoder — a port of PDFBox's, which the PDF
reader decodes every JBIG2 image with — beside jbig2dec, the decoder Ghostscript and MuPDF are built on, called in
process from the same bytes and the same `JBIG2Globals`. The PDFs are the baseline corpus `NEXAFLOW_PDF_CORPUS` names,
or the folders `-Corpus` names, scanned and sampled through the same `PdfImageRun` as the JPEG and JPEG 2000 benches.
Each image is decoded by ours and by jbig2dec and their bits set side by side first, and only an image both decode
alike is timed: ours with its globals read afresh, as jbig2dec's are; the reader's whole `JBIG2Decode` filter, which
keeps a document's globals from one page to the next; and jbig2dec — all on one thread, as JBIG2 decodes. It records
what ours allocates, and totals per size of image.

```powershell
tools/bench/Run-Jbig2Bench.ps1 -Jbig2dec <folder> -Label "what changed"   # Release; runs kept in %LOCALAPPDATA%\Nexaflow\jbig2-bench
```

`Jbig2ComparisonSweep` (`-Compare`) is the check that the decoder matches jbig2dec: it decodes **every** JBIG2 image in
the corpus with both, to its JBIG2 page — before the reader lays it out at the PDF's size and inverts it — and sets the
bits side by side. Any disagreement is kept as a file, with its globals, beside the run's `jbig2-compare-*.json`. A
change to the decoder is not done while a sweep finds a disagreement.

```powershell
tools/bench/Run-Jbig2Bench.ps1 -Jbig2dec <folder> -Compare
```

`-Jbig2dec` is a jbig2dec checkout outside the repository — jbig2dec is AGPL, measured against and never carried:
cloned at `-Tag` (0.20, the release `Jbig2Dec` expects) when it is absent, and built as a DLL with MSVC when it has no
`nexaflow-dll/jbig2.dll`.

### Coverage declaration (`[CoversNode]` / `[NoCoverage]`)

Every concrete `[TestClass]` must declare the product-tree node it backs with `[CoversNode("node-id")]`
(from `Nexaflow.Tests.Fixtures`, repeatable, also valid on a method), or opt out with `[NoCoverage("reason")]`
for tests that map to no single node (the `Architecture/` guards, `Fixtures/` sample-corpus tests). Abstract
test bases need no attribute. This is enforced at author time by the `Nexaflow.Analyzers.Coverage` analyzer
(NXCOV001 = missing declaration, NXCOV002 = stale id) and in CI by `CoverageDeclarationGuardTests` (one per
test assembly). `dotnet run --project src/Nexaflow.Services.Initiatives.Cli -- scan-tests . --suggest-attributes`
prints the starter set derived from the tree's existing `tests` snaplinks.

Put a `[CoversNode]` at **class level** only when the whole class covers that node (usually a container with
children); a specific behaviour (a leaf node) goes on the individual `[TestMethod]`(s) — the manifest then carries
precise class+method links. NXCOV003 flags a class-level leaf that over-claims because the class covers other nodes
too. Which node a capability's test declares — the Shared one, not the use case — is in
[product-graph.md → Features and Common / Shared](product-graph.md#features-and-common--shared-are-different-kinds-of-list).

The tree stays authoritative; the attributes are a cross-check with a one-click reconcile. `scan-tests` reflects the
built test DLLs (metadata-only, via `MetadataLoadContext` + the portable PDB for the source path) into the derived
**coverage manifest** (`.product/test-coverage.json`). The Integrity page reconciles that manifest against the tree
and shows each *declared-but-unlinked* test as a **non-gating advisory** with an **Add link** button (writes the
`tests`-concern `code` snaplink for you) — a separate channel from the gating snaplink issues, so advisories never
fail the installer. Id validity is checked against the live `.product/tree.json` (gitignored → absent in CI, where
the guard degrades to presence-only).

### What a builder is (`NXCB001`–`NXCB004`)

A `ContentBuilder` is one step of the chain in [markdown-ast.md](markdown-ast.md) — reading in, layout out — and owns
nothing. A language names its builder's type and the engine makes it, so `Nexaflow.Analyzers.Content` holds, as build
errors:

- **`NXCB001`** — one constructor, taking exactly what `ContentBuilder`'s takes: `(ContentReading, EditState,
  LayoutStyle, bool, ILayoutMedium, LayoutHost)`. Anything else a builder was going to be given is a fact about the content or about this
  showing of it, and belongs somewhere every builder can be given it the same way — the style, the tree, or a stage that
  puts it there. How wide it may be goes to `Lay(room)`, the one thing that changes without either changing.
- **`NXCB002`** — nothing told to it after it is made: no property with a setter.
- **`NXCB003`** — nothing public named that `ContentBuilder` does not declare.
- **`NXCB004`** — nothing makes a builder with `new`: the engine makes each from the type its language names.

`Directory.Build.targets` hands the analyzer to `Nexaflow.Markdown`, where the builders live, to the text surface
(`Nexaflow.Visuals.Avalonia.Text`), and to every project with views, where the engine's hosts are — apart from test
projects. Tests are the one place a
builder is made by hand — a fake of the base to hold it to what it promises — and the analyzer stays quiet in any
compilation that holds a `[TestClass]`. `ContentBuilderAnalyzerTests` (in `Tests.Features.Architecture`) puts each rule
to a compilation of its own.

### How a feature reaches a file (`NXIO001`–`NXIO003`)

A path a person opened may be on another machine ([remote-locations.md](remote-locations.md)), so a feature reaches it
through the awaitable members of `IVirtualFileSystem`. `Nexaflow.Analyzers.Io` holds that:

- **`NXIO001`** — a call to a file-system member marked `[BlocksOnIo]`, through the interface or a type implementing it.
  The mark names the member to await, and so does the report; a member marked `[BlocksOnIo(null)]`
  (`OpenReadWrite`) has none and serves local paths only.
- **`NXIO002`** — `System.IO` reaching the disk itself: a static of `File`, `Directory` or `ZipFile`, `Path.Exists`, or
  making a `FileInfo`, `DirectoryInfo`, `FileStream`, `FileSystemWatcher`, or a `StreamReader` / `StreamWriter` on a
  path. `Path`'s string work and a reader over a stream are not the disk.
- **`NXIO003`** — a `[LocalDiskOnly]` with an empty reason.

`[LocalDiskOnly("…")]` (in `IO.Common`) exempts code that only ever touches this machine's own disk: settings, caches
and stores under `%APPDATA%` / `%LOCALAPPDATA%`, or a path the file system has already resolved to a real local file.
It goes on the type or the member and covers what is lexically inside it, lambdas, local functions and accessors
included, never what it calls. Its reason says where the files are, because that is what review weighs.

`Directory.Build.targets` hands the analyzer to every C# project under `src\Nexaflow.Features\` and
`src\Nexaflow.Visuals.*` that is not a test project. It keys on where a project lives, so the codec backends, which have
no views, are held too, and it compares those paths ignoring case, because MSBuild names the same folder in
whichever case it was reached by. All three are **errors**: no feature or shared visual reports one, so a new call site
that blocks on the file system or reaches the disk itself fails the build until it awaits or carries the mark.
`BlockingIoAnalyzerTests` (in `Tests.Features.Architecture`) puts each rule to a compilation of its own.

### Automation ids (`NXUI001` / `AutomationIdJourneyCoverageTests`)

A journey can only click what it can find, and on this shell that means an `AutomationProperties.AutomationId`
— the visible name is copy that changes, and most of the chrome is icon-only buttons that have no name at all.
Two gates, at opposite ends of the same rule:

- **`NXUI001`**, from `Nexaflow.Analyzers.Ui`, warns on a `<Button>` (or `ToggleButton`, `RadioButton`, any
  control named `…Button`) with no id. Its subject is XAML, which Roslyn never compiles, so
  `Directory.Build.targets` hands every `AvaloniaXaml` item (`.axaml`) to the compiler as an `AdditionalFile` for it —
  automatic for any project with views, so a new feature inherits the rule by existing. An id given by a binding
  counts as one. A button inside a `ControlTemplate` or a `ControlTheme` is exempt: it is another
  control's chrome, and UIA reports the templated control instead. It is a **warning** on purpose — there is a real backlog, and an error would stop the build
  rather than shrink it.
- **`AutomationIdJourneyCoverageTests`** (in `Tests.Features.Architecture`) requires every id declared in a
  view (`.axaml`) to be named somewhere in
  `Nexaflow.Tests.UIJourneys`. Matching is loose — the id appearing anywhere in
  the journey sources counts — because a journey may hold it in a constant or pass it to a helper, and the
  failure worth catching is an id no journey mentions at all. It is a **ratchet**: the ids no journey names
  yet are listed in `Architecture/automation-ids-without-a-journey.txt`, and the two tests pull opposite ways — a
  new unreferenced id fails until it is covered or listed, and a listed id fails once it *is* covered or its
  view stops declaring it. The list can only shrink, and it cannot rot into a permanent allowlist.

An id whose value is a markup extension (`{Binding AutomationId}`) is skipped by both: the real id is computed
at run time, so there is no literal for a journey to name.

### Named languages (`NXUI002`)

A `NexaTextSurface` makes its engine with the language its content is written in, and shows nothing in a language nobody
named: reaching it before `WrittenIn` is set throws, and so does showing it in a window. **`NXUI002`**, from
`Nexaflow.Analyzers.Ui`, reads the views as `NXUI001` does and is an **error** on any surface setting no `WrittenIn` — as
text (`WrittenIn="markdown"` for a markdown document), a binding or a property element. A surface made in code is held to it by
the throw: the first test or journey that shows it fails.

### Binding errors (`BindingErrorLogProvider` / `known-binding-errors.txt`)

Avalonia reports a binding it cannot resolve — a member the bound object does not have, an ancestor that is not
there — only to its log, and leaves the target at its default: a card that should show options is simply
empty, and every check that does not look inside it passes. Under `--uiTest` the app writes each such error
once, as a signature without per-object detail, to `binding-errors.log` in its config root: the app's sink on
Avalonia's binding log (`Nexaflow.Shell/Services/BindingErrorSink.cs`) logs each one, and the destination of the
app's logs that takes them alone writes it down (`Nexaflow.Session/Services/Logging/BindingErrorLogProvider.cs`). `UITestBase`'s
teardown fails the journey on any signature
`Tests.UIJourneys/Infrastructure/known-binding-errors.txt` does not list, prints the signatures, and keeps the
log with the journey's other logs. The sandbox's `close` reports them too.

The baseline is a **ratchet** in the same spirit as the one above: each entry says why it stays, a fixed one is
a deleted line, and a new error fails the journey that made it. A signature is copied from the failure exactly.

### View-models that name WPF (`ViewModelWpfRatchetTests`)

A view-model that names WPF (`System.Windows`) cannot be drawn by the app's views, nor by any other toolkit's.
`ViewModelWpfRatchetTests` (in `Tests.Features.Architecture`) counts them: any C# file under
`src/Nexaflow.Features` or a `src/Nexaflow.Visuals.*` library that sits in a `ViewModels` folder or whose name
says `ViewModel`, and mentions `System.Windows` in its code — a `using` or a type written out in full; comments
and string literals are not code. The ones that still do are listed in `Architecture/view-models-on-wpf.txt`:
a new one fails, and a listed one that no longer names WPF fails until its line is deleted, so the count is the
work left and only goes down. The UI thread, timers and the clipboard are reached through `IShellServices`.

## Conformance suites — one contract, every implementor

Two contracts are written once in `Nexaflow.Tests.Features.Common` and inherited per implementor, rather
than restated by hand in each feature's folder. Derive a concrete `[TestClass]`, supply the two or three
things the base cannot know, and the inherited `[TestMethod]`s run against it — so a new implementor cannot
ship without being held to the same rules, and a rule added to the base applies everywhere at once.

| Contract | Base | Implementors |
|---|---|---|
| `ISearchable` — a page may decline regex, but never *appear* to support it | `Search/SearchableConformance.cs` (two tiers: with and without seeded content) | every searchable page |
| viewer `IFileAction` — `PerformActionAsync(p)` and `PerformActionAsync([p])` are the same user intent | `FileActions/FileActionConformance.cs` | every action with `OpensViewer => true` |

Each rule is one a hand-written test would assert in some features and not others — and the features that skip it
are the ones that drift. The file-action contract holds the two overloads to one answer: filtering by file type
applies to a one-item selection exactly as to a single file, an empty selection returns `false`, and an action
declaring `SupportsMultipleFiles => false` never opens a tab per file.

What the base deliberately does **not** test is the metadata half — that `StaticExperienceId` is declared
and the experience is mapped in the bundled file map. Reflection over every feature assembly covers that in
`FeatureTouchPointTests`; what reflection cannot do is *invoke* the action, which is the half this base covers.

Adding an action to the contract costs six lines:

```csharp
[TestClass]
[CoversNode("svg-open-actions")]
public class ShowSvgActionConformance : ViewerActionConformanceTests
{
    protected override IFileAction CreateAction(IShellServices shell) => new ShowSvgAction(shell);
    protected override string ExpectedPageKind => SvgTabRegistration.StaticPageKind;
    protected override string AcceptableFile   => @"C:\art\logo.svg";
}
```

Nothing touches disk: every viewer action is a pass-through to `IShellServices.OpenTab`, and the ones that
filter do it on the extension alone, so the paths are probes rather than fixtures.

## Coverage by feature

Feature assemblies (`Nexaflow.Features.*`) are tested across the `Nexaflow.Tests.Features*` suites,
**one folder per feature** (`Audio/`, `Compressed/`, `Projects/`, … — the Code feature's tests live under
`CodeIntel/`). Which suite holds the folder follows the feature's subject; shared support lives in
`Nexaflow.Tests.Features.Common`.
**Unit** = the headless `TestCategory!=UI` tests; **UI** = `[TestCategory("UI")]` (drives the real
shell via FlaUI). The file-viewer features additionally get a per-file open-smoke UI case from the
shared `SampleFileViewerTests` (each fixture → its viewer; see
[Per-file viewer UI tests](#per-file-viewer-ui-tests)).

**Per-component coverage is tracked in the product tree, not in this file.** A hand-maintained
coverage table here goes stale silently; the live record is the `tests` concern carried by every
component node:

- **In-app** — open the Product tab on the repo root: each node's `tests` concern shows `done`
  (real coverage backs it) or `should` (not yet assessed/covered).
- **From a Claude session** — read `.product/tree.json` via the product-folder skill and inspect
  the node's `{ "tag": "tests", "status": … }` link.
- **Durable per-release snapshot** — the concern tally table in
  [product/PRODUCT.md](product/PRODUCT.md).

When you add (or remove) tests for a component, update that node's `tests` concern in the product
tree — that is the maintenance step.

`Features.Common` (contracts) has no test folder of its own; its client-tool wire-protocol parser
(`ClientBlockParser`) and the agent loop are tested in `Tests.Core` (`Unit/ClientTools/`).

The file-reading view-models load and read off the page across `await` points, so `LogViewModel`/`TextViewModel`
tests run under `Infrastructure/AsyncPump.cs` (a single-threaded synchronization context): their continuations
come back to one thread as they do on the page. Each takes a smaller window and, for Logs, a smaller tail than it
ships with, so a short file is read the way a long one is. Three helpers in the suite's `Infrastructure/` stand in
for what a running shell and surface give a page: `UiRunningShell`, whose `RunOnUiAsync` does its work at once (a
substitute alone hands back a default task and never does it); `ScrollRecorder`, attached to a page's editor as its
view, which keeps the lines the page asked to be put on screen; and `EditorMarks`, what the editor's mark layers
make over the whole document — what a level wash, a filter veil or a search would draw.

### The session (`Nexaflow.Tests.Core`)

Covers the session, the assistant and the composition root the app runs over — background activity, config
manager + migration, conversation store, message center, panes and quick-open, shell services, workspace manager +
config scoping, the feature catalog / subfeature catalog / feature DI, the elevated bridge launcher, the client-tool
parser and agent loop, the `?` search route (`SearchQueryHandler`, `SearchClientTools`), help and the language packs —
on the app's own UI thread: the Shell's application on Avalonia's headless platform (`UiTurns`).

`Tests.Core` references the app, and the app hard-references every feature and provider assembly (they must land
in its output for `FeatureCatalog` to scan). So building it builds the whole solution — which is why everything that
does **not** need the app lives in the suites below.

### Visuals (`Nexaflow.Tests.Visuals`)

Covers the content engine as the text surface shows it, with no reference to the app: markdown parsing and rendering
(`MarkdownBuilder`, `NexaTextSurface`, extensions, pipeline, every language's builder and the layered layout), the
LaTeX formula tree/layout/caret model, the music engraver, writing in a document, and the surface's editing,
painting and highlighting — on Avalonia's headless platform with an application of its own (`VisualsSession`),
drawing with Skia. A surface stands in an off-screen window (`VisualsSession.Staged`), as one stands on a page, so it
is laid out, takes the keyboard and paints.

Its two categories are split by what they *need*, not what they touch — see [Categories](#categories) above.

### Component leaves (`Nexaflow.Tests.Components`)

Covers the shared leaves that are neither IO nor UI, and — like `Tests.IO` — references nothing above
them:

- **`Syntax/`** — `Nexaflow.Syntax`: the tree-sitter probe, the code highlighter, language injection,
  `SourceText`, `StructuralEdit`, XAML value highlighting.
- **`Search/`** — `Nexaflow.Search`: the `?` bar's query syntax and term parsing (globs vs regex).
- **`Elevation/`** — `Elevation.Contracts` DTO round-trips.
- **`Fonts/`** — `Nexaflow.Fonts`, over tables `FontTableWriter` writes byte for byte: TrueType outlines (on- and
  off-curve points, every kind of composite, glyphs that do not read), CFF outlines (every Type 2 operator, subroutines and
  their bias, hint masks, accented glyphs through each kind of charset, CID-keyed fonts by both FDSelect formats, programs
  that must not run), and the character map's formats. That the outlines are right in real faces is
  `Tests.Visuals.Avalonia/Icons/FontOutlinesOracleTests`: every glyph of every shipped face against the outline Skia draws.
- **`Media/`** — `Nexaflow.Media`'s JPEG 2000 decoder against images libopenjp2's `opj_compress` encoded
  (`Media/Jpeg2000/Fixtures/`), each chosen for a part of the standard: precisions, subsampling, tiles off the
  origin, precincts, every progression order, every code-block style, markers and tile-parts, the JP2 container, the
  irreversible path. A lossless image must decode to exactly the source the tests regenerate; a lossy one to the hash
  of what `opj_decompress` decodes it to (`expected.json`); a parallel decode to the serial one. The MQ coder is held
  to ITU-T T.88's test sequence on its own. `Jpeg2000FixtureMaker` writes the fixtures and is inconclusive unless
  `NEXAFLOW_OPENJPEG` names an OpenJPEG checkout built as `tools/bench/Run-JpxBench.ps1` builds it — run it after
  changing `Jpeg2000Fixture.All`, and commit what it writes. Its JPEG decoder against images libjpeg-turbo's
  compressor encoded (`Media/Jpeg/Fixtures/`): every colour space and subsampling, progressive, arithmetic, restart
  intervals, lossless predictors and point transforms, and damaged files cut short or corrupted. Each must decode to
  the hash of what libjpeg-turbo decodes it to, warning where libjpeg warns; a lossless one to its source as well; a
  parallel decode to the serial one. The vector inverse DCT is held to the scalar one over random blocks.
  `JpegFixtureMaker` writes the fixtures and is inconclusive unless `NEXAFLOW_TURBOJPEG` names a `turbojpeg.dll`
  built as `tools/bench/Run-DctBench.ps1` builds it. Its JBIG2 decoder against SerenityOS's JBIG2 test files
  (`Media/Jbig2/Fixtures/`, downloaded, with their README and licence): every generic region template with and
  without typical prediction and adaptive pixels, MMR, refinement, text regions and symbol dictionaries in both
  codings with aggregation, custom tables and carried contexts, halftone regions, striped pages, random access — each
  a coding of one picture, which each must decode to bit for bit without a warning. A file split as a PDF embeds it
  decodes with its globals, and one globals serves many decodes at once; files cut short decode with a warning,
  every byte of a few files flipped in turn gives a page or a `Jbig2Exception`, and a page claiming more than the
  memory limit is refused before it is allocated. Its sound (`Media/Audio/`): each format `SoundFiles` reads — a tone
  FFmpeg made once in Ogg Vorbis, Ogg Opus and MP3 (`Media/Audio/Fixtures/`, with the README that says how), and the
  sample set's WAV — read whole at its own rate and channels, and seeked to a frame it then reads from exactly; the rate
  converter and channel mix a converted sound is built on; the spectrum the player's bars draw; and the decode-ahead
  feed and its tap, driven with no device. Playback to the speakers and the speech devices are `Interactive`, and
  inconclusive where there are no speakers or microphone. Its video (`Media/Video/`): the MP4 writer, read back box by
  box and its sound through `SoundFiles`.

### IO leaves (`Nexaflow.Tests.IO`)

Covers the libraries under `src/Nexaflow.IO.*`, and references nothing above them — no app, no Features,
no Visuals. That is the point of the split rather than a side effect: these tests need no desktop session,
no shell and no config root (no IO library reaches one), so they are the fastest suite to run and the one
least able to fail for a reason that is not about its subject.

- **`Common/`** — `Base64Codec`, `DirectoryMover`, `FileSplitter`, `Glob`, `Hashing`, `TextTransforms`, and
  `FileTransferEngine`'s verified copies (a test seam changes what landed before the read-back). `SerialPortCatalogTests`
  lists this machine's COM ports without opening any. The USB probe's audio test signals, meter and endpoint catalog are
  that feature's own, tested in `Tests.Features.WindowsOS/UsbProbe/`; everything of `Nexaflow.Media` — WAV, PNG, sound
  decoded and played, the speech devices, the MP4 writer — is tested in `Tests.Components/Media/`.
- **`Location/`** — the location provider contract, written once as `LocationSessionContract` and inherited per
  backend (listing, ranged reads, atomic and conflict-checked writes, rename, delete, cancellation, reconnect), run
  against an in-memory host at 0, 80 and 250 ms of latency so a change that adds round trips shows as time; plus the
  path escaping and display form, and the runtime file system's routing. The async VFS over local paths is in
  `Common/` beside the sync tests.
- **`Protocol/`** — the DynamicProtocol engine, plus the ten-protocol corpus (`Protocol/Corpus/*.json`)
  and the protocol graphs authored against it (`Protocol/Definitions/*.json`), both copied to the output
  by the csproj. See [dynamic-protocol.md](dynamic-protocol.md) → *Reading the tests*.
- **`Network/`** — the device graph's identity lattice and the send guard.
- **`Usb/`** — descriptor parsing and the byte-for-byte descriptor maps against bytes captured from real devices
  (`UsbSamples` in `Tests.Fixtures`, built into devices by `UsbFixtures`), usb.ids naming and the store's updates
  against a fake linux-usb.org, the function and mode rules, the browsing model's paths and facts, the change diff,
  and the take-over gate: policy, ledger, and the broker's requests asserted against a fake bridge. The shared
  inventory, the live-tool support (function classes, guidance, HID usage names) and usb.ids' HID usage tables are
  tested on their own. `WindowsUsbInventoryTests`, `WindowsHidAccessTests` and `WindowsUsbStorageTests` read this
  machine's real USB tree, HID collections and USB disks — read-only and unprivileged, sending nothing to a device and
  reading no media — and are inconclusive where there are none. The binder itself changes drivers and is exercised by
  `spikes/UsbDriverBinding`, never by a test.

### Providers (`Nexaflow.Tests.Providers`)

Covers the provider clients (Claude, OpenAI, Gemini, Ollama, Aria) without touching the network:

- **Provider surface** — `Name` identity, `SupportsImages`, model listing (Claude's static list;
  OpenAI/Ollama return empty and never throw when the backend is unreachable), `GetModelInfo`
  (bound vs unbound / default-null).
- **Configs** (`ProviderConfigTests`) — defaults + JSON round-trip for all five provider configs,
  incl. Ollama's `KeepAliveValue` derivation rules.
- **Shared prompt plumbing** — `PromptComposer` (system-prompt split, attachment partitioning,
  file-list append) and `LlmAttachment` (MIME/extension image detection, `ResolvedMimeType`
  precedence, in-memory-vs-disk `ReadBytes`).
- **Aria wire protocol** — `PipeFrame` serialization round-trips and `AriaNamedPipeClient`
  lifecycle guards (send before connect / after dispose throws, idempotent dispose).

**Remaining gap:** the live `StreamAsync` path — the neutral `LlmMessage` → SDK request mapping
(roles, attachments, vision blocks) — has no coverage; it is welded to the vendor SDK call with no
seam to intercept, so mapping regressions ship untested.

## Sample files (`test-samples/`)

Many tests need real files to read. Rather than hand-curated, machine-local folders, the suite
generates a cached dataset on demand.

`TestSampleData` (in `Nexaflow.Tests.Fixtures`) materialises a **git-ignored** dataset at
`<repoRoot>/test-samples/`. It is a *cache, not source*: excluded via `.gitignore`, generated once
from the in-code catalog, and safe to delete (the next test run regenerates anything missing).
Generation is **idempotent** — a file is only (re)written when absent or its content has drifted
from the catalog.

```
test-samples/
  markdown/   one mermaid-* document per supported Mermaid diagram type, plus extensions.md
              (YAML front matter, emphasis extras, abbreviations, alert blocks)
  tabular/    csv/tsv variations: separators (, ; tab, ", "), quoting, headers, single column,
              mixed column types, and one long file for the windowed streaming readers
  text/       short + long plain text; UTF-8 (BOM/no-BOM), UTF-16 LE/BE, UTF-32 LE; LF and CRLF
  code/       source files across the highlighted languages (embedded-language hosts included)
  notebook/   .ipynb documents (markdown + code cells, varied outputs)
  json/       object, array, deeply nested, and a 1,000-item array for seek-by-item windowing
  logs/       short + long timestamped logs (tail-first streaming), plus a Serilog-compact JSON-lines log
  binary/     random / zeros / mixed / PNG-header blobs for the hex viewer
  images/     small raster images for the image viewer
  archive/    zip/tar/7z/… containers (incl. nested) for the Compressed handlers
  model3d/    STL / OBJ / PLY / glTF meshes for the 3D viewer
  audio/      short WAV clips for the audio player
  video/      a minimal .mp4 for the video viewer
```

### Catalog model

```
SampleFile        — one file: Name + bytes + IsText flag.
                    SampleFile.Text(name, content)  → UTF-8, LF-normalised, compared as text
                                                       (CRLF/editor drift never forces a rewrite)
                    SampleFile.Raw(name, bytes)     → byte-exact: BOMs, line endings, binary blobs
ISampleSet        — a family of files owning one sub-directory (SubDirectory + Files).
TestSampleData    — resolves <repoRoot>/test-samples, materialises every registered set on first
                    access, and exposes:
                      Root                       the dataset directory
                      Path(subDir[, name…])      absolute path under the dataset (generates first)
                      Files(subDir)              every path owned by that set
```

Each set is a small class (`MarkdownSamples`, `TabularSamples`, `TextSamples`, `CodeSamples`,
`NotebookSamples`, `JsonSamples`, `LogSamples`, `BinarySamples`, `ImageSamples`, `ArchiveSamples`,
`Model3DSamples`, `AudioSamples`, `VideoSamples`) registered in `TestSampleData.Sets`. Long/large fixtures are built
programmatically **without `Random`** (fixed-seed LCG or deterministic arithmetic) so regeneration is
reproducible and churn-free.

### Adding a sample family

1. Implement `ISampleSet` — pick a `SubDirectory`, return `SampleFile.Text`/`.Raw` entries.
2. Register it in `TestSampleData.Sets`.
3. Consume it from a test via `TestSampleData.Files("yourdir")` / `TestSampleData.Path("yourdir", "f")`.
4. Mark a file made to be unreadable `with { Refused = true }`. The mouse and keyboard sweeps (`SampleSweepJourney`) open every
   sample and fail on one whose viewer opens only to say it cannot show it — on its page, or in an error message — unless it is
   marked, and then they fail unless it was refused.

## Per-file viewer UI tests

Every sample file is opened through the real shell and asserted to load in the expected in-app viewer.
`SampleFileViewerTests` drives that off `ViewerMap.BySet`, so adding a fixture automatically adds its
coverage — no per-file wiring.

It runs as **two** tests, not one per file and not one for the lot: `MarkdownSamples_…` and `OtherSamples_…`.
One app launch per test amortises the whole corpus (a test per file would pay a launch per file). Together the
families take about three and a half minutes, past the two a journey may take, so the heaviest — markdown, a third
of the corpus — is pulled out: no test is a multi-minute block, a failure names which group broke, and a crash in
one group leaves the other's results intact.

A family with its own test must also be listed in `SampleFileViewerTests.OwnTest`, which is what
excludes it from the tail; `Only(...)` refuses to sweep a family missing from that list, so the two
halves can't drift apart and leave a family swept twice.

Each file is opened by navigating the file browser to the sample's folder and taking the default-open
route, then waiting for the viewer's root `AutomationProperties.AutomationId`. Every file's outcome is
accumulated and reported together, so one bad fixture doesn't hide the rest:

### Per-family timings

Each family's elapsed time is written to `TestContext` and appended to the gitignored
`artifacts/journey-timings.csv` (`JourneyTimings`), one row per family per run:

```
timestampUtc,appVersion,scope,unit,items,elapsedMs,msPerItem,failures
```

`appVersion` is the `FileVersion` of the app that was driven, so rows are comparable across
releases — sort by `unit` then `appVersion` to see whether a viewer got slower. Compare on `msPerItem`,
not `elapsedMs`: a family gains fixtures over time, so its total is not comparable with its own past.

**App launch is deliberately outside every row.** The clock starts inside the test body, after the app
is up and the file browser has painted, and dataset generation is forced before the first family — so a
cold disk or a slow first paint lands on nobody's number. What a row measures is navigate-plus-open-plus-close
for that family. Writing the log is best-effort and can never fail a test.

| Sub-dir | Extensions | Opens in viewer (AutomationId) |
|---------|-----------|--------------------------------|
| `markdown` | `.md` | `MarkdownView` |
| `tabular`  | `.csv` `.tsv` | `TabularView` |
| `text`     | `.txt` | `TextView` |
| `json`     | `.json` | `JsonView` |
| `logs`     | `.log` | `LogView` |
| `binary`   | `.bin` `.dat` | `HexView` |
| `images`   | `.png` (+ other raster formats at runtime) | `ImageView` |
| `model3d`  | `.stl` `.obj` `.ply` `.gltf` `.glb` (+ FBX/3MF/… at runtime) | `Model3DView` |
| `audio`    | `.wav` (+ `.mp3` `.flac` `.m4a` `.aac` `.wma` `.ogg` `.opus` at runtime) | `AudioView` |
| `video`    | `.mp4` (+ `.mkv` `.webm` `.mov` `.avi` `.wmv` … at runtime) | `VideoView` |
| `font`     | `.ttf` `.woff` (+ `.otf` `.ttc` at runtime) | `FontView` |

The dataset directory holds more folders than that table lists, on purpose. The `code`, `notebook` and
`archive` sample sets exist for unit/feature tests but route through their feature's own UI tests
(`CodeJourneyTests`, `NotebookJourneyTests`, `CompressedJourneyTests`), not the `SampleFileViewerTests` map
above — so they have no `ViewerMap` row. And `ui/` is not a sample set at all: it is `UiFixtures.Root`,
where the suite that owns each format leaves the material the journeys open. Counting up:
`TestSampleData.Sets` has one entry per family, `ViewerMap.BySet` has a row only for the families whose
files should default-open into a viewer, and the folder count on disk is the sets plus `ui/`.

The default-open route is deterministic because the UI test runs against a fresh `NEXAFLOW_CONFIG_DIR`:
the file-type map (`FileMapManager`) is seeded from the bundled `default-filemap.json`, which maps each
extension above to the owning viewer's experience id. `FileMapManager` stores its map under the active
config root (`ConfigManager.BaseDir`), so a test run is fully isolated from the developer's real map.

When you add a **new viewer**, give its root `UserControl` a stable
`AutomationProperties.AutomationId="…View"`, map its extension(s) to the viewer's experience id in
`default-filemap.json`, and add the `(subDir, "ViewId")` pair to `ViewerMap.BySet`
(`Nexaflow.Tests.Fixtures/ViewerMap.cs`) — the new family joins the `OtherSamples_…` test from there.

## Mutation testing (Stryker.NET)

Every check above asks "does the code do what the test expects?". Mutation testing asks the inverse, which
nothing else here can: **if this line were wrong, would any test notice?** Stryker rewrites one operator,
literal or branch at a time (`>` → `>=`, `&&` → `||`, a string to `""`, a block to empty), reruns the tests
that cover that line, and records whether they went red. A mutant nothing kills is a line the suite is
watching but not actually guarding.

**It is an occasional review tool, run by hand.** Deliberately not wired into `dotnet build`, the
architecture guards, `ci.yml`, or the `NexaflowSetup.slnx` release gate — those are seconds-scale pass/fail
checks and a sweep here is minutes, for an answer that barely moves between one commit and the next. Run it
when you are thinking about a subsystem's test quality: read the survivors, decide, move on.

```powershell
cd tools/mutation
./Run-Mutation.ps1                                    # what the targets are
./Run-Mutation.ps1 -Target initiatives                # a full sweep of one
./Run-Mutation.ps1 -Target all -Since origin/main     # only what this branch changed
./Run-Mutation.ps1 -Cleanup                           # after an interrupted run — see below
```

Stryker itself is pinned in `.config/dotnet-tools.json` (`rollForward: false`); the script restores it.
Reports land in `artifacts/mutation/<target>/reports/` (gitignored) — read the HTML one.

| Target | Mutates | Tested by | Why it is on the list |
|--------|---------|-----------|-----------------------|
| `io-common` | `Nexaflow.IO.Common` | `Tests.IO` | The cleanest 1:1 in the repo, every subject a pure function over bytes or text. Toolkit-free end to end. Start here. |
| `initiatives` | `Services.Initiatives` | `Tests.Initiatives` | `SnaplinkValidator` + `ProductTreeOps` + `ProductStore` + the graph builder — the release gate and the edits behind it. Toolkit-free. |
| `search` | `Nexaflow.Search` | `Tests.Features`, `.Viewers`, `.WindowsOS` | Query syntax and AQS evaluation feeding 27 `ISearchable` surfaces. The heaviest: three feature suites. |

### Where it earns its keep

**Validators and parsers whose failure mode is silence.** Every one of `SnaplinkValidator`'s 32 tests hands
it something broken and checks that it complains, so none of them can detect a change that makes it *stop*
complaining — and it gates the installer build (`nexaflowSetup.wixproj` → `ValidateSnaplinks`). A validator
that quietly fails open looks exactly like a clean tree, and those are the survivors to look for: `&&` → `||` on a
null guard, a dropped `!`, `Concat` → `Except` on a candidate set, `Any` → `All` on a member lookup.

Read survivors against coverage: a mutant that survives in code the tests execute is a finding; one in code no test
executes is a coverage gap first.

### Four things that will bite you

- **Use `--test-runner mtp`.** Every suite sets `EnableMSTestRunner` + `OutputType=Exe`, i.e.
  Microsoft.Testing.Platform. Stryker still defaults to the VSTest runner, which cannot see these tests and
  dies inside `VsTestHelper` with an unrelated `ArgumentNullException` about `path3`. The configs set it; a
  hand-rolled `dotnet stryker` invocation must too. MTP support is marked preview in Stryker 4.16.
- **A shared leaf needs every suite that exercises it.** `Nexaflow.Search` mutated against `Tests.Features`
  alone reports `SearchQueryScorer` as 99 mutants with zero coverage — its tests are in `.WindowsOS`. Check
  `nfi graph node <type-id>` for the real consumer set before adding a target.
- **It leaks processes.** A sweep leaves dozens of MSBuild node-reuse workers and test hosts behind, holding memory
  and file handles. `Run-Mutation.ps1` cleans up after every sweep and `-Cleanup` does it standalone; prefer a machine
  you are not using for `search`, the heaviest target.
- **A run can leave a mutated assembly behind.** If a handle is held at the end Stryker warns
  `Failed to restore output assembly … Mutated assembly is still in place` and the mutant stays in the test
  project's `bin`. The script rebuilds afterwards to undo it; a hand-rolled run must too.

### What is deliberately not mutated

Feature ViewModels and views. Most of their mutable surface is binding glue and property plumbing,
their tests need a pumped UI context, and Stryker's project analysis fails on several `net10.0-windows`
feature projects. Mutation testing here is a tool for
**leaf logic**, not for the shell.

## Where things are

| Concern | File |
|---------|------|
| Sample dataset generator | `Nexaflow.Tests.Fixtures/TestSampleData.cs` |
| Sample catalogs | `Nexaflow.Tests.Fixtures/{Markdown,Tabular,Text,Code,Notebook,Json,Log,Binary,Image,Archive,Model3D,Audio,Video}Samples.cs` |
| UI test base (app launch, isolated config) | `Nexaflow.Tests.UIJourneys/Infrastructure/UITestBase.cs` |
| What a failed journey check keeps (screenshot, automation tree, late look) | `Nexaflow.Tests.UIJourneys/Infrastructure/JourneyEvidence.cs` |
| How the app is found and started for a journey | `Nexaflow.Tests.Fixtures/BuiltOutput.cs` + `AppLaunchRecipe.cs` |
| Journeys and the app in Windows Sandbox | `Nexaflow.Tests.Sandbox/` |
| File-browser UI helpers (navigate, waits) | `Nexaflow.Tests.UIJourneys/Infrastructure/FileSystemUiTestBase.cs` |
| Machine-wide UI gate (semaphore, consent, DPI, foreground) | `Nexaflow.Tests.Fixtures/UiTestGate.cs` |
| Fixtures the journeys open | `Nexaflow.Tests.Fixtures/UiFixtures.cs` + `RequiredFixture.cs` |
| Per-file viewer UI tests | `Nexaflow.Tests.UIJourneys/Features/Fixtures/SampleFileViewerTests.cs` |
| Tabular detection over samples | `Nexaflow.Tests.Features.Viewers/Tabular/SampleFileDetectionTests.cs` |
| Non-tabular fixture smoke (BOM/binary) | `Nexaflow.Tests.Features.Viewers/Fixtures/GeneratedSampleFilesTests.cs` |
| CI test run: failures named, one re-run, flakes recorded | `tools/ci/Invoke-UnitTests.ps1` (repo root) |