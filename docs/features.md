# Building a Feature

A feature is a class library (`Nexaflow.Features.MyFeature`) that references only `Nexaflow.Features.Common` and the shared visuals. The shell never imports your types directly — everything goes through the contracts in `Features.Common`.

> This is the map and the rules. For a working template, read a real sibling feature (pointers below) and the
> target interface's own XML doc-comment — those are authoritative and never drift from the code.

---

## Checklist

| Step | Required | What |
|------|----------|------|
| Create project | yes | `net10.0` class library over `Nexaflow.Visuals.Avalonia.Common`, reference `Features.Common` — `net10.0-windows` only for a feature that is Windows' own, listed in `windows-targets.txt` |
| `IPageRegistration` | yes | Factory that produces a `Page` (expose `static string StaticPageKind`) |
| `IPageViewModel` on your ViewModel | yes | What the page is: `GetContext`, `GetClientTools`, `GetContextObject`, `GetContextGrant`, `Reinitialize` |
| `[ViewFor(typeof(YourViewModel))]` on your view | yes | The view that draws it, with one constructor taking the view-model |
| List it in the app's plugins — `src/Nexaflow.Shell/Nexaflow.Plugins.Deploy.targets` | yes | A `ShippedPlugin` line (`Os="windows"` while it is built for Windows alone), and `<RuntimeIdentifier>$(NexaflowRuntime)</RuntimeIdentifier>` in its csproj, so the feature DLL and all it brings ship beside the app and `FeatureManager` reflection-discovers it at startup — the app never compiles against a feature (`Apps_never_use_a_feature`) |
| Add a default-button entry in `src/Nexaflow.Session/Ribbon/default-ribbon.json` | optional | Puts a button on the default toolbar (loaded by `RibbonLayoutService.LoadDefaults`) |
| `IFeatureConfig` | optional | Persisted settings, free Options panel UI |
| Help page | recommended | `Localization/en/help/<StaticPageKind>.md` in your project — what the page can do, shown by the Help pane beside it; snaplink it as the feature's `docs` concern ([localization.md](localization.md#help-pages)) |
| `IQueryHandler` | optional | Handle AI input bar text |
| `IFileAction` / `IFolderAction` | optional | File browser context actions |
| `IKeyboardHandler` / `IDropTarget` / `IPasteTarget` | optional | Global keyboard shortcuts / what can be dropped, or pasted, on the page |

The wiring steps that would otherwise fail silently are **enforced**: `Nexaflow.Tests.Features/Architecture/FeatureTouchPointTests`
goes red naming any feature directory missing its line in the app's plugin list (`Nexaflow.Plugins.Deploy.targets`) or a test
suite's ProjectReference, and any viewer sample extension missing from `default-filemap.json`; the app's build fails on a listed
project built for another runtime or operating system than its listing says; the layering rules
(no reference to the app, no dispatcher outside a feature's views) are enforced by `ArchitectureRulesTests` in the same folder. Also update
the **product tree** — add the feature's node(s) under `features` in `.product/tree.json` (see the
product-folder skill); the docs deliberately don't keep a feature inventory anywhere else.

---

## Project setup

A `net10.0` class library referencing **only** `Features.Common` (plus the `Nexaflow.Visuals.*` /
`Nexaflow.IO.Common` shared libs when needed), its views `.axaml` over `Nexaflow.Visuals.Avalonia.Common`, marked with that
library's `[ViewFor]`. List it in `src/Nexaflow.Shell/Nexaflow.Plugins.Deploy.targets` and give it
`<RuntimeIdentifier>$(NexaflowRuntime)</RuntimeIdentifier>`, so the DLL ships and `FeatureManager`
reflection-discovers it at startup. It builds for every operating system: what only an OS answers reaches it through an
`IShellServices` or `IO.Common` interface. A feature that is Windows' own — the registry, a USB device — targets
`net10.0-windows`, is listed in `src/Nexaflow.Tests/Nexaflow.Tests.Features.Architecture/Architecture/windows-targets.txt`
(`WindowsTargetRatchetTests`) and in the plugin list with `Os="windows"`, and an app built for another OS never ships it. A
feature that draws nothing — a converter, a codec backend — uses no UI toolkit and
ships the same way. A feature names no Avalonia package of
its own: Avalonia, and its XAML compiler, come through `Nexaflow.Visuals.Avalonia.Common`, at the one `$(AvaloniaVersion)` that
`Directory.Build.props` sets for every Avalonia project. The app never references a feature: each listed project is built for the
app's runtime and its publish list - its assembly, its packages' assemblies and native libraries, its content - is merged beside
the app and published, precompiled, with it. Where two bring the same file the app's own copy wins, then the newest package
version, and a feature needing a newer package than the app ships fails the build naming it. The catalog is the only way the app
reaches one (`Apps_never_use_a_feature`). Convention:
`*TabRegistration.cs` (a few are `*PageRegistration.cs`) at the root, `ViewModels/`, `Views/`. Copy the csproj from a sibling
feature (e.g. `Nexaflow.Features.Text`; for Avalonia views, `Nexaflow.Features.WindowsRegistry`).

---

## Which OS a feature is for

A feature says which operating systems it runs on with .NET's own assembly-level attributes, and the catalog
(`FeatureCatalog`) reads them off the file before anything of it loads (`AssemblyPlatforms`): one for another OS is
passed over, named in the log and in `FeatureCatalog.NotForThisMachine`, and never loaded. Providers are passed over the
same way by `ProviderManager`.

- **Nothing declared** — every OS.
- **A `-windows` target framework** — the SDK writes `[assembly: SupportedOSPlatform("Windows7.0")]` itself, so a
  feature built for Windows declares it by being built so.
- **Any other set** — written in the csproj, one `SupportedOSPlatformAttribute` per OS it runs on (any one will do) and
  one `UnsupportedOSPlatformAttribute` per OS it never runs on:

```xml
<ItemGroup>
  <AssemblyAttribute Include="System.Runtime.Versioning.SupportedOSPlatformAttribute"><_Parameter1>windows</_Parameter1></AssemblyAttribute>
  <AssemblyAttribute Include="System.Runtime.Versioning.SupportedOSPlatformAttribute"><_Parameter1>linux</_Parameter1></AssemblyAttribute>
  <AssemblyAttribute Include="System.Runtime.Versioning.SupportedOSPlatformAttribute"><_Parameter1>macos</_Parameter1></AssemblyAttribute>
</ItemGroup>
```

A platform may carry a version (`windows10.0.19041`): the OS must be at least that one. The cached index records what
each assembly declared and the runtime it was built on, so an index from another OS, or from before an update that
brings a passed-over feature's version within reach, is built again.

A feature that needs what only the OS answers takes the IO.Common interface by its constructor — the host provides
`ISerialPorts` and `IPictureDecoder` — and so runs wherever `Nexaflow.IO.Native` implements it. A feature that exists for
one OS (the Windows file system, a portable device) may reference `Nexaflow.IO.Native` and use that OS's folder directly;
it is named in `NativeCallsRatchetTests.OneOsProjects`, which both architecture rules read.

---

## The entry point — `IPageRegistration`

The one required contract. The session's `FeatureManager` discovers it by reflection (reading
`static StaticPageKind` without instantiating) and builds one instance **per `WorkspaceRuntime`**, injecting:
any `IFeatureConfig` from the **same assembly**, the runtime's `IShellServices`, and its `IAIService` — and an
`ILogger<T>` when its constructor asks for one ([A feature's log](#a-features-log--iloggert)).

- `CreatePageDefinition` must be **cheap and side-effect-free** — the shell builds definitions speculatively
  just to read `Title`/`Icon` (menus, the AI "add context" list) and may discard them. Build the view-model
  **inside the `ViewModelFactory` closure**, which runs lazily on first need. The registration never names a view.
- Advertise `Parameters` so the shell/AI can describe how to open the page; set
  `CanBeContextItem` / `CreatePageDefinitions` for pages (or page variants) offered in those menus.
- Canonical examples: `Nexaflow.Features.Text/TextTabRegistration.cs` (plain single-file viewer);
  `Nexaflow.Features.WindowsFileSystem/FileSystemPageRegistration.cs` (multi-variant + context item).

---

## View & ViewModel — `IPageViewModel` / `[ViewFor]`

The page is its view-model. `IPageViewModel.Reinitialize(pageParams)` is called whenever the shell routes the page a
new param set (including re-clicking the active tab). The view is marked `[ViewFor(typeof(YourViewModel))]`
(`Nexaflow.Visuals.Avalonia.Common.Viewing`), takes the view-model in its one constructor, and is made by the app when the
page is first shown; nothing else refers to it, so no contract a page implements names a UI toolkit. Anything a registration or the
shell needs from the page — navigation, a title change, a page to open — comes from the view-model, never the view.
`IPageViewModel` is also the AI-pipeline contract (`GetContext`, `GetClientTools`,
`GetContextObject`, plus security-scope / readiness defaults — see its XML doc). A page that shows files says which
with `GetContextGrant` — its file, its pictures, the folder it is in — and every assistant tool that takes a path is held
to it ([Architecture.md → What a tool may reach on disk](Architecture.md#what-a-tool-may-reach-on-disk));
`AiSurfaceRulesTests` names a scoped page that does not. Both interfaces have sensible defaults, so a context-only page
overrides almost nothing.

A page's tools also reach files the user has not opened, from a folder open in a tab: the assistant makes the page a file opens
in without a tab and uses its tools there, so a viewer's action names that page (`IFileAction.ViewerPageFor`). A page that
changes its file and holds the changes until saved implements `IEditedPage`, so edits the assistant leaves on such a page are
saved, shown or discarded rather than lost unseen. A page that reads its file only once it is used implements
`ILoadsWhenUsed`, so the assistant can start it with no view to show it; a tool that means what is on screen — shown,
scrolled to, picked or played — says so with `IClientTool.OnScreenOnly`, and is not offered where no view draws the page
([Architecture.md → What a tool may reach on disk](Architecture.md#what-a-tool-may-reach-on-disk)).

A view-model holds what its view needs. A page that is more than that — the file browser's listing, navigation and
actions — keeps the rest in the feature's `Model/` folder, named in no UI toolkit and in no view-model
(`FeatureModelRulesTests`); the view-model wraps it, and the client tools take the model rather than the view-model
([Architecture.md → Feature assemblies](Architecture.md#feature-assemblies)).

---

## AI input bar — `IQueryHandler`

Intercepts the AI input bar before text reaches the LLM. Handlers are **auto-discovered** (the
`FeatureCatalog` index) and built per `WorkspaceRuntime` — there is **no registration step**. Scope is
expressed inside `CanProcess(input, prefixed, pageVm)`: the active page's ViewModel is passed in, so a
page-scoped handler is a type check returning 0 for pages it doesn't own. `Symbol` claims a single-char prefix
(`?` → search the current page, `>` → console / file-browser navigation, `/` → page quick-open, `$` → JSONPath):
`?` has exactly one owner — see `ISearchable` below.
when the user types it, the router strips it, narrows to the owning handler(s), and passes `prefixed: true` — so
a handler can score explicit invocation higher, or interpret the input differently, than the same text typed
bare. Otherwise `CanProcess` returns a 0–1 score and `IAIService.DisambiguateToolSelection` breaks ties via the
LLM. `ProcessAsync` returns null (handled silently) or a string (shown in AI Chat). It also receives `prefixed`,
so a handler whose symbol is part of the payload (JSONPath's `$`) can restore it. Canonical example:
`Nexaflow.Features.WindowsSearch`.

**A symbol is a promise.** When the user types it they have *chosen* this handler, so `CanProcess` must return
a winning score for `prefixed: true` before any of its own heuristics run — the guesswork exists to compete for
bare text, and applying it to a forced invocation silently drops the input to the agent instead. Report the
failure from `ProcessAsync` (which can explain it) rather than declining in `CanProcess` (which cannot).
Two handlers may share a symbol when their page gates are disjoint (`>` is console *or* file browser).

### Searching a page — `ISearchable`

Don't write a query handler for search. Implement `ISearchable` on the page ViewModel and the shell's single
`?` handler routes to it, the AI-bar status dot lights up, and the agent is automatically handed two tools —
no registration, no per-feature handler.

**It is not a filter-the-visible-list contract.** A text tab searches its file and highlights in place; the
file browser searches the folder tree it's showing and hands the results off to be presented elsewhere. Both
are "search here" to the user, both want the same syntax and the same agent tools, so both share the contract
and differ only in `ScoreQuery` and what `SearchAsync` does with `display`.

```csharp
public sealed partial class MyViewModel : ObservableObject, IPageViewModel, ISearchable
{
    public string SearchTargetDescription => "the loaded rows";          // for the agent's tool catalogue

    // No opt-out flag: regex is not optional. A page whose backend has no regex operator widens the query
    // and re-filters the rows — see the rule below.

    public async Task<SearchOutcome> SearchAsync(SearchRequest r, bool display, CancellationToken ct)
    {
        if (r.IsRegex && !r.TryCompileRegex(out var rx, out var err))
            return SearchOutcome.Unsupported($"Invalid regular expression: {err}");
        var hits = Rows.Where(x => r.Matches(x.Name)).Select(x => new SearchHit(x.Id, x.Name)).ToList();
        if (display) ApplyFilter(r);        // drive the page's own search UI; skip entirely when false
        return SearchOutcome.Found(hits);
    }
}
```

- **Regex is a mode, not a handler.** `SearchSyntax` parses `?/pattern/flags` (flags: `c` case-sensitive,
  `i` insensitive) once, centrally, and hands the page a decided `SearchRequest`. An unterminated `?/pat` is
  still a regex; anything whose trailing segment isn't valid flags stays literal, so `?/api/v1/users` searches
  for that path. Use `request.Matches(...)` / `TryCompileRegex(...)` rather than re-deriving the rules.
- **`display: false` must not touch the UI** — no highlight, no filter, no new tab. That's the agent reading
  results privately; `true` is a user search and should present them however this page presents results.
- **Presenting results you don't own** goes through `IShellServices.HandleObject` — raise a
  `FileSearchRequest` and whichever feature owns file search claims it, exactly as the scratchpad hands off a
  clicked URL without knowing the web feature exists. Use that for the `display: true` path. It's void and
  fire-and-forget, so it can't serve `display: false`; a page needing *data* from another feature discovers a
  compute engine instead (`IFileCorpusSearch`, like the archive codecs' `IArchiveEncryptor`). Present via
  `HandleObject`, compute via `DiscoverImplementations` — don't reach for the second when the first will do.
- **Regex is not optional and there is no opt-out flag.** A capability that works on some pages and not
  others is worse than none, so every implementor honours `IsRegex`. A backend whose query language has no
  regex operator translates the pattern into the widest query that still *covers* it and re-filters the rows
  with the real `Regex` — widening only ever over-matches, so the post-filter restores exactness and
  translation quality affects speed, never correctness. `AqsRegexTranslator` is the worked example against
  Windows Search. `SearchableConformanceTests` (in `Nexaflow.Tests.Features.Common/Search`, so every suite can derive from it) enforces this — derive a
  `[TestClass]` from it per implementor and the shared assertions run against your page, including one that
  fails if the "regex" result is indistinguishable from a literal `Contains`.
- **Post-filtering needs the text you matched on**, and a file index returns names, not bodies. So a
  content regex is answered in **two stages**: the index's rows appear immediately, those whose *name*
  matches are already proven (no read needed), and the rest are `SearchHitState.Candidate` — shown with a
  `?` overlay while a background `SearchVerifier` reads each one and flips it to a tick or strikes it
  through. Past `AutoVerifyLimit` (50) the sweep is opt-in: the first 50 run anyway so the list is usable
  and a banner offers the rest, because reading thousands of files off a keystroke is the user's call.
  Content comes from a format-aware `IFileTextExtractor` when a feature provides one (PDF, Word), else the
  file is read as text (encoding sniffed, binaries skipped, size capped) — one policy, `FileContentReader`,
  shared by this sweep and the manual folder scan, so a document is findable by walking a folder the index
  doesn't cover. Verification order matters — detect encoding *before* the NUL binary sniff, or every UTF-16
  file is discarded as binary.
- **A literal term means the word it spells.** `?needle` matches the word "needle", not "needless" — matching
  is boundary-checked at both ends (a quoted phrase the same way, so `?"the lost dog"` won't hit "the lost
  dogma"). Two reasons it isn't a substring: the index's own `CONTAINS` is word-based, so substring matching
  in the post-filter made it disagree with the query that fed it; and the looser match already has a
  spelling — `?needle*` — whereas whole-word had none. Filename clauses use `CONTAINS(System.FileName, …)`
  rather than `LIKE '%…%'` for the same reason.
- **A glob restricts the file set; quoting asks for it in the text.** `?*.txt` is name-scoped, which is what
  makes it worth typing — a folder scan skips a non-matching file without opening it. `?"*.txt"` is a literal
  term and is matched against the contents like any other text. Keeping the two apart is why `NameOnly`
  exists, and why `NameRulesItOut` can reject a row before anything reads it.
- **Bare input.** An explicit `?` always wins. Un-prefixed text is scored by `ScoreQuery` (default 0.5) after
  a shared prose filter drops anything over 4 terms to the agent. Scoring runs per keystroke, so it must be
  cheap — never speculatively run the search to see whether it matches.
- **Agent tools** (added automatically by `AIService`): `search_page` reads matches without changing the view;
  `show_search_results` narrows the view to ids from that read, so the agent can search broadly, filter by
  meaning, then show only what survived. `ShowResultsAsync` returns false when a page can't render a subset.

Worked example of the awkward case: `FileSystemViewModel` is `ISearchable` even though it displays none of
the results itself. `ScoreQuery` uses the shared `SearchQueryScorer` (globs and property filters beat prose,
a bare absolute path is damped so `>` navigation still wins it), `display: true` hands off a
`FileSearchRequest`, and `display: false` runs the discovered `IFileCorpusSearch` so the agent can answer
"find the office documents mentioning george" from a browser tab.

The terminal also shows the richer chat-bar hooks — `IChatKeyHandler` (history/Tab-completion),
`IChatInputPreview` (echo a `>` command), `IChatDropHandler` (dropped file → quoted path); see the interface
reference.

---

## Calling the shell — `IShellServices`

The active runtime's handle (injected into registrations and file actions): `OpenTab` / `CloseTab` /
`FindTab`, notifications + prompts, `QueueBackgroundTask`, `StartWorkspaceJob`, `OfferModels`, `WatchFile`, `WatchFolder`, `RunOnUiAsync`,
`DiscoverImplementations<T>`. To change a tab's own title/breadcrumbs/params, mutate the observable `Page`
directly. The full, documented surface is in `Services/IShellServices.cs`.

- **`OpenTab` param-matching:** the shell reuses an existing tab whose `PageKind` matches and whose
  `PageParams` are compatible (all requested keys match) — calling `Reinitialize` on it — else creates one. So
  keep `Page.PageParams` in sync with the tab's current state.
- **Viewer breadcrumbs:** a file/media viewer must **not** hand-roll its trail. Call
  `page.SetFileBreadcrumbs(path, title)` (→ `D:\temp › report.csv`) or
  `page.SetMultiFileBreadcrumbs(paths, summary)` (→ `D:\temp › 6 images`; the parent crumb shows only when all
    paths share a folder). Both clear-then-rebuild, so they're safe to re-call from `Reinitialize`. The parent
    crumb opens a file-explorer tab at that folder. See `FileBreadcrumbs.cs`.
  - **Viewer titles:** name the file as the runtime's file system shows it, `vfs.GetDisplayName(path)` — never
    `Path.GetFileName`, which gives a location's file by its encoded segment (`at 12%3A30.txt`).
  - **How a crumb reads:** a crumb says what it stands for in `BreadcrumbSegment.Content` (`PlaceContent` for a folder or
    file, with how the page named it), and the bar draws it through the runtime's `IBreadcrumbDisplayFilter`s, stacked by
    `Order`, then shortens it to fit. A feature that knows how some content should read — its own places, its own kind of
    crumb — ships a filter for it, discovered and built per runtime like the AI-bar handlers; it restates only what it
    knows and leaves the rest.

---

## Persisted settings — `IFeatureConfig`

A plain POCO; `FeatureManager` discovers it, loads it from `%AppData%\Smile\nexaflow\{ConfigName}\`, and injects
it into your registration's constructor. The Options panel renders a property grid for free from these
attributes (all in `ConfigAttributes.cs`). Its words are string-table keys, so they translate
([localization.md](localization.md#options)): `FriendlyName => Str.Get("<Area>.Config.<Section>")` is the section title.

| Attribute | Effect |
|-----------|--------|
| `[ConfigDisplayName("<Area>.Config.<Section>.<Property>")]` | Row label in the Options grid — a key, and required on every row; on an enum's fields, what each value reads as |
| `[FolderPath]` / `[FilePath(".ext"…)]` | TextBox + browse button + existence validation |
| `[ListSource(type, method)]` | ComboBox from a static method: `IEnumerable<string>` for data, `IEnumerable<ConfigListOption>` for words (stored value + translated display) |
| `[DisabledIfSet]` / `[DisabledIfNotSet]` | Grey out an editor based on a sibling property's value |
| `[ViewFor(typeof(TheConfig))]` on a control | Replace the section with that `UserControl`, made through its constructor taking the config (+ `ICustomConfigApply` to save) |

Configs are **global** by default; add `[WorkspaceScopedConfig]` for a per-workspace one, `[MandatorySetup]` to
add it to the first-run wizard. Implement `IConfigMigration` to fix shape changes across a version bump.

---

## File browser actions — `IFileAction` / `IFolderAction` / `IFileCreateAction` / `IFileCreateWithOptions`

Context actions discovered by `FileSystemFeatureRegistry` (in `Nexaflow.Features.WindowsFileSystem`, **not**
`FeatureManager`) across every feature. The registry names every one from the discovery index (`IDiscoveredTypes`) without
loading its feature, and builds one when it is first needed: a selection builds the file actions its files' experiences take, a
folder selection the folder actions, the New picker the kinds of new item, and what is left — the folder viewlets and This PC's
rows among it — loads off the UI thread once the page has drawn (`FileSystemFeatureRegistry.Arrived`). So the first File System
page loads no other feature. Viewer-opener actions live in the owning feature; system actions
(copy/rename…) live in the WindowsFileSystem feature. The constructor receives `IShellServices` by injection, and the runtime's
`IVirtualFileSystem` when it asks for one. `PerformActionAsync` and `CreateItemAsync` are awaitable: an action that
touches files does so through that file system, so it works on a mount, in an archive and on a location alike, and
one that only opens a tab answers at once.

- `IFileAction` is matched to a file by hierarchical `ExperienceId` (e.g. `/binary/installer`) via
  `FileMapManager`; parent ids satisfy child experiences, and the user maps experiences→file-types in Options.
  Its static `StaticExperienceId` is what the index records and a selection finds the action by before loading it, so it
  must say the same as `ExperienceId` (`FeatureCatalogTests` checks every action).
  Implement `ICacheable` unless the action's identity depends on constructor args (then provide
  `GetReinitParams` + a static `Rehydrate`).
- `IFolderAction` is matched **structurally** (folder-name / contained-file / contained-folder globs, with an
  optional match-percentage), not by experience id.
- Canonical examples: `Nexaflow.Features.Images/FileActions/` — `ShowImageAction` (file),
  `ImageFolderAction` (folder).
- **Double-click ("default") action** is resolved by `DefaultFileOpener`: the highest match-specificity
  internal action, else the Windows shell `open` verb (internal beats shell at the same specificity).
  A user can override this per extension in **Options → Default Actions** (internal viewer / external app /
  Windows verb), stored in `DefaultActionsConfig` and consulted first via `DefaultActionRegistry`.
- **External "Open with" apps** are user-defined launch buttons (`ExternalAppsConfig` / `ExternalAppRegistry`,
  edited in Options → External Apps). Windows-registered handlers surface as live `ShellVerbAction`s while the
  "Show Windows-registered handlers" toggle is on; turning it off can import them (deduped by exe) into the
  External Apps list. There is no HKCR file-map scan — internal viewers match by PerceivedType/ContentType
  live via `ShellTypeResolver`.

---

## Typed AI context — `IContext`

Return a strongly-typed `IContext` from `IPageViewModel.GetContextObject()` when query handlers need structured
data beyond the `GetContext()` string. Handlers gate on it with a type check — see `FileSystemContext` (in
`IContext.cs`), consumed by the Windows Search query handler to pick the search root/scope.

---

## Keyboard, drag-drop and paste — `IKeyboardHandler` / `IDropTarget` / `IPasteTarget`

Implement any of them on the `UserControl` or the ViewModel. None names a UI toolkit (`Nexaflow.Interaction`).

- **Keys:** the shell calls `CanProcessKey` before acting, on the **active** page only, with a `ConsoleKey` and
  `KeyModifiers`.
- **Drops:** the window's router finds the target under the pointer, so never set `AllowDrop` or handle a drag event
    for one. Name the kinds taken in `AcceptedKinds` and answer `OfferDrop` without side effects; `AcceptDropAsync` is
    handed what the drag carried, already taken, so it may await. An area of a view is given a target with
    `DropSurface.Target`. The rules: [Architecture.md → `IDropTarget`](Architecture.md#idroptarget--drag-and-drop).
    Canonical examples: `CompressedViewModel.Dropping.cs` (a whole page, from its ViewModel), `PostItControl` (one control).
  - **Pastes:** never handle Ctrl+V or read the clipboard for one. Name the kinds taken in `PasteKinds`, and `PasteAsync` is
    handed what the clipboard held of them — share one way of taking content with your drop. Copy through
    `IShellServices.Clipboard` (`WriteAsync`) from a view-model, or `ClipboardRouter.Write` from a control with none. The
      rules: [Architecture.md → `IPasteTarget`](Architecture.md#ipastetarget-and-the-clipboard--copy-and-paste). Canonical
      examples: `FileSystemViewModel` (a page), `ScratchpadView` (a view sharing its drop's notes).
    - **Text:** a page's `NexaTextSurface`s copy and paste only if the page answers them — `NexaTextSurface.AddCopyingHandler`
      (and, where the text is written in, `AddPastingHandler`) on the view, placing and reading with IO.Documents'
      `ContentClipboard`. Canonical examples: `WritingView` (both), `HelpView` (copy only), `PostItControl` (a paste that keeps
      pictures).

---

## AI client tools — `IClientTool`

Tools a page exposes to the agent via `IPageViewModel.GetClientTools()`. Use `DelegateClientTool` for
one-liners, or derive from `ClientToolBase` for richer ones (abstract `Name`/`Description`; defaults:
no parameters, `SafeOperation`, non-parallelizable — override what differs). `ToolSafety.SafeOperation` tools auto-run
(even ones that mutate visible or not-yet-committed state); `ToolSafety.RequiresApproval` ones are
approved via `IToolApprovalCoordinator` before running, and each `ToolResult` is fed back to the model. Return
an error `ToolResult` (don't throw) for an expected failure. A tool whose result needs a model to take it in declares
it in `Needs` — a picture needs `AiAbility.ImageRecognition`, a recording `AiAbility.SpeechIn` — and is left out where
nothing serves it. Canonical example: `Nexaflow.Features.Video/ClientTools/VideoCaptureFrameTool.cs`.

A control that needs an ability — a button that asks a model something — binds a gate from `IAIService.Gate(…)` with
`vcc:AiAbilityGating.Gate="{Binding …}"`: it is disabled, saying where to assign a model, while the workspace has none,
and its first press offers a download its model waits on (`IAiAbilityGate.MakeReadyAsync`). Dispose the gate with the page.

---

## Tab parameters convention

Params are `Dictionary<string, string>` — keys lowercase, values strings. `Page.PageParams` should always
reflect the tab's current state (set it after in-tab navigation so `FindTab` and breadcrumb restore work).

| Feature | Params |
|---------|--------|
| Search | `query`, `root` |
| Writing | `path`, `format` (optional — a format's id, `markdown` \| `rtf` \| `docx` \| `plain`; else the first format whose extensions take the file's, else plain text), `heading` (optional — titles to land at), `place` (optional — a saved place in the document), `draft` (optional — the folder a draft's Save as starts in) |
| Code | `path`, `ast` (optional — member to jump to) |
| Notebook / Model3D / Svg / Compressed | `path` |
| Email | `path` (a `.eml` or `.msg` file) |
| Dicom | `path` (a `DICOMDIR`, a folder of instances, or one `.dcm`) or `paths` (pipe-separated selection) |
| Hdf5 | `path` (an `.h5`, `.hdf5` or `.he5` file, on disk or inside an archive; a path continuing into the file also selects that object), `node` (optional — the object to select, e.g. `/group/dataset`; location, not identity: an open re-points the tab) |
| Images | `paths` (pipe-separated), `view` (`carousel` \| `album` \| `explore` \| `collage`), `scope` (`folder` = whole-folder view) |
| Artist | `path` (one picture; none = the start screen), `tool` (`reshape` \| `adjust` \| `retouch` \| `select` \| `markup` \| `resize` \| `paint` \| `move`), `draft` (the folder a draft's Save as starts in) |
| Audio | `paths` (pipe-separated queue), `index`, `autoplay`, `scope` (`folder` = whole-folder queue) |
| Font | `paths` (pipe-separated font files; omit for the standalone "System Fonts" compare mode) |
| ProductManager | `path` (folder holding/initialising `.product/`) |
| Projects | *(none)* |
| UsbProbe | `location` (optional — a USB location path: `3` a bus, `3-10.2` a device by port path, `3-10.2/config1/if0.0` an interface inside it; a device name or VID:PID opens the first match. Location, not identity: a window keeps one USB tab and an open re-points it) |
| UsbDevice | `device` (a device's port path such as `3-10.2`, anything inside it, or a name or VID:PID — one tab per device, which follows the device by instance id when it is replugged into another port) |
| Serial | `port` (optional — a COM port such as `COM5`; one tab per port, omitted for a tab that picks one. Opening the tab never opens the port) |
| Solver | *(none)* — the page is a fresh surface every time, which is why pinning the tab does not pin the definition or the results |
| ProjectDetail | `folder` |
| VirtualDisk | `path` (a disk image — vhd/vhdx/vdi/vmdk/dmg/img/iso — opened via "As Disk") |
| Executable | `path` (a Portable Executable — exe/dll/sys — opened via "As Executable") |
| Hex | `path`, `offset` (optional, decimal or `0x` hex), `length` (optional — bytes to select) |
| Pdf | `path`, `page` (optional, 1-based — opens at, or jumps to, that page) |
| WslShell | `path` (required — a folder of a WSL distro as the file system names it, `::wsl-<distro>\…`; the distro's own shell starts there) |
| Help | `topic` (optional — the page kind whose help to show; omit for the list of every help page), `query` (optional — searched as it opens). Both are location, not identity: a window keeps one Help tab and an open re-points it |

---

## A feature's own services — `[FeatureService]`

What a feature's registrations, handlers and actions share within one runtime — two page kinds working on the same
files, say — is a class of the feature's own marked `[FeatureService]`, taken by constructor like `IShellServices`. The
feature DI builds one per `WorkspaceRuntime`, with the same injection its consumers get (a service may take the shell,
the AI, the runtime's file system, configs, tools or another feature service), and drops it with the instances that
captured the runtime's services — when the runtime ends, after its tabs have gone — disposing it
when it is `IDisposable`. The Images tabs share `ImageEditingServices` this way, so a photo open in two of them has one
recipe store writing its sidecar; and the file browser's tabs, object handler and ribbon pins share one
`FileSystemFeatureRegistry`, `FileOperationQueue` and `FileCompanions`, so a copy started in one tab shows in every
other. A class that is not marked is not supplied: the DI builds only what a feature asks it to.

---

## What one feature serves the others — `[ServedByAFeature]`

A contract in Features.Common marked `[ServedByAFeature]` is served by whichever one feature ships an implementation of it:
the feature DI builds that one per `WorkspaceRuntime` and hands it to any feature's constructor that asks for the
contract — null where no feature ships one, so the asker takes it as optional, and refused where two do. `IPageTexts`
is one: the Conversion feature serves the text of pictured pages, and the PDF and image viewers hand it to their
assistants without referencing that feature.

## A feature's plug-ins — `[Subfeature]`

Where a feature has several backends of one kind — Network's discovery layers, USB Probe's tools, the Writing page's formats —
each is a **sub-feature**: a class in an assembly of its own (`Nexaflow.Features.<Host>.<Name>`) that implements a contract the
host defines and is marked `[Subfeature("<host>", "<id>")]` (`Nexaflow.Plugins.Contracts`), with a `DisplayName`, an `Order`
and a `Description` written for the reader and the assistant alike. The host never names one. `FeatureCatalog` reads the
attribute in its scan without building the type, and the host asks for its plug-ins as `IReadOnlyList<ISubfeatureHandle<T>>` in
its constructor: listed and ordered while their assemblies are still unloaded, each built through the feature DI the first time
its `Value` is read.

- **Where the contract lives.** No feature references another — a plug-in its host included — so the contract sits in a leaf
  both reference: `Nexaflow.IO.Network` for Network's probes, `Nexaflow.IO.Documents` for Writing's `IWritingFormat`.
- **Shipping one.** The app lists the plug-in's project beside its host's (`Nexaflow.Plugins.Deploy.targets`), and the test
  suite of its subject references it. Its `Localization/` folder is packed into the language packs as any project's is.
- **Its id is stable.** It keys the reader's choice to turn a plug-in off, anything kept for it, and whatever the host names it
  by — a Writing tab's `format` parameter is a format's id.
- **Guarded** by the host's plug-in rules (`NetworkPluginRulesTests`, `WritingPluginRulesTests`): every plug-in assembly
  declares one, its ids are its own, and each describes itself.

The Writing page is the worked example. One page kind, `Writing`, opens, holds, watches and saves a document, and asks its
format only what differs between formats: the language it is written in and read by, its views, whether it has an outline, the
units the assistant reads and edits it in (`UnitsOf`), and what Save as offers; its footer says what the parser of its language counts
(`SourceParser.Stats`). Markdown
(`Nexaflow.Features.Writing.Markdown`), rich text (`Nexaflow.Features.Writing.Rtf`), OpenDocument text (`Nexaflow.Features.Writing.Odt`) and Word
documents (`Nexaflow.Features.Writing.Docx`) are its sub-features; plain text is
built in, for a text file opened **As Writing**. Each format is toolkit-free — it says what a document is, and the page draws it.

## Converting content — `IContentConversion`

What one kind of content converts into is a feature's registration: an `IContentConversion` names the content record it
takes (`From`, a `ConvertibleContent` such as `PagePictures`), what it makes (`To`), its title, whether this machine can
run it, and the models it runs on. A page asks for `IContentConversions` and lists `For` the kind of content it offers —
building them only then, so a converting feature loads once something offers it content. Before converting, the page
makes sure the models are here — `IShellServices.OfferModels` gives an `IModelsOffer` to show and fetch — and then hands
`Convert`'s job to `IShellServices.StartWorkspaceJob`; from there the conversion is the workspace's. Content that holds
something open while it is read — a document its tab may close first — passes it as `Holding`, which the job lets go of
when it ends. A new conversion — Markdown into a Word document, say — is a class implementing the contract in a feature,
its file format in `Nexaflow.IO.Documents` (`IDocumentWriter`); the pages that offer that content need no change.

## A feature's log — `ILogger<T>`

A constructor the feature DI builds — a registration, a handler, a `[FeatureService]` — may ask for an `ILogger<T>`
(Microsoft.Extensions.Logging), `T` usually the class itself; the feature's project then references the
`Microsoft.Extensions.Logging.Abstractions` package and nothing more of the logging stack. It is a logger in the app's
logs (`ShellLogging`, [Architecture.md](Architecture.md)), so each entry reaches every destination, which keeps it by its
level: `Error` and above is a fault the crash log keeps, and a UI journey fails on any; a `Warning` carrying an exception
is something tried and carried on without, written to the session's log as `FAILED {message}: {exception}` — so the
message names what was tried, `log.LogWarning(ex, "reading {File}", path)`; `Information` is a step of the session's
account, kept while safety logging is on. The actions and viewlets `FileSystemFeatureRegistry` builds are not given one.

---

## AI capabilities — `IAIService`

Injected like `IShellServices` (the active workspace's instance). Use it from query handlers and tool code:
`DisambiguateToolSelection` (LLM picks a handler), `RunAgentAsync` (the agent loop), `RunAnalysisAsync` (a
one-shot completion), plus conversation load/save and artifacts. The full, documented surface is in
`IAIService.cs`.

---

## Interface reference — `Features.Common`

Every contract a feature implements or consumes, grouped by concern. All live under
`src/Nexaflow.Features/Nexaflow.Features.Common/` (sub-folder noted per group). Each interface's own XML
doc-comment is the authoritative, fuller description. Most are discovered by reflection and built per
`Workspace` — **except** file/folder actions, which `FileSystemFeatureRegistry` discovers (not `FeatureManager`).

### Pages & tabs
| Interface | What it's for |
|---|---|
| `IPageRegistration` | Advertises one page kind; the cheap `CreatePageDefinition` factory the shell discovers by reflection. |
| `IPageViewModel` | What a page is, on its view-model: context string, client tools, typed context, security scope, `Reinitialize`. |
| `IFilePageSource` | A page whose files the assistant works on through their own pages: which page shows a file, within its grant. |
| `IEditedPage` | A page that holds changes to its file until saved: whether it does, and saving them. |
| `ILoadsWhenUsed` | A page that reads what it shows only once used: the read its view, or the assistant, starts. |
| `PlaceholderViewModel` | A page that only says why it is empty. |
| `IContext` (+ `FileSystemContext`) | Marker for a strongly-typed context object a page offers to query handlers. |
| `IContextItemReceiver` | A page VM that can receive another open page as a live context item (the conversation page). |
| `IAirspaceContent` | A page hosting a native HWND child (e.g. WebView2) that must hide itself while a modal overlay covers it. |

### AI pipeline
| Interface | What it's for |
|---|---|
| `IAIService` | Per-workspace AI service: the agent loop, conversation store, handler scoring, analysis. Injected like `IShellServices`. |
| `IClientTool` | A locally-executed tool a page/shell exposes to the agent (use `DelegateClientTool` for one-liners). |
| `IAIResponseHandler` | The sink the agent loop drives for all response UI (progress, approval, final). Default = shell overlay; a VM can implement it to render inline. |

| `IQueryHandler` | Intercepts AI-input-bar text before the LLM (`Symbol` prefix / `CanProcess` score). Global or page-scoped. |

### AI input bar — key / preview / drop handlers (`Services/`)
| Interface | What it's for |
|---|---|
| `IChatKeyHandler` | Active page claims key presses in the AI bar (e.g. terminal history, Tab completion). |
| `IChatInputPreview` | Active page mirrors what's being typed (e.g. terminal echoing a `>` command at a faux prompt). |
| `IChatDropHandler` | Turns something dropped on the AI bar into inserted text (a dragged file → its quoted path). |

### Shell services & lifecycle (`Services/`)
| Interface | What it's for |
|---|---|
| `IShellServices` | The active workspace's shell handle: open/close/find tabs, notifications, prompts, `WatchFile`, `WatchFolder`, `RunOnUiAsync`, `GetDependencyStatus`. |
| `FolderChange` | What `IShellServices.WatchFolder` reports: the entries the shell named, or `Whole` when it said the folder itself changed; `Touches(path)` answers for either. |
| `IFileWatch` | Handle from `IShellServices.WatchFile`; `Enabled = false` holds + coalesces callbacks, dispose to unwatch. |
| `IBackgroundTask` | Self-contained background work handed to `IShellServices.QueueBackgroundTask` (runs off the UI thread). |
| `IWorkspaceJob` | Work a page hands to its workspace with `IShellServices.StartWorkspaceJob`: from then on the workspace's, listed in the AI bar's background-tasks pill wherever the user goes, saying what it does (`IJobRun.Tell`) and stopped there. A page makes sure what the job needs — a model downloaded — before it hands it over. |
| `IPausableJob` / `IPauseViewableJob` | A job that can pause: paused, its work under way is let go (`IJobRun.Pausing`) and it waits (`IJobRun.WhileRunningAsync`), then is resumed or deleted from the pill. One that is also viewable opens its work so far while paused (`OpenSoFar`). A job that cannot pause shows nothing of its work until it ends. |
| `IShellAware` | A custom config-editor control that needs the shell handed to it (for the themed file/folder pickers). |
| `IGenericObjectHandler` | "Do the default thing with this object" (open a path / URL, a `FileByteRange`, a `FileViewRequest`, a `DraftFile`). |
| `IKeyboardHandler` | Claims global keyboard shortcuts; queried against the active page before the key is consumed. |
| `IDropTarget` (`Nexaflow.Interaction`) | Takes drops on a page, a control or an area; found under the pointer by the window's `DropRouter`. |
| `IPasteTarget` (`Nexaflow.Interaction`) | Takes pastes on a page or a control; found from the focus by the window's `ClipboardRouter`. |

### File & folder actions (`FileActions/`) — discovered by `FileSystemFeatureRegistry`
| Interface | What it's for |
|---|---|
| `IFileAction` | Context action on file(s); matched by hierarchical `ExperienceId` via `FileMapManager`. A viewer's names the page it opens (`ViewerPageFor`). |
| `IFolderAction` | Context action on folder(s); matched **structurally** (name / contents globs), not by experience id. |
| `IFileCreateAction` | A "new file/folder of type X" action for the current folder, made from its name alone. |
| `IFileCreateWithOptions` | A kind of new item that asks for more than a name first — Gen Image, Gen Video. Offered while `IsOffered`; chosen, `OpenOptions` gives the `IFileCreateOptions` the picker shows beneath the kinds, and Create waits on their `CanCreate` and makes the item through them. Both share `IFileCreateEntry`, what the picker shows. |
| `ICacheable` | Marker: the action has exactly one instance per `WorkspaceRuntime`, so it's cached + auto-listed. Non-cacheable actions are rehydrated instead. |

**An action's icon is named, never drawn by the action.** `IFileAction`, `IFolderAction` and `IFileCreateEntry` give
`Icon` as an `IconRef` — an emoji or a Fluent icon (`Nexaflow.Icons`) — and may give `IconResource`, a `ShellIconRef`:
a picture in a Windows file's resources, named as a registry `DefaultIcon` value names it
(`%SystemRoot%\System32\shell32.dll,-4`, a negative number being a resource id). Neither names a UI toolkit, so the
contracts stay free of one. A view draws both with `ResourceIcon` (`Visuals.Avalonia.Icons`): the glyph at once, then the picture once
`ShellResourceIcons` has drawn it on its background thread — once per file, index and size, kept for good — at the
glyph's size, so its arrival never moves the layout. A ribbon button pinned from an action keeps the picture for as
long as the user keeps the icon it was pinned with.

### File systems (`FileSystems/`, `ThisPc/`) — [file-systems.md](file-systems.md)
| Interface | What it's for |
|---|---|
| `IFileSystemProvider` | What a kind of place means — the paths it owns, whether Windows reaches them, how they read, what a hand-over and a copy to or from them take — found in the feature catalog by the runtime's `IFileSystems`. |
| `IFileSystems` | The runtime's router (`IShellServices.FileSystems`): the provider owning a path, a file pane over every place or this computer's only, a place of rows a host gathers. |
| `IFilePlaces` | The runtime's file system read as places, which a provider lists with, adding only its own columns and meanings. |
| `IFileOpener` | `[ServedByAFeature]`, served by WindowsFileSystem: opens a file as a pane's double-click does — an archive browsed into, anything else as the file map says — for every provider. |
| `IThisPcItemProvider` | Rows a feature adds to This PC — a cloud folder, a location, a phone. |

### Folder viewlets (`Viewlets/`)
| Interface | What it's for |
|---|---|
| `IFolderViewlet` | Shown above the file list when the open folder matches (Git status, .NET build): `CreateViewModel` returns its view-model, drawn by the view marked `[ViewFor]` it, which may also be its `IViewletAiSurface` / `IViewletQuiescible`. |
| `IViewletController` | Host handle passed to a viewlet's `CreateViewModel` — read/set its display mode. |
| `IViewletAiSurface` | Optional: a viewlet's view-model feeding folder-specific context + tools into the host page's AI surface. |

### Ribbon pinning (`Ribbon/`)
| Interface | What it's for |
|---|---|
| `IRibbonPinHandler` | Turns a dragged foreign payload (a file action, a dropped URL) into a ribbon button (format-matched). |
| `ITabPinHandler` | Snapshots a dragged tab into a ribbon button that re-opens its exact state (matched by tab page kind). |
| `IRibbonItemExecutor` | Runs a ribbon button whose click does something other than open a tab (e.g. a pinned file action). |
| `IRibbonExecutionContext` | Shell context handed to an executor/pin-handler at click time: selection, error/confirm, self-remove. |
| `ISelectionProvider` | A page view exposing its current file/path selection so the shell can read it without the concrete type. |

### Config (`ConfigAttributes.cs`, `IFeatureConfig.cs`, `IConfigMigration.cs`)
| Interface | What it's for |
|---|---|
| `IFeatureConfig` | Marks a POCO as a config section (global by default; `[WorkspaceScopedConfig]` makes it per-workspace). |
| `IConfigMigration` | Opt-in hook to fix up shape changes when a config is migrated forward across an assembly-version bump. |
| `ICustomConfigApply` | A custom Options control participating in the Save flow (`Apply()`). |
| `IConfigChangeTracker` | A custom Options control reporting whether it has unsaved changes. Every control that implements `ICustomConfigApply` implements it too — one that applies without it would count as always changed, so closing Options would always ask to save. |
| `IConfigValidation` | A custom Options control reporting whether its state is valid (blocks Save while any section is invalid). |

### Theming
| Interface | What it's for |
|---|---|
| `IThemeContribution` | A feature ships fallback theme resources (region tokens / `Scene.*` templates) without the shell referencing it. |
| `IFeatureStartup` | A feature sets itself up for the session once, as its assembly activates — after its global configs are registered, before anything of it is built for a workspace: a registry read from the machine, a store under the app's data folder (`FeatureStartupContext`). It may run on the background warm-up thread, so it never touches the UI. |

### Text size & zoom

**A surface that shows a document never hard-codes a point size.** The shell has a *Text size* setting
(Options → Shell), and the size a viewer renders at is that setting times the tab's own zoom. Both live in
`Nexaflow.Visuals.Avalonia.Common.Theming`:

| Type | What it's for |
|---|---|
| `TextTypography` | The shell setting: `BaseFontSize`, plus `AddChangeListener` for code that has to react. The app pushes the value in at startup and on Options → Apply; nothing else writes it. |
| `TextZoom` | One tab's zoom — `Percent`, `Presets`, the zoom in/out/reset commands, and `TryWheel` for the Ctrl+wheel gesture. `FontSize` is the number to bind: it already folds the shell setting in, and re-raises when *either* input moves. |
| `ZoomChip` (`Visuals.Avalonia.Common.Controls`) | The chrome: the percentage and its preset popup. Set `PagePrefix` to the page's automation prefix and the ids compose as `{Prefix}_ZoomLabel` / `{Prefix}_Zoom{percent}`. |

So a viewer holds a `TextZoom` on its ViewModel, binds `Zoom.FontSize` onto whatever draws text, drops a
`ZoomChip` in its toolbar or status bar, and wires the five Ctrl key bindings plus `PreviewMouseWheel`. Nothing
needs disposing — `TextTypography` holds its listeners weakly, so a closed tab's zoom is simply collected.

A surface with a typographic ladder of its own expresses it as **ratios of the body size**, never as absolute
points — every size `MarkdownBuilder` sets is a multiple of the style's `TextSize`, which is why a markdown document
scales without flattening. Markdown gets this for free: `MarkdownSurface.BaseFontSize` left unset is the live shell
setting, so every markdown surface in the app honours Options with no wiring, and only a host that adds zoom has to
set it.

**A list of files draws each row's icon with `FileIcon`** (`Nexaflow.Visuals.Avalonia.Icons`), never a hand-picked glyph per
extension. Bind `Path` and `IsFolder` (and `Stamp` to the row's last-write time where it has one); a row inside an
archive or a disk image sets `NameOnly`, so it is drawn from its extension and the disk is never touched. The row shows
its `Fallback` glyph until the shell's icon is in hand. Behind it, `ShellFileIcons` draws each kind of file once and
each file that draws its own icon (a program, a shortcut, a customised folder) by its path, on one background thread
that waits for a scroll to settle and draws the rows on screen first — so a virtualised list asks only for what is in
view, and a recycled row is never handed its old path's icon. A Type column takes its text from
`NativeBinding.FileTypes.NameFor`, the OS's own name for the kind ("Text Document"), safe to call from a background
enumerator. `ShellFileIcons`, `ShellResourceIcons` and the type names name no UI toolkit and no OS (`IO.Common`'s Shell
namespace; what draws and names them is `Nexaflow.IO.Native`'s): an icon
arrives as a `ShellIconPixels`, posted to the asking thread through its `IAnswerThread` — both `Nexaflow.Icons`', with
the `FileIconQuery` a row asks with — and `FileIcon` and `ResourceIcon` turn each buffer into a bitmap once with
`ShellIconBitmaps`.


**A file list in a cloud-synced folder shows sync status with `CloudStatusIcon`** (`Nexaflow.Visuals.Avalonia.Icons`), beside
`FileIcon`. Read the folder
through the file system (`VirtualFileSystem`), whose `IDirectoryLister` (`IO.Common.Listing`) is the OS's, not with
`DirectoryInfo`: on Windows it keeps each entry's reparse tag, so every
`ListedEntry` already carries its `CloudState` — online only, available, always kept, sync pending — with no call per
file. Bind that as `Listed`, the path as `Path`, and a revision the list moves on when the shell says the file changed
as `Revision`. The provider's own word (errors, transfers, excluded, sharing) costs a property read per file, so the
control asks for it only for rows on screen, through the same queue the icons use, and shows the listing's state until it
arrives. `CloudPlaceholders.IsInSyncRoot` says whether a folder needs the column at all. Keep the list current with
`IShellServices.WatchFolder` while the view is loaded: it hears sync providers' notifications as well as file changes,
which a `FileSystemWatcher` does not.


### External components (`Dependencies/`)
| Interface | What it's for |
|---|---|
| `IExternalDependency` | A feature declares a third-party runtime/tool it needs present on the machine (Edge WebView2, libvlc, the `dotnet` CLI). Discovered by reflection like `IThemeContribution`; the session probes each off the UI thread and lists them in **Options → About → System components**. |

Two features may declare the **same** `Id` — one runtime that several features need. The registry keys
on the id and merges them into one row naming both, and `Required` beats `Optional` whichever is seen first.
Keep the wording identical across co-declarations; `ExternalDependencyRulesTests` fails the build if it drifts,
if a declaration has no parameterless constructor, or if a probe throws.

A feature can also **pre-flight** before using the component:

```csharp
if (shell.GetDependencyStatus(WebView2Dependency.DependencyId).State == ExternalDependencyState.Missing)
    { ShowRuntimeMissing(); return; }
```

Only `Missing` means absent, and `Unusable` that it is there but cannot be used as it is — too old, or not the
kind needed — its status's version saying what was found and its detail why. `Unknown` is the answer for an
unrecognised id, a probe that threw, and the window before the first probe finishes — always treat it as "carry on
and try", never as "it isn't there".

The session declares what Nexaflow's own models need to run on the GPU the same way (`Services/LocalAi/LocalAiDependencies.cs`):
an NVIDIA GPU of its own, a driver new enough for the CUDA pack, the pack itself and the AI host. Each is judged by
`LocalAiRequirements` with the rule the models' runtime decides by — `CudaRuntimePack.Applies` and `Locate` — on the
hardware report the app probed at startup.
