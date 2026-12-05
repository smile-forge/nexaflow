# External source dependencies (git submodules) — runbook

**Audience: me (the AI assistant).** If the user points me at this file, this is everything I need to
work with Nexaflow's third-party source forks correctly — **building Nexaflow against them** and **keeping
each change to them on its own branch in our fork** — without asking for a more detailed prompt. Read the
whole file before touching anything under `external/`.

A third-party dependency is a NuGet package wherever the published package will do. The ones here are the
exceptions — each had to be built from source because its package was stale, broken or short of what Nexaflow needs —
and Nexaflow consumes them via a fork the `smile-forge` org controls.
The .NET libraries are wired in with `ProjectReference` (never `PackageReference`); the odd ones out
(**tree-sitter-xml**, **-powershell**, **-sql**, **-diff** and **-latex**) are **native C grammars** and the documented
exception to that rule — there is no `.csproj` to reference, so each is *compiled* by an MSBuild target instead
(see **Native grammar submodules** below). This lets Nexaflow build against our version while keeping upstream
sync working.
**usbids** is the one that is data rather than code — no project at all, a single file embedded as a resource
(its table is below).
**Never vendor/copy this source into the tree — submodules only.**

**tree-sitter-dotnet-bindings is both kinds at once**, and worth understanding before touching it: its
`src/TreeSitter.csproj` is a normal `ProjectReference`, while the tree-sitter **runtime and every grammar**
are nested submodules of C source that *we* compile. It replaced the `TreeSitter.DotNet` NuGet package
because the package's ~30 prebuilt natives freeze at whatever its own submodules pointed at when it was
published — and they had gone stale enough to be wrong. Its C# grammar predated collection expressions and
slice patterns, so `= []` and `[.. var rest]` were parse errors; one slice pattern cost
`src/Nexaflow.Services.Initiatives.Cli/Program.cs` its **entire** parse (root `ERROR`, no type nodes),
making a 1,900-line file with ~90 methods invisible to the knowledge graph and the outline pane, with no
exception or warning anywhere. Seven of the fourteen grammars Nexaflow registers were behind upstream.
Upstream has been quiet for about a year and has no other maintainers, so treat our `nexaflow` branch as
the long-term home.

---

## Golden rules (read first, don't violate)

0. **Nothing is ever posted upstream.** No pull request, issue, comment, review or discussion on an original
   repository, ever — not as a step, not as an offer. Every change to external source stops at the
   `smile-forge` fork: a `feat/*` branch, merged into `nexaflow`, pinned by Nexaflow.
1. **`git -C <path>` for EVERY git command inside a submodule.** The desktop app pins the shell's working
   directory to the first folder used, so `cd` into a submodule does **not** take effect. Always
   `git -C <repo>/external/<name> …`.
2. **`origin` = the `smile-forge` fork. `upstream` = the original repo.** The committed `.gitmodules` URL
   is the fork, so the whole org (not one person) can push branches.
3. **The fork's default branch stays pristine** — it tracks upstream and NEVER receives our commits. Only
   fast-forward it from `upstream`.
4. **Every change lives on its own atomic feature branch.** Focused and rebaseable, so it can be dropped from
   `nexaflow` once upstream fixes the same thing itself.
5. **`nexaflow` is the per-repo integration branch.** It merges our in-flight feature branches together and
   is the branch the submodule *tracks* (`git submodule set-branch`). **Nexaflow's build pins a commit on
   (or reachable from) `nexaflow`.**
6. **Pin by commit; commit the pointer.** The Nexaflow superproject records a specific submodule commit
   (the gitlink) plus `.gitmodules`. Bumping the dependency = moving that gitlink and committing it.
7. **Keep diffs minimal.** Don't reformat or touch upstream source you aren't deliberately changing.
8. **Pushing to the fork is outward-facing — confirm with the user before any push.**

---

## The registry (the per-submodule facts)

`<repo>` below = the Nexaflow checkout root you're working in (the main checkout **or** a worktree —
submodule working trees are per-worktree; `.gitmodules` and the pinned commit are shared via git).

| | **DiscUtils** | **tree-sitter-xml** |
|---|---|---|
| Submodule path | `external/DiscUtils` | `external/tree-sitter-xml` |
| `origin` (committed, our fork) | `https://github.com/smile-forge/DiscUtils.git` | `https://github.com/smile-forge/tree-sitter-xml.git` |
| `upstream` (original) | `https://github.com/LTRData/DiscUtils.git` | `https://github.com/tree-sitter-grammars/tree-sitter-xml.git` |
| **Upstream default branch** | **`LTRData.DiscUtils-initial`** ⚠ not `master`/`main` | **`master`** |
| Tracked integration branch | `nexaflow` | `nexaflow` |
| In-flight feature branches | *(none yet)* | *(none yet)* |
| Nexaflow consumer project | `src/Nexaflow.Features/Nexaflow.Features.VirtualDisk/Nexaflow.Features.VirtualDisk.csproj` | `src/Nexaflow.Syntax/Nexaflow.Syntax.csproj` |
| Wired project(s) | `Library/DiscUtils.Core`, `Library/DiscUtils.Containers`, `Library/DiscUtils.FileSystems` (Containers/FileSystems each pull the format libs). | **None — no `ProjectReference`.** The `BuildTreeSitterXml` target in `Nexaflow.Syntax.csproj` compiles `xml/src/{parser,scanner}.c` via `tools/build-tree-sitter-xml.ps1`. |
| Do **NOT** reference | Test/Utilities projects; individual format libs (use the `Containers`/`FileSystems` meta-projects) | The `dtd/` grammar (we only build `xml/`); the Rust/Node/Swift/Python bindings |
| Notes | Default branch is unusual — **base feature branches off `LTRData.DiscUtils-initial`**. Builds for `net10.0` only: an integration commit on `nexaflow` sets it in the `Library`, `Integrations`, `Tests` and `Utilities` `Directory.Build.props` (and the few projects that set their own), so the fork still builds whole; the source generator stays `netstandard2.0`, as a compiler analyzer must. `SignAssembly=false` (the `SigningKey.snk` isn't needed). `.gitmodules` sets **`ignore = untracked`** (see gotchas). | Supplies the `xml` grammar for `.xaml`/`.xml`/`.xsl` (TreeSitter.DotNet bundles ~30 natives but no XML one). MIT. Sources are self-contained — `xml/src/tree_sitter/*.h` are vendored, and `scanner.c` includes `../../common/scanner.h`, so the `xml/` + `common/` layout must be preserved. Needs the **MSVC C toolchain**. Objects go to `src/Nexaflow.Syntax/obj/native/`, never into the submodule — so this one needs **no** `ignore = untracked`. |

…and four more grammars the bindings repo does not carry, each wired exactly as **tree-sitter-xml** is — a row
with a `Root` in `tools/tree-sitter-grammars.props`, compiled by the same target, no `ProjectReference`:

| | **tree-sitter-powershell** | **tree-sitter-sql** | **tree-sitter-diff** | **tree-sitter-latex** |
|---|---|---|---|---|
| Submodule path | `external/tree-sitter-powershell` | `external/tree-sitter-sql` | `external/tree-sitter-diff` | `external/tree-sitter-latex` |
| `origin` (committed, our fork) | `https://github.com/smile-forge/tree-sitter-powershell.git` | `https://github.com/smile-forge/tree-sitter-sql.git` | `https://github.com/smile-forge/tree-sitter-diff.git` | `https://github.com/smile-forge/tree-sitter-latex.git` |
| `upstream` (original) | `https://github.com/airbus-cert/tree-sitter-powershell.git` | `https://github.com/DerekStride/tree-sitter-sql.git` | `https://github.com/tree-sitter-grammars/tree-sitter-diff.git` | `https://github.com/latex-lsp/tree-sitter-latex.git` |
| **Upstream default branch** | **`main`** | **`main`** — ⚠ but `nexaflow` is based on **`gh-pages`** | **`main`** | **`master`** |
| Tracked integration branch | `nexaflow` | `nexaflow` | `nexaflow` | `nexaflow` |
| In-flight feature branches | *(none — `nexaflow` is `upstream/main`)* | *(none — `nexaflow` is `upstream/gh-pages`)* | *(none — `nexaflow` is `upstream/main`)* | `feat/generated-parser` — upstream git-ignores the generated `src/parser.c` and publishes it nowhere, so the grammar could not be built without Node and the tree-sitter CLI; the branch commits what tree-sitter 0.27.2 (the runtime's version) generates from `src/grammar.json`, ABI 15, with its `src/tree_sitter/` headers; branched off `upstream/master` |
| Nexaflow consumer project | `src/Nexaflow.Syntax/Nexaflow.Syntax.csproj` | `src/Nexaflow.Syntax/Nexaflow.Syntax.csproj` | `src/Nexaflow.Syntax/Nexaflow.Syntax.csproj` | `src/Nexaflow.Syntax/Nexaflow.Syntax.csproj` |
| Notes | `.ps1` `.psm1` `.psd1`. MIT. `src/parser.c` + `scanner.c` are committed upstream. | `.sql`, and SQL heredocs in Ruby. MIT. **`main` does not commit the generated `parser.c`**; upstream's release workflow publishes it to `gh-pages`, so `nexaflow` follows `upstream/gh-pages` and a bump is recipe 6 from that branch. `parser.c` is ~45 MB; the DLL ~13 MB. | `.diff` `.patch`. MIT. `parser.c` committed upstream. The repo moved from `the-mikedavis/tree-sitter-diff` to the `tree-sitter-grammars` org. | `.tex` `.sty` `.cls` `.ltx`, registered as `tex-file` and aliased onto this native (`CodeHighlighter.NativeAlias`) because `latex` names the maths language. MIT. A bump is recipe 6 and then **regenerating `parser.c`** on `feat/generated-parser` — `tree-sitter generate src/grammar.json` with the CLI release matching the runtime's tag (needs neither Node nor the grammar's npm packages) — and merging that into `nexaflow` again. |

…and the fourth, kept in its own table because its wiring is a hybrid the columns above can't express
(a `ProjectReference` **plus** nested C submodules we compile):

| | **tree-sitter-dotnet-bindings** |
|---|---|
| Submodule path | `external/tree-sitter-dotnet-bindings` |
| `origin` (committed, our fork) | `https://github.com/smile-forge/tree-sitter-dotnet-bindings.git` |
| `upstream` (original) | `https://github.com/mariusgreuel/tree-sitter-dotnet-bindings.git` |
| **Upstream default branch** | **`main`** |
| Tracked integration branch | `nexaflow` |
| In-flight feature branches | `feat/parse-from-reader` — a document held as anything but one string had to be copied into one for every parse, and every tree kept it; `Parser.Parse(TextSource, Tree?)` reads the source a stretch at a time through `ts_parser_parse`, and a tree parsed so reads its nodes' text through it (`Tree.Text`); branched off `nexaflow` (see the note on upstream being dormant) |
| Nexaflow consumer project | `src/Nexaflow.Syntax/Nexaflow.Syntax.csproj` |
| Wired project(s) | `external/tree-sitter-dotnet-bindings/src/TreeSitter.csproj` (the managed bindings; **replaced the `TreeSitter.DotNet` PackageReference**). The natives are **not** built by that project — see below. |
| Do **NOT** reference | `tests/`, `examples/`. Don't build the repo's `tree-sitter-native/*.vcxproj`: they'd need all 29 grammar submodules and produce languages Nexaflow never registers. |
| Nested submodules | **29 grammars + the tree-sitter runtime**, under `tree-sitter-native/`. Only the ones in `tools/tree-sitter-grammars.props` (plus the runtime) are initialised — `tools/ensure-submodules.ps1` reads that manifest. They're shallow (`--depth 1`); the pin still resolves because it's a commit on a branch the remote advertises. |
| Our commits on `nexaflow` | (1) the grammar/runtime pin bumps; (2) an **empty `Directory.Build.props` + `.targets`** at the repo root. The second is integration-only and must never be upstreamed: the repo has none of its own, so without it MSBuild's walk-up would reach Nexaflow's root and silently apply our `Platforms=x64` and `NoWarn` to upstream's projects. |
| Notes | The reason this exists at all is in the intro: the package's prebuilt grammars go stale and one of them silently deleted a whole file from the graph. **Grammar submodules point at their own upstreams** (`tree-sitter/tree-sitter-*`), not at `smile-forge` forks — we bump pins, we don't patch grammar source. If a grammar ever *does* need patching, fork that one repo then. Needs the **MSVC C toolchain**. |

…and the fifth, which is here for a reason worth stating plainly — **not** because we patch it:

| | **AngouriMath** |
|---|---|
| Submodule path | `external/AngouriMath` |
| `origin` (committed, our fork) | `https://github.com/smile-forge/AngouriMath.git` |
| `upstream` (original) | `https://github.com/asc-community/AngouriMath.git` |
| **Upstream default branch** | **`master`** |
| Tracked integration branch | `nexaflow` |
| In-flight feature branches | *(none — `nexaflow` is a plain `upstream/master` commit)* |
| Nexaflow consumer project | `src/Nexaflow.Features/Nexaflow.Features.Solver/Nexaflow.Features.Solver.csproj` |
| Wired project(s) | `external/AngouriMath/Sources/AngouriMath/AngouriMath.csproj` — the C# kernel. Its two analyzer projects (`Sources/Analyzers/Analyzers`, `Sources/Analyzers/RuleRegistryGenerator`) come in as `OutputItemType="Analyzer"` references and **must be listed in `Nexaflow.slnx`** or VS restore fails with NU1105. |
| Do **NOT** reference | `Sources/Tests`, `Sources/Samples`, `Sources/Terminal`, `Sources/Utils`, `Sources/Wrappers` (the F# and Jupyter wrappers). |
| Notes | **Why a submodule rather than the NuGet package**: the Solver needs `MathS.Polynomials.Factor` (the `factor` chip) and `DerivationPath.OfSimplifying` (the local step-by-step chip), and *both landed after the 2.3.0 release* — 2.3.0 keeps polynomial factorisation `internal`, so from the package the capability is unreachable. So the pin is a commit on upstream `master`, not a tag, and we carry **no** patch. Keep it that way: if a future need does require one, it goes on an atomic `feat/*` branch merged into `nexaflow`, per recipe 2. Multi-targets `netstandard2.0;net8.0;net10.0` → consumers resolve `net10.0`. `Sources/Directory.Build.props` exists, so MSBuild's walk-up stops inside the submodule and this repo's `Platforms=x64` never leaks in — unlike tree-sitter-dotnet-bindings, this one needs no empty-props shim. Builds with `TreatWarningsAsErrors`; if a Roslyn bump ever breaks that, relax it on `nexaflow` as an integration-only commit. |

…and the sixth, which carries no code at all:

| | **usbids** |
|---|---|
| Submodule path | `external/usbids` |
| `origin` (committed, our fork) | `https://github.com/smile-forge/usbids.git` |
| `upstream` (original) | `https://github.com/usbids/usbids.git` — a mirror of linux-usb.org's `usb.ids` |
| **Upstream default branch** | **`master`** |
| Tracked integration branch | `nexaflow` |
| In-flight feature branches | *(none — `nexaflow` is `upstream/master` with our `LICENSE` on top)* |
| Nexaflow consumer project | `src/Nexaflow.IO.Usb/Nexaflow.IO.Usb.csproj` |
| Wired project(s) | **None.** `usb.ids` is an `EmbeddedResource` (`LogicalName` `Nexaflow.IO.Usb.usb.ids`), read by `UsbIdsDatabase.LoadBundled`. At run time `UsbIdsStore` may replace it with a newer copy downloaded from linux-usb.org, so a stale submodule only means a stale first run. |
| Do **NOT** reference | Nothing else in the repo is used. |
| Notes | The vendor/product/class name database. A bump is recipe 6 — upstream commits a new `usb.ids` every few weeks — and needs no code change. linux-usb.org offers `usb.ids` under GPL-2.0-or-later or BSD-3-Clause; our fork's `LICENSE` quotes that and carries the BSD-3-Clause text Nexaflow ships it under, in place of the mirror's GPL-3.0 file ([ADR-001](adr/ADR-001-usb-raw-access.md)). |

…and **PdfPig**, the PDF reader:

| | **PdfPig** |
|---|---|
| `origin` (committed, our fork) | `https://github.com/smile-forge/PdfPig.git` |
| `upstream` (original) | `https://github.com/UglyToad/PdfPig.git` |
| **Upstream default branch** | **`master`** |
| Tracked integration branch | `nexaflow` — upstream `master`, the integration shim, then our fixes |
| In-flight feature branches | `feat/truetype-unicode-platform-cmap` — a TrueType font whose only Unicode cmap is on the Unicode platform (0, *) drew the wrong glyphs · `feat/seac-accented-characters` — an accented letter a font builds from a base and an accent (a CFF four-argument `endchar`, a Type 1 `seac`) drew empty, or without its accent · `feat/image-row-length` — an image whose data ran past its last row had its row length worked out from the data, and drew as noise · `feat/marked-content-references` — a named property list was resolved to its dictionary alone, so two optional content groups written alike, one shown and one hidden, could not be told apart · `feat/sampled-function-bit-order` — a sampled function's samples wider or narrower than a byte were read in the wrong bit order, so a 24-bit table tint drew dark brown · `feat/annotation-appearance-reference` — an annotation whose `/AP`, or whose dictionary of appearance states, was written by reference had no appearance, so it drew nothing · `feat/cmap-invalid-code-start` — a code no codespace range holds was read from the byte after its first, so every code after it in the string was read a byte late · `feat/form-state-balance` — a form XObject whose content left a `q` open, or restored past its own, changed the graphics state of everything its page drew after it · `feat/jpx-colour-channels` — a JPEG 2000 image with no `/ColorSpace` took its channel count from the codestream, so an sRGB image with an opacity channel was read as CMYK and one through a palette as grey · `feat/image-sample-depth` — an image whose samples were neither 1, 2, 4, 8 nor 16 bits, as a 12-bit JPEG 2000 image's are, unpacked to nothing and drew black; stacked on `feat/image-row-length`, whose row code it replaces · `feat/smask-matte` — an image preblended with its soft mask's `/Matte` colour kept the matte as a fringe round its soft edges, its colour never unmixed after its Decode array · `feat/convert-leaves-samples` — the converter wrote into the samples an image hands every caller, so a second conversion of an inverted or Indexed image started from colours · `feat/document-assembly` — a document could be written from other documents' pages only page by page, losing everything that refers to its pages; `PdfDocumentAssembler` carries the outline, form, page labels, name trees, structure tree, article threads and optional content to where each page now is · `feat/image-transform` — an image could be placed only into a rectangle, so a JPEG turned by its EXIF orientation had to be decoded and written again to stand the right way up · `feat/page-crop-hook` — a page factory could not read a page through another crop box, so one page of several printed to a sheet could not be read as a page of its own · `feat/assembled-regions` — a page could be assembled only whole; an `AssembledPage` with a region is written as a page showing only that part of the sheet, its annotations, the links and outline items into it, its tagged content and its article beads going to the part they lie in; stacked on `feat/document-assembly` · `feat/assembled-sheets` — a page could be assembled only as itself; an `AssembledSheet` places pages on one sheet, each moved, scaled or turned by quarter turns, so pages can be put several to a sheet or onto paper of another size, their annotations, destinations, beads and tags moved with them; stacked on `feat/assembled-regions` · `feat/letters-within-clip` — the letters of a page left out by its crop box or a clip could be dropped only by clipping every path as well (`ClipPaths`); `ClipLetters` follows the clipping path for letters alone · `feat/assembled-image-replacement` — an edited picture could go back into a document only by rebuilding every page showing it; `AssemblyOptions.ImageReplacements` redirects one source image object to a new stream, so every page and form using it shows the replacement; branched off `nexaflow` · `feat/resource-reading-over-a-scanner` — a page's fonts, images and colour spaces could be read only from a document PdfPig had opened and held whole; `PdfResourceReading` reads them over the objects a caller serves, so a document held as text is drawn with the fonts and pictures it names; branched off `nexaflow` |
| Nexaflow consumer project | `src/Nexaflow.IO.Documents/Nexaflow.IO.Documents.csproj` (a PDF read as the text of the engine's `pdf` language and written back from it, and the fonts, pictures and colours its pages draw) and `src/Nexaflow.Features/Nexaflow.Features.Pdf/Nexaflow.Features.Pdf.csproj` (metadata, search text, reading order, image extraction) |
| Wired project(s) | `src/UglyToad.PdfPig/UglyToad.PdfPig.csproj` (pulls Core, Fonts, Tokenization, Tokens) and `src/UglyToad.PdfPig.DocumentLayoutAnalysis/…csproj` (reading order) |
| Do **NOT** reference | `tools/UglyToad.PdfPig.Package` (it repackages the projects above as the NuGet package), tests, benchmarks, examples |
| Notes | **Why a submodule**: the package's TrueType lookup reads only the Windows (3, 1) Unicode cmap, so an embedded font that carries only a Unicode-platform one — common in macOS-written subsets — is drawn with capitals for lower case and letters missing; its CFF and Type 1 readers draw a composite accented letter empty or bare; and an image with more data than rows is read at the wrong row length; a named property list is known only by its dictionary, which two optional content groups can share; and a sampled function's samples other than a byte wide are read in the wrong bit order; an annotation's appearance written by reference is not found, and a code no codespace holds — a UTF-16 emoji in a UCS-2 string — puts the rest of its string a byte out, and a form XObject's unbalanced `q` or `Q` reaches into its caller's graphics state; and an image's samples are read only at 1, 2, 4, 8 or 16 bits, while a JPEG 2000 image's depth is its codestream's, often 12; and an image preblended with its soft mask's matte colour is drawn with the matte still in it, and an image converted twice is decoded twice; all still so on upstream `master`. The engine draws a page with the fonts, pictures and colour spaces the fork's `PdfResourceReading` reads over the objects IO.Documents serves, which upstream does not have. It is built from `master` rather than the last release because `master` carries the ICC colour management the reader draws through (`IIccProfileService`, which `IccColourEngine` implements with Windows' colour engine) and no package does yet. Our `nexaflow` commits: (1) a **`Directory.Build.props`** at the root — integration-only, never upstreamed: PdfPig has none of its own, so the walk-up would apply Nexaflow's, and it sets `Optimize` in every configuration, because Nexaflow's Debug build is how the app runs day to day and an unoptimised PdfPig reads a page in about twice the time (symbols are still produced), and raises none of upstream's warnings (`WarningLevel` 0, `nullable` in `NoWarn`, no analyzers) so a Nexaflow build reports only Nexaflow's; (2) the fixes, each also on its own `feat/*` branch; (3) a retarget to `net10.0` alone — integration-only, project files only, so upstream merges stay cheap: it drops upstream's six other targets with their polyfill packages, and `Microsoft.SourceLink.GitHub`, whose job the .NET SDK does itself. The `#if` blocks are left as upstream wrote them; every one is `NET`, `NETx_0_OR_GREATER` or `NETSTANDARD…`, so `net10.0` compiles the code the newest target always did. PdfPig's own tests run with `dotnet vstest` on the built test assembly — Nexaflow's `global.json` sets the Microsoft.Testing.Platform runner, which `dotnet test` then demands of every project. Its test documents have names past `MAX_PATH` under a worktree, so it is checked out with `core.longpaths` (`ensure-submodules.ps1` passes it). Apache-2.0. JPEG (`DCTDecode`), JBIG2 (`JBIG2Decode`) and JPEG 2000 (`JPXDecode`) are not submodules: they are Nexaflow's own source in `src/Nexaflow.Media/Jpeg`, `src/Nexaflow.Media/Jbig2` and `src/Nexaflow.Media/Jpeg2000`. |

To read the *current* pinned commits and tracked branch at any time:

```bash
git -C <repo> submodule status                 # <sha> external/<name> (<describe>)
cat <repo>/.gitmodules                          # url + branch (+ ignore) per submodule
git -C <repo>/external/<name> remote -v         # confirm origin=smile-forge, upstream=original
```

---

## Mental model (branch topology, per submodule)

```
upstream/<default>  ──●──●──●   (pristine; origin/<default> mirrors it; never our commits)
                       \   \
         feat/topic-A ●──●   \       each single-topic branch = one change
        feat/topic-B         ●──●   (both off upstream/<default>)
                              /
        nexaflow  ●──●──●──●─┘       integration: merges feat/* ; Nexaflow pins a commit here
```

- Nexaflow's build follows the **pinned commit** (usually the `nexaflow` tip).
- Nothing goes from the fork to upstream: no branch here is ever opened as a pull request against it.

---

## Recipes

### 0. Fresh checkout / submodules look empty
```bash
git -C <repo> submodule update --init --recursive
```
(In a new worktree the submodule working trees may need this too.)

**This is normally automatic — a new worktree self-populates.** Because the `external/*`
submodules are wired as `ProjectReference`s, an empty submodule directory means the referenced
`.csproj` doesn't exist and Visual Studio / `dotnet build` fails to resolve it. Two committed
safety nets fix this so "create a worktree, open VS, hit F5" just works:

- **`.githooks/post-checkout`** runs after `git worktree add` (and any checkout) and initialises
  any *uninitialised* submodule via `tools/ensure-submodules.ps1` — before the IDE opens. It only
  touches submodules whose checkout never completed, so it never resets one you're editing. Install it
  **once per clone** with `pwsh tools/install-hooks.ps1` (it copies the committed hooks into the
  shared `.git/hooks` that every worktree uses, and clears any stale `core.hooksPath`). A relative
  `core.hooksPath` is deliberately *not* used — git resolves it against the invoking checkout, so it
  wouldn't fire for a freshly-added worktree.
- **`EnsureSubmodulesInitialized`** in `tools/ensure-submodules.targets` is a build-time self-heal:
  if any submodule `.gitmodules` declares, or the runtime or a grammar `tools/tree-sitter-grammars.props`
  builds, has no `.git` when a build starts — or `external/.submodules-populated` is missing — it runs
  the same helper. It is an initial target, so it runs before restore: `Directory.Build.targets`
  imports it for each project (and Visual Studio), `Directory.Solution.targets` for
  `dotnet build Nexaflow.slnx`, whose restore reads every project the solution lists — the
  `external/` ones too — before any project's own targets run. Covers clones where the hook path
  wasn't set, CI, and a hook that was stopped part-way. (Opt out with
  `-p:NexaflowSkipSubmoduleInit=true`.)

What the helper does, and why each part is there:

- **A linked worktree clones from the main checkout, not from GitHub.** Whatever creates a worktree
  gives its post-checkout hook only half a minute or so, and cloning every submodule and grammar from
  the network takes over a minute — so the ones last in line (`usbids`, `tree-sitter-xml`, the grammars)
  would be left empty, a different one each time. Each submodule is cloned from the main checkout's
  copy under `.git/modules/<path>` — by path where that copy has its whole history, which hard-links
  its objects; over `file://` at depth 1 where it is shallow, as the grammars are — then `git submodule
  sync` points its `origin` back at the `.gitmodules` URL. Nothing borrows from the main checkout
  afterwards (no alternates), so a `gc` there cannot reach into a worktree. Only a pin the main
  checkout does not hold yet is fetched from the network. A fresh worktree populates in about 15
  seconds; the main checkout itself has no other copy, so it fetches.
- **A submodule counts as checked out only when it has an index.** A clone from the main checkout
  starts with its HEAD already at the pin, so a run stopped between a clone and its checkout leaves a
  submodule `git submodule status` reports as fine, with no files. The helper finds those by their
  missing index, clears the `index.lock` a stopped checkout leaves, discards a clone stopped before
  its HEAD named a commit, and checks them out with `--force` — safe, because a submodule that never
  completed a checkout holds no work. One with an index is never touched, whatever its state.
- **`external/.submodules-populated`** (gitignored) is written by a run that leaves every submodule
  checked out, and removed first by any run with work to do — so its absence is how the build knows
  a run stopped, even when every `.git` is in place.
- **One run per checkout at a time**, by a named mutex: the hook and every project of a parallel
  build can arrive together, and two `git submodule update`s in one checkout fail on each other's
  locks. The rest wait, then find nothing to do.
- **A failure says so.** It exits 1 naming each submodule still not at its pin, with git's reason
  above; the build target shows that and carries on with a warning.

`tools/ensure-submodules.ps1` is safe to run by hand anytime; it's a no-op once submodules exist.

### 1. I'm only building Nexaflow (not changing external source)
Nothing special — the pinned commit is already checked out. Just build (see **Verify** below). If the
submodule folder is empty, run recipe 0.

### 2. Make a change to external source

> **Branch off the upstream default** while it is moving, so the change can be dropped cleanly once upstream
> fixes the same thing. **Where upstream has gone quiet, branch off `nexaflow`** — a pristine base then only
> costs a merge conflict every time our branch has already touched the same region. Either way, keep the
> commit atomic. Nothing is posted upstream (golden rule 0).

Example: change DiscUtils. Swap `master` → the row's upstream default.
```bash
SM=<repo>/external/DiscUtils
git -C "$SM" fetch upstream
git -C "$SM" switch -c feat/<topic> upstream/master     # atomic branch off the pristine default
#   …or, where upstream has stopped merging: git -C "$SM" switch -c feat/<topic> nexaflow
# …edit files under $SM, keeping the diff minimal…
git -C "$SM" add -A
git -C "$SM" commit -m "<focused message>"
# push to OUR fork (confirm with user first — outward-facing):
git -C "$SM" push -u origin feat/<topic>
```
Keep one concern per branch. If several concerns, make several `feat/*` branches. Then recipe 3 — that is
where the change ends.

### 3. Get an in-flight change into Nexaflow's build (integration + repin)
Nexaflow builds the pinned commit, so merge the feature branch into `nexaflow`, then move the pin.
```bash
SM=<repo>/external/DiscUtils
git -C "$SM" switch nexaflow
git -C "$SM" merge --no-ff feat/<topic>        # integrate (nexaflow is allowed to hold merges)
git -C "$SM" push origin nexaflow              # (confirm push with user)
# now the submodule HEAD (nexaflow tip) is the new commit — record it in Nexaflow:
git -C <repo> add external/DiscUtils           # stages the new gitlink
git -C <repo> commit -m "Bump DiscUtils: <topic>"
```
Rule of thumb: `nexaflow` = "what Nexaflow builds against right now" = union of our feature branches. When
upstream fixes the same thing itself, drop that branch from `nexaflow` and repin to a plain
`upstream/<default>` commit that contains the fix.

### 4. Keep the fork's default branch pristine / current with upstream
```bash
SM=<repo>/external/DiscUtils
git -C "$SM" fetch upstream
git -C "$SM" switch master                     # DiscUtils: LTRData.DiscUtils-initial
git -C "$SM" merge --ff-only upstream/master   # fast-forward ONLY — never a real merge/commit here
git -C "$SM" push origin master                # (confirm push)
```
If `--ff-only` fails, someone put commits on the default branch — that violates the convention; investigate
rather than force it.

### 5. Rebase a feature branch onto the latest upstream (before/for a PR)
```bash
SM=<repo>/external/DiscUtils
git -C "$SM" fetch upstream
git -C "$SM" rebase upstream/master feat/<topic>
git -C "$SM" push --force-with-lease origin feat/<topic>
```

### 6. Bump to a newer upstream release/commit
Move `nexaflow` to include the upstream target, then repin (recipe 3 shape):
```bash
SM=<repo>/external/DiscUtils
git -C "$SM" fetch upstream
git -C "$SM" switch nexaflow
git -C "$SM" merge --ff-only upstream/master   # or merge a specific tag, e.g. v2.2.0
git -C "$SM" push origin nexaflow
git -C <repo> add external/DiscUtils && git -C <repo> commit -m "Bump DiscUtils to <ref>"
```
Then **rebuild the consumer** and fix any API drift in Nexaflow (see Verify). A fork can run hundreds of
commits ahead of the last release — expect API differences on big bumps.

### 7. Add a brand-new external dependency (repeat the convention identically)
```bash
# 7a. Fork into the org (matches Nexaflow's smile-forge ownership):
gh repo fork <owner>/<repo> --org smile-forge --clone=false
# 7b. Add the submodule under external/ with origin = the org fork:
git -C <repo> submodule add https://github.com/smile-forge/<repo>.git external/<repo>
# 7c. Add + fetch upstream:
git -C <repo>/external/<repo> remote add upstream https://github.com/<owner>/<repo>.git
git -C <repo>/external/<repo> fetch upstream
# 7d. Integration + any feature branch off the UPSTREAM DEFAULT (check what it actually is!):
DEF=$(git -C <repo>/external/<repo> rev-parse --abbrev-ref origin/HEAD | sed 's|origin/||')
git -C <repo>/external/<repo> branch nexaflow upstream/$DEF
git -C <repo>/external/<repo> switch nexaflow
git -C <repo>/external/<repo> push -u origin nexaflow
# 7e. Track nexaflow, then STAGE .gitmodules AGAIN (set-branch edits it but doesn't stage — see gotchas):
git -C <repo> submodule set-branch --branch nexaflow external/<repo>
git -C <repo> add .gitmodules external/<repo>
git -C <repo> commit -m "Add <repo> source submodule, tracking nexaflow"
# 7f. Wire only the needed project(s) via ProjectReference (see Wiring), build, then add a docs row + a
#     forward-looking product-tree node, and add a registry row to THIS file.
```

---

## Wiring rules (consuming the source in Nexaflow)

### List the whole closure in `Nexaflow.slnx`, not just what you reference

A `ProjectReference` into `external/` is not enough on its own. **Every project in its transitive closure
must also be listed in `Nexaflow.slnx`** (the `/External/` folder), mapped `<Platform Project="AnyCPU" />`.
Two separate failures come from getting this wrong, and they look nothing alike:

- **Not listed at all → restore.** Visual Studio's solution restore only covers the projects the solution
  *lists*, so a `ProjectReference` to one it has never restored fails with **NU1105** "unable to find project
  information". The command line never sees this (it follows the reference transitively), and a warm `obj/`
  hides it locally — so it surfaces first on a cold clone or a fresh worktree.
- **Listed in part → configuration split.** This is the subtler one, and it shipped in 1.6. A submodule whose
  projects share one output directory keyed by configuration (DiscUtils: `OutputPath = ..\$(Configuration)`)
  becomes a single unit that everyone must evaluate with the *same* configuration. List some of its projects
  and not others and the sub-graph splits: the listed ones take the solution's `Debug`, while the unlisted
  ones are evaluated with `$(Configuration)` unset — which the fork's `Directory.Build.props` defaults to
  `Release`, precisely because that is how VS evaluates an out-of-solution reference. The command line
  survives it (MSBuild treats each *(project, global properties)* pair as its own node, builds both trees, and
  every reference resolves). **Visual Studio builds one side only**, and the other side's reference dangles:

  ```
  Metadata file '...\external\DiscUtils\Library\Release\net10.0\DiscUtils.Xfs.dll' could not be found
  ```

  Which is why `dotnet build` was green while VS could not compile at all — the classic shape of this bug.

DiscUtils is therefore listed in full: all 27 projects in the closure of the three
`Nexaflow.Features.VirtualDisk` references. Compute a closure with:

```powershell
dotnet msbuild <the.csproj> -t:GenerateRestoreGraphFile -p:RestoreGraphOutputPath=graph.dg   # or just walk the ProjectReferences
```

`ExternalProjectClosureTests` (in `Nexaflow.Tests.Features.Architecture`) walks it for you and fails when
the solution is missing an entry, so this cannot rot again.

### Native grammar submodules (the `ProjectReference` exception)

`tree-sitter-xml`, `-powershell`, `-sql`, `-diff` and `-latex` are **C** grammars, not .NET libraries — there is no
`.csproj`, so rule "`ProjectReference`, never `PackageReference`" cannot apply. Each is instead **compiled from
source on build**. Everything else about
the submodule convention (org fork, `upstream` remote, `nexaflow` integration branch, pin-by-commit, atomic
`feat/*` branches) is unchanged.

- **Who builds it:** the `BuildTreeSitterNatives` target in `src/Nexaflow.Syntax/Nexaflow.Syntax.csproj`,
  which shells out to `tools/build-tree-sitter-natives.ps1`. That one script builds **everything native**:
  the tree-sitter runtime (`lib/src/lib.c`, exporting `ts_*` via the fork's `tree-sitter.def`) and every
  grammar in `tools/tree-sitter-grammars.props`. One `vcvars64` session for the whole batch, because
  starting it costs more than most of the compiles; ~16s cold, nothing when warm (each artefact is
  timestamp-checked against its own sources).
- **`tools/tree-sitter-grammars.props` is the single source of truth for the set** — the csproj imports it
  for the `Content` items, the build script reads it to know what to compile, and `ensure-submodules.ps1`
  reads it to know which nested submodules a fresh worktree needs. Adding a language is one row.
- **Object files go to a folder per artefact** (`obj/native/int/<name>/`). Not cosmetic: every grammar
  compiles a file called `parser.c`, so a shared `/Fo` directory would have them overwrite each other's
  `parser.obj`.
- **`/O1`, not `/O2`.** These are generated table-driven parsers and some are enormous — the C# grammar's
  `parser.c` is 31 MB — where `/O2` costs minutes for no measurable parse-time gain.
- **Where the output goes:** `src/Nexaflow.Syntax/obj/native/tree-sitter*.dll`, flowed to every consuming
  project's **output root** by `Content` items carrying `TargetPath` + `CopyToOutputDirectory="PreserveNewest"`
  (`GetCopyToOutputDirectoryItems` recurses through `ProjectReference`s, so it reaches the app two hops out via
  `Syntax -> Visuals.Text -> Core`). Note the app's real `OutDir` is the RID subfolder
  `bin/x64/Debug/<tfm>/win-x64/` - not the `<tfm>` folder above it.
- **The output root is required, and for two different reasons.** A *grammar* is resolved by id through the
  bindings' own loader, which probes `AppContext.BaseDirectory` **before** `runtimes/<rid>/native/` — that
  ordering is what let a hand-built grammar override a packaged one while the NuGet package was still in
  play. The *runtime* is different: it is a plain `[DllImport("tree-sitter")]` with no custom resolver, so
  it goes through .NET's default probing and a packaged `deps.json` asset would have won. Overriding the
  runtime was therefore impossible without dropping the package — which is the concrete reason the
  `PackageReference` had to go rather than merely being tidier.
- **Never write build output into the submodule.** Object files go to `obj/native/`, which is why this
  submodule needs no `ignore = untracked` (contrast DiscUtils).
- **Prerequisite:** the MSVC C toolchain (VS "Desktop development with C++", component
  `Microsoft.VisualStudio.Component.VC.Tools.x86.x64`, or Build Tools). The script fails with an explicit
  install instruction if it is missing.
- **Adding another grammar** later: add one row to `tools/tree-sitter-grammars.props` (id + `SourceDir`,
  plus `Root` only if it lives outside the bindings submodule, as `xml`, `powershell`, `sql`, `diff` and `latex` do).
  The build script, the `Content` items and the submodule bootstrap all follow from that row, and a grammar
  that is a submodule of its own is populated like any other, from `.gitmodules`.
- **A stale grammar has no natural alarm**, which is why `GrammarParseHealthTests` asserts that every `.cs`
  and `.xaml` file under `src/` parses, and names the C# features this repo actually relies on. Before that
  guard existed, a grammar too old for the language silently produced *absence* — and absence reads as a
  fact about the code, not about the parser. `CodeOutline.ParseFailed` is what makes it assertable.
- **A grammar's verdict does not decide whether an edit is valid C#.** `nfi` registers Roslyn's parser as
  the authority for `c-sharp` (`SyntaxAuthorities`), so `graph edit` refuses on the compiler's answer, not
  the grammar's. The C# grammar is pinned at upstream tip and still reads `with` as a keyword everywhere,
  which made `var with = at;` — legal, `with` being contextual — an unwritable edit; the next lag would
  have been a different word. What the grammar still decides is what the *graph* can see, which is what
  the test above guards. Asking Roslyn is also the cheaper of the two, by roughly ten times.


- **`ProjectReference`, never `PackageReference`** for these deps. Match how Nexaflow references its own
  projects: a plain relative-path include, e.g.
  `<ProjectReference Include="..\..\external\DiscUtils\Library\DiscUtils.Core\DiscUtils.Core.csproj" />`
  (feature projects are one level deeper, so `..\..\..\external\…`).
- Reference only the **minimal** project(s); let meta-projects (DiscUtils `Containers`/`FileSystems`)
  bring the rest transitively.
- Submodule projects build with **their own** `Directory.Build.props` / Central Package Management — the
  MSBuild walk-up finds theirs and stops before Nexaflow's root, so they don't inherit Nexaflow's `x64`
  (they build AnyCPU managed IL, which the x64 host consumes fine). Nexaflow has no `Directory.Packages.props`,
  so there's no CPM collision.
- **A new submodule populates itself in a fresh worktree** — `EnsureSubmodulesInitialized`
  (`tools/ensure-submodules.targets`) checks every path `.gitmodules` declares, so there is nothing to add.
- **New `src/**` project ⇒ add it to `Nexaflow.slnx`** (guard: `SolutionMembershipTests`).
- **A submodule project that `src/` references goes in the solution too**, under the `/External/` folder.
  This reverses earlier advice that they were exempt because ProjectReference builds them transitively.
  That is true of `dotnet build` and **not** of Visual Studio: VS restores the projects the solution *lists*,
  so a ProjectReference into an unlisted one fails with **NU1105 "unable to find project information"** and
  the solution will not build. It looked like a tree-sitter problem when that submodule arrived; it was not.
  Delete any `external/**/obj` and the identical failure appears for a submodule that has been here for
  months — the older ones only ever worked because their `obj/` was warm. Verified by removing every
  `external/**/obj` and building `Nexaflow.slnx` with VS's own MSBuild.
  - The cost is small and worth knowing: a *listed* project builds **all** its target frameworks, where a
    ProjectReference builds only the one the consumer resolves. Listing a multi-targeting library therefore
    adds builds nothing here consumes — a few seconds on a warm solution build.
  - A **separate solution** for the externals does not solve this: `Nexaflow.slnx` would still not list
    them, which is exactly the state that produces NU1105.
- A new consuming feature needs the full add-feature wiring (Core + Tests `ProjectReference`, a test class,
  slnx membership, product-tree node) or the architecture guards go red. See `.claude/skills/add-feature`.

---

## Gotchas / traps I have actually hit

- **cwd is pinned** → `git -C` everywhere (rule 1). This is the #1 source of "why did nothing happen".
- **DiscUtils' default branch is `LTRData.DiscUtils-initial`**, not `master`/`main`. Base branches off the
  real default (recipe 7d computes it via `origin/HEAD`).
- **`.gitmodules` staging trap:** `git submodule set-url` / `set-branch` edit `.gitmodules` in the working
  tree but do **not** stage it. Always `git add .gitmodules` again right before committing, or you'll commit
  a stale URL/branch (I did this once — the committed URL still pointed at a personal fork).
- **DiscUtils dirties the superproject on every build.** Its `OutputPath` writes DLLs to `Library/<Config>/`,
  which upstream's `.gitignore` doesn't cover. `.gitmodules` sets **`ignore = untracked`** for it so build
  artifacts don't show as submodule changes — while real source edits and pin changes still do. Don't remove
  that; add the same to any future submodule with the same behavior.
- **`.product` tree lives only in the main checkout** (untracked, not in worktrees). When adding a feature's
  product-tree node, run the CLI against the main checkout root:
  `dotnet run --project src/Nexaflow.Services.Initiatives.Cli -- add-node features "<Title>" d:/codedev/nexaflow`.
  That edit is local to main — it is NOT part of a worktree's branch/PR.
- **Forks are org-owned (`smile-forge`), not personal.** If a fork is accidentally created under a personal
  account, re-fork with `--org smile-forge` and `git -C <repo> submodule set-url <path> <org-url>` +
  `git -C <repo> submodule sync`.
- **`-t:Rebuild` used to break AngouriMath, and it was never AngouriMath's fault.** `dotnet build
  Nexaflow.slnx -t:Rebuild` failed with 278 errors in its netstandard2.0 pass — every one a missing polyfill
  type (`IsExternalInit`, `NotNullWhen`) from the `.cs.pp` contentFiles it takes from the IsExternalInit and
  Nullable packages. A plain `dotnet build` was green throughout; Rebuild was just something nobody ran. It is
  an SDK bug: the target that preprocesses those files (`RunProduceContentAssets`) is guarded on
  `_CleaningWithoutRebuilding`, and Rebuild defeats the guard — one way for a single-TFM project (produced
  during the Clean phase, then deleted by `CoreClean` as a FileWrite, and un-re-runnable in the Build phase),
  another for a multi-targeting one like this (the inner TFM builds are never asked for `Rebuild`, so the
  property stays stuck at `true` and the target is skipped in both phases, taking the `Compile` items with
  it). **`Directory.Build.targets` → `NexaflowRestorePreprocessedContentAfterRebuildClean` puts them back**;
  the reasoning is written out there. Nothing in the submodule was touched, and nothing should be: if another
  external ever ships `.cs.pp` content, the same target already covers it.
- **Never PackageReference these** and **never open a PR from `nexaflow`.**

---

## Verify (after any change to externals or their pin)

```powershell
# DiscUtils source → the VirtualDisk consumer:
dotnet build src/Nexaflow.Features/Nexaflow.Features.VirtualDisk/Nexaflow.Features.VirtualDisk.csproj -c Debug

# Whole app against both source submodules:
dotnet build Nexaflow.slnx -c Debug

# Architecture/wiring guards (run FIRST when a consuming feature changed):
dotnet build src/Nexaflow.Tests/Nexaflow.Tests.Features.Architecture/Nexaflow.Tests.Features.Architecture.csproj -c Debug
& "src/Nexaflow.Tests/Nexaflow.Tests.Features.Architecture/bin/x64/Debug/net10.0-windows10.0.19041.0/Nexaflow.Tests.Features.Architecture.exe"
```

Expect **0 errors**. Pre-existing warnings are fine (Core `MVVMTK0045`, `MSTEST0044`, and upstream
nullable warnings) — don't "fix" upstream warnings; keep diffs minimal.

Finally: confirm the working tree is clean and the pins are what you intend —
`git -C <repo> status` and `git -C <repo> submodule status`.
