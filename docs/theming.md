# Nexaflow Theming

> **Freshness:** written 2026-06-01. Covers the region-token + scene model that replaced the flat
> per-theme colour file. Pairs with [Architecture.md → Extensibility Points](Architecture.md#extensibility-points).

## What this solves

Theming carries two concerns beyond a flat colour list:

1. **Say *where* a colour is used, not just its tone.** A tone name like `Surface2Brush` is shared by
   the AI bar and the file list, so it can't restyle one without the other. **Region tokens**
   (`{Region}.{Role}`) give each shell region its own namespaced colour handle.
2. **Allow more than flat colours.** A theme can drop an immersive backdrop behind a region — the Ocean
   reef (drifting fish, rising bubbles, swaying coral, god rays) — via **scenes**: theme-supplied
   animated backdrops behind a named region.

A flat palette sits underneath (so Dark/Light stay simple and pixel-identical); region tokens and
scenes layer on top.

## The layered model

A theme is assembled from several layered dictionaries. `ThemeManager.Apply` merges them in a fixed
order; **merge order = precedence, earliest is lowest** (WPF resolves a key from the last dictionary
that contains it):

```
1. Colors.<Theme>.xaml   the raw palette (BgColor, AccentBrush, …)
2. Tokens.xaml           region tokens ({Region}.{Role}) that default-alias the palette
3. <feature contributions>   optional IThemeContribution dictionaries (fallbacks; usually none)
4. Theme.<Theme>.xaml    per-theme region overrides + Scene.* templates (optional; absent = Pro look)
5. Styles.xaml           shared control templates (reference the above by key)
```

`ThemeManager.Apply` runs **more than once**, and the order matters if you are reasoning about when a key
becomes resolvable. `App.xaml.cs` applies the theme early (step 1, before the session makes its `FeatureManager`)
with **no** contributions — features have not been discovered yet. Each feature assembly then contributes its
dictionaries when it *activates*, which is lazy (first page, handler query, or the post-paint warm-up), and
`FeatureManager` re-applies with the accumulated URIs — coalesced onto the dispatcher at
`DispatcherPriority.Background`, so the merge lands slightly after the activation that caused it. `App.xaml`
holds a Dark bootstrap merge for the designer; `Apply` rebuilds the list deterministically each time.

> **This is mostly self-solving, and the ordering is why.** A feature's dictionary and the views that use it
> ship in the *same* assembly, and a view cannot be constructed without activating that assembly first — so a
> contributed key is in place by the time anything asks for it. The post-paint warm-up
> (`FeatureCatalog.WarmUpAll`, off the UI thread) activates every feature within a second or two of first
> paint, long before a human opens a tab.
>
> The one seam: activation *queues* the re-apply rather than doing it inline, so a view built in the same
> dispatcher pass as its assembly's very first activation can precede the merge. That is a race only a fast
> driver can win, which is exactly why `--uiTest` forces `EnsureAllActivated()` for UI automation.
> Accordingly, **contributed keys are referenced with `{DynamicResource}`** — Audio, Logs, Executable, DICOM,
> SVG and Model3D all do, and none use `{StaticResource}`. It is the reach that tolerates a late merge, and
> it costs nothing here because these are a handful of brushes rather than whole templates. Core keys stay
> `{StaticResource}` for the reason in the next note.

> **Theme switching restarts the window.** References are overwhelmingly `{StaticResource}` (resolved
> once, at load) for rendering performance — a deliberate choice, so an open window does not live-reflow.
> Instead, changing the theme in Options runs `ThemeManager.Apply` and then
> `ShellServices.ReplaceWindow` rebuilds the acting window in place — same position, same pane
> layout (both panes, each pane's active tab), now rendered against the new theme. A language change takes the
> same path, for the same reason: UI strings resolve once as the XAML loads (see [localization.md](localization.md)).

> **Markdown follows the theme too.** `WpfStyles.FromTheme()` (in `Nexaflow.Visuals.Text`) reads
> the active theme's brushes (`TextBrush`, `AccentBrush`, surfaces…) into a `LayoutStyle`, so rendered
> markdown — AI chat, the AI bar's reply card, the editor — gets dark text on light themes and the theme's
> own accents; the chart/graph builders take the same style, with a shared `LayoutStyle.Series`
> mini-palette for series colours. Fixed-surface callers (scratchpad post-its) pass the light style —
> `AvaloniaStyles.Light` on the Avalonia text surface, `WpfStyles.Light` on the WPF one.

## Token contract

### Base palette (layer 1)

Every `Colors.<Theme>.xaml` supplies the same key set — both a `Color` and a matching `…Brush`:
`Bg`, `Surface`, `Surface2`, `Border`, `BorderLight`, `Accent`, `Accent2`, `Text`, `TextMuted`,
`DeepBg`, plus `AccentGradientBrush` / `BarGradientBrush` and the
`TopBarHeight` / `TabBarHeight` / `InteractionHeight` dimensions. This is the legacy contract — most
feature views still bind these directly, and that's fine (see *Feature participation*).

> There is exactly one muted-text tier: `TextMuted`. A former `TextDim` tier was removed — it was too
> low-contrast to read in most themes, and having two "muted" tokens invited picking the wrong one. Use
> `TextMutedBrush` for secondary/meta text.

> **No tone-named colour keys.** The palette is deliberately structural/neutral — there is **no**
> `GreenBrush`/`OrangeBrush`. A "green" or "amber" need is a *purpose*: use the semantic
> tokens `SuccessBrush` / `WarningBrush` / `DangerBrush` (Tokens.xaml), the categorical `Swatch.*`
> bank for series/category colours, or the role-named `TextSwatch.*` palette
> (`TextSwatch.Keyword`/`String`/`Comment`/…) for code syntax highlighting. This keeps callers from
> reaching for a tone when they mean a meaning. Both `Swatch.*` and `TextSwatch.*` default in
> `Tokens.xaml` (tuned for dark) and are art-directed per theme in `Theme.<name>.xaml`.

### Region tokens (layer 2)

Namespaced `{Region}.{Role}` keys a shell region binds **instead of** the raw palette. Each defaults to
a palette colour in `Tokens.xaml`; a theme overrides only the ones it wants to art-direct. The name says
*where* the colour is used.

| Region | Tokens | Bound by |
|--------|--------|----------|
| `Chrome` | `Chrome.Deep`, `Chrome.Panel`, `Chrome.Bg`, `Chrome.Border` | `MainWindow.xaml` (drag bar, logo column, top bar, ribbon strip, right panel), `RibbonControl.xaml` (bevel) |
| `Ribbon` | `Ribbon.ButtonBg` | `Styles.xaml` (`RibbonButton` / `RibbonHalfButton` resting fill) |
| `TabStrip` / `Tab` | `TabStrip.Bg`, `TabStrip.Border`, `Tab.HoverBg`, `Tab.ActiveBg`, `Tab.Accent` | `PaneView.xaml` (header + breadcrumb divider), `TabStrip.xaml` (tab item states) |
| `AiBar` | `AiBar.Bg`, `AiBar.InputBg`, `AiBar.ClusterBg`, `AiBar.Border` | `MainWindow.xaml` (row 4 — surround, input panel, button clusters) |
| `Help` | `Help.Bg` | `HelpView.axaml` in `Nexaflow.Features.Help` (a *feature* consuming a shell token, `Tokens.axaml`) — the whole Help pane. Opaque by default in every theme (`SurfaceColor`): help is read beside a page, not over a scene |
| `Locate` | `Locate.Stroke`, `Locate.BadgeText` | `Visuals.Common/Locate/LassoAdorner.cs` — the lasso a "show me" link throws round a control, and the badge numbering a chain. Code-drawn, so resolved at paint time; a loud red on the dark themes, deepened on the light ones |
| `FileList` | `FileList.PanelBg` | `FileSystemView.xaml` (tree + action strip; a *feature* consuming a Core token) |
| `Page` | *(none yet — passthrough)* | `PaneView.xaml` wraps the content host; relies on a translucent `BgBrush` + the window scene |
| `Window` | *(scene only — `Window.Bg` intentionally absent)* | `MainWindow.xaml` back layer |

`Ribbon.ButtonBg`, `AiBar.ClusterBg` and `FileList.PanelBg` show the pattern for keeping Dark identical
while restyling Ocean: each defaults (in `Tokens.xaml`) to the palette value its region uses
(`Transparent`, `Transparent`, `Surface`) and is overridden only in `Theme.Ocean.xaml`.

**Rule:** a region binds its own region tokens, never the palette directly. In Dark every token aliases
the palette → identical output. In Ocean the tokens go translucent so the reef shows through.

To add a token: declare it in `Tokens.xaml` aliasing the closest palette colour (keeps Dark identical),
then bind it from the region's XAML. Override it per-theme in `Theme.<Theme>.xaml`.

## Scenes — non-colour theming

### `ThemedRegion`

`Nexaflow.Visuals.Common/Controls/ThemedRegion.cs` (templated in that assembly's `Themes/Generic.xaml`)
is the generic mechanism. Wrap any region's content in it and give it a `Region` name:

```xml
<vcc:ThemedRegion Region="AiBar">
    <!-- the region's existing content, untouched -->
</vcc:ThemedRegion>
```

On load it resolves the active theme's keys and renders three layers, bottom → top:

1. **The backdrop** — a `DataTemplate`, under one of two keys. Absent → nothing.
   - `Scene.{Region}` — an *animated* backdrop. Suppressed wholesale by the battery policy.
   - `StillScene.{Region}` — a backdrop that draws once and never animates. **Never suppressed.**
2. `{Region}.Bg` — a `Brush` veil/tint over the backdrop. Absent → transparent.
3. the region's own content.

> **Which backdrop key you use is a statement about animation, not about art.** The battery policy
> exists because a scene is the only part of the shell that animates forever with nothing happening
> — so a backdrop that *doesn't* animate has nothing for it to reclaim, and dropping it would cost a
> theme its whole look to save nothing. `StillScene.*` is that case, and a still backdrop under
> `Scene.*` would silently vanish the moment the machine came off the charger. `ThemeLayerContractTests`
> pins Flowers against exactly that mistake.

A Pro theme supplies neither → the wrapper is inert and the region looks exactly as before (zero extra
visuals, no layout change). An immersive theme drops a scene behind the exact region it names.

> **Translucency needs an opaque layer behind it.** A scene only shows where the content above it is
> (semi-)transparent. That's why Ocean makes its surface tokens (and the page's `BgBrush`) translucent.
> Conversely, a translucent surface with *no* scene behind it shows the window background — so put the
> scene first (e.g. the window-wide `Scene.Window`), then make surfaces translucent over it.

### Window-wide vs per-region scenes

Both are supported; pick per theme:

- **One `Scene.Window`** behind every row (a single `ThemedRegion Region="Window"` spanning `RootGrid`,
  `IsHitTestVisible=False`, `ZIndex=-10`) → a continuous backdrop. Make all shell surfaces translucent
  and the one scene reads cohesively through the whole window. *This is what Ocean uses.*
- **Per-region scenes** (`Scene.Page`, `Scene.AiBar`, …) → independent art per region. Use when regions
  should differ (e.g. a distinct treatment for the AI area vs the file list).

### Writing a scene: `AnimatedScene`

Every scene derives from `Nexaflow.Visuals.Common/Controls/AnimatedScene` and supplies exactly two
things — `SceneLayer` (its XAML `Layer` canvas) and `BuildScene(width, height)`. The base owns the
rest: the build/rebuild cycle, the retained `ClockController`s (stopped on rebuild, paused on
minimise), `Loop`/`Animate`/`Frozen`, `AmbientFrameRate`, and the caching pass. Nothing about any
particular art lives there, and no scene re-implements the harness.

Three things in the base exist purely to keep an idle themed shell off the CPU, and are worth
understanding before changing a scene:

- **Every element is cached as a texture after a build.** Uncached, WPF re-rasterises each gradient
  fill and stroke on every frame, and that — not the number of elements, not their size, not the
  number of clocks — is the scene's dominant cost. The base sets `CacheMode` on every child of
  `SceneLayer` once the build finishes. A scene that draws a sprite through a `ScaleTransform` must
  call `Cache(element, scale)` itself while it still knows the scale; cached at 1× and scaled up, a
  sprite softens.
- **Staggering is a seek into a running clock, never a `BeginTime`.** Pass `phaseSeconds` to
  `Loop`/`Animate`. A delayed clock leaves its element frozen at whatever it was authored with until
  the clock fires, then snaps it to the animation's from-value — which is what made the Ocean god rays
  sit still and jump before they began drifting.
- **A rebuild happens only on a real size change.** Layout settles over more than one pass, and
  rebuilding for a pass that arrives at the size already built tore down and restarted every clock a
  moment after the scene appeared.
- **A real rebuild can carry on where it was.** `SceneTime` is how long the scene has run — across rebuilds, and
  not counting time minimised, so exactly what its clocks have advanced. A scene whose art follows a cycle longer
  than a resize is likely to wait for enters each rebuild there, rather than starting the cycle over.
- **Motion that answers to a shared model is a curve, not a loop.** `Follow` drives a property by a function of
  where the clock is in a cycle (`CurveAnimation`, in `Visuals.Common/Controls`), so every element following one
  model — a wind, a tide — is entered at one phase and stays in step for as long as the scene runs. The curve is
  evaluated per frame, so it must be a pure function of time costing about what a keyframe lookup costs.

Measured in a bare window at 1400×900, 60 fps, hardware tier 2 — the reef alone, no shell. Take
these numbers only from a window that is **in front**: DWM stops presenting a fully occluded window,
which silently halves any reading taken with something on top of it.

| | % of one core |
|---|---|
| nothing animating | 1.0 |
| one 24×24 rectangle translating | ~3 |
| 40 rectangles translating | ~3.5 |
| the reef | 7.2 |

Caching the elements is worth about a third of the reef's cost, measured as a back-to-back A/B.

Read that top row first. **Roughly 3% of a core is WPF's floor for having any animation on screen at
all**, and no scene can go below it; a full-window animated rectangle costs the same as a 24-pixel one,
and thirty-nine extra moving shapes cost 0.6%. So adding another sprite to a scene is very nearly free,
and the levers that matter are what the shapes are *made of* (gradients and strokes, which caching
turns into textures) and, if it ever comes to it, the frame rate.

### Scenes and battery

A scene is the only part of the shell that animates forever with nothing happening, so it is the only
part worth switching off wholesale to save power. Measured on a folder tab: an idle window on Ocean
costs ~14% of a core, against ~1% on Dark.

`Options → Shell → Disable background animations on battery` (on by default) gates that. The switch
itself is `BackgroundAnimationPolicy.ScenesEnabled` in `Nexaflow.Visuals.Common/Theming` — a plain
boolean plus a `Changed` event, knowing nothing about *why* scenes are off, so a feature-contributed
scene is covered by the same gate and a test can flip it without a battery. Core's
`BatteryAnimationGuard` owns the reasons: it combines the setting with `GetSystemPowerStatus` and
re-evaluates on `SystemEvents.PowerModeChanged`.

When it says no, `ThemedRegion` **realises no scene at all** rather than pausing one — the scene
unloads, stops its clocks and clears its visuals, leaving exactly what a theme with no `Scene.*` key
renders. Pausing would keep a large blended visual tree alive for no benefit, and would freeze
travelling sprites wherever they happened to be (often off-screen, since they start there). The
`{Region}.Bg` veil is colour rather than animation and is left alone, so a theme keeps its tint — and
a `StillScene.{Region}` backdrop is left alone for the same reason. After the base's cache pass a still
backdrop is one texture, costing what that colour veil costs. Measured the same way as the figures above
— a folder tab, window in front:

| Theme | idle, % of one core |
|---|---|
| Flowers (a still plate of some hundreds of drawn plants) | **0.0** |
| Dark (no backdrop at all) | 0.7 |
| Ocean (the animated reef) | 10.7 |

A still backdrop is therefore *cheaper than the shell with no backdrop*, within measurement noise, however
much is drawn in it — the count never reaches the frame loop. Suppressing it would take a theme's art away
and reclaim nothing, which is the whole argument for the second key.

Regions follow the policy live: a `ThemedRegion` subscribes to `Changed`, so unplugging the charger
drops the scene and plugging back in rebuilds it, with no restart. A machine with no battery never
reports "on battery", so the setting is a no-op on a desktop.

A region that is on screen but not visible — its window hidden, as the resident daemon's standby window is
while it waits, or the region collapsed — drops its animated scene the same way and rebuilds it when it is
visible again: it draws nothing, so its clocks would tick for nobody. A region in no window at all is taken as
shown, having nothing to say otherwise.

### The Ocean scene

`Themes/OceanReefScene.xaml(.cs)` is a procedural `AnimatedScene` (sunlit-reef gradient, sun glow, god
rays, floor caustics, vivid fish, colourful coral, highlight bubbles). It's theme art — referenced only
by `Theme.Ocean.xaml`, never by `ThemedRegion`. Density scales with region size; it never hit-tests.
Colours were taken from the source HTML mock.

Two **rare visitors** sit apart from that density rule: a turtle and a seahorse, one of each regardless
of region size. Where the fish loop back-to-back, a visitor crosses once per long cycle and is parked
off-screen for the rest, so a sighting reads as a treat rather than décor. Both use the same
cross-then-hold keyframe (the wrap from far edge back to start happens off-screen, so it is never seen);
they differ only in the numbers. The seahorse crosses the same ±160 span in twice the time — 100–156s
against the turtle's 50–78s, so exactly half the pace — and waits 150–270s between crossings against the
turtle's 34–64s, making it roughly a third as frequent a sighting.

### The Arctic scene

`Themes/ArcticScene.xaml(.cs)` is the other worked example, and the one to read when a scene needs
*depth* rather than incident: a polar dusk of stars and an aurora at the zenith, cirrus and cloud
banks over a low sun, three ranges on the horizon, and a sea of pack ice and icebergs creeping across
a shimmering sun path. Like the reef it is theme art — referenced only by `Theme.Arctic.xaml`, never
by `ThemedRegion` — procedural, size-scaled and non-hit-testing. Four things in it are worth copying:

- **Distance is three things at once, never just size.** Every layer that recedes also loses contrast
  toward a shared `Haze` colour, gains a lighter sunward face, and moves more slowly. The three ranges
  are one `Ridge` record applied three times so the progression is visible in one place, and a berg
  takes a *nearness* that gates how much form it is drawn with — a far one is a shaded silhouette
  because that is all the eye could resolve, and giving every berg the full treatment flattens the
  field just as surely as giving none of them it.
- **Both sides of the horizon arrive at one colour** (`Horizon`): the ranges' feet dissolve into it
  and the sea's first gradient stop *is* it. Fading each side toward its own idea of "distant" put a
  drawn-looking stripe across the full width — they have to agree on the colour, not merely both go pale.
- **Static detail is grouped; animated detail is not.** The base caches every direct child of
  `SceneLayer`, so the ranges, the star field and the distant pack ice each go in as one `Canvas` and
  cost one texture rather than a hundred — which is what makes that much detail affordable at all.
  Anything that animates stays a top-level child with only its root transform or opacity moving; an
  animation nested inside a cached group invalidates that whole texture every frame, which is worse
  than not caching it. It is also why a berg's reflection is drawn into the berg and left *still*: the
  shimmer passing over it does the rippling, more cheaply and more convincingly than moving it would.
- **A radial gradient goes in a `Rectangle`, not an `Ellipse`.** An ellipse shows its own outline
  wherever the gradient still has alpha where the shape stops, and over a dark sea that read as a
  drawn arc across the water.

Everything in it is *ambient* — nothing crosses the window in under ten minutes — so every clock takes
the `AmbientFrameRate` cap. The judder that cap normally causes needs motion the eye can track, and a
berg moves about a pixel a second.


### The Desert scene

`Themes/DesertScene.xaml(.cs)` is the worked example of a scene where **everything that moves answers to one
model**. A windswept desert — a great dune, two bands of distant dunes, a rippled floor scattered with grass tufts
and shrubs — under a wind that breathes, gusts, and once in a long while gathers toward a storm that fades before
it arrives.

- **The wind is a model, not an animation.** `Themes/DesertWind.cs` is WPF-free: one long cycle of strength over
  time — a breeze that never stops, gusts, and the storm — as a pure function of seconds into the cycle. Every
  moving part follows it through `Follow`, entered at one phase: the bushes lean, the crest plumes and the floor
  drift thicken, the dust veil and the storm's billows rise. A gust is a *front* that crosses the window in a few
  seconds, and an element feels it when the front reaches its own x — so a bush bends the moment the sand sheet
  carrying the gust passes it, with nothing kept in step by hand.
- **"A storm at most once an hour" is a property of the model, and tested** (`DesertWindTests`). The cycle runs
  80–100 minutes and holds exactly one storm, at its very start; a new desert enters the cycle after that storm
  has settled and at least an hour before the next; and a rebuild enters at `SceneTime` past where it opened,
  so a resize carries on with the same afternoon. A scene torn down and made again — a theme change, the battery
  policy dropping and restoring it — therefore cannot follow one storm with another sooner than an hour.
- **Sprites are pooled, not made per event.** A cycle holds dozens of gusts and a storm's worth of streaks, but
  the scene keeps a fixed handful of streak, swirl and sheet sprites and shares the passes out among them; a
  sprite's passes never overlap, so a frame finds the one it is on with a binary search. Passes are seconds in
  the cycle, so the pool is a schedule, not a timer.
- **Sand blowing over sand is nearly invisible**, so every moving piece of it carries two tones: a body darker
  than the sunlit floor, and a lit core that reads against the sky and the dune's shadow. A gust reads at a
  distance as a *sheet* — a low veil densest at the ground, sweeping across with the front — not as lines.
- **The floor drift moves by how far the air has moved** (`DesertWind.TravelAt`), so it crawls in the calm, races
  in a gust and never jumps between; scaled so a whole cycle is a whole number of widths, its wrap is seamless.
  Calm sways take periods fitted to divide the cycle for the same reason.
- **A bush bends by a skew about its root**, not a rotation: the root stays put and the tips travel furthest.
- **A big dune is two faces split by a crest**, not an outline over a fill. Drawn as one smooth hump it read as an
  animal's flank, and with straight faces as a cliff. The crest drops off a sharp peak in an S, the near face is in
  sun, and behind it a shadowed bowl rises to a saddle and a lower hump — the shape of the reference photographs.
  Shadow that falls off away from an edge is laid as bands stacked *from* the edge, not tiled: tiles have to
  overlap to leave no gap, and the overlap shows as a line along every seam.

### The Flowers plate — a scene that never moves

`Themes/FlowerbedScene.xaml(.cs)` is the third worked example and the odd one out: it derives from
`AnimatedScene` for the build/rebuild cycle and the cache pass, calls none of the `Loop`/`Animate`
helpers, and so registers no clocks at all. It is the reason `StillScene.*` exists.

It is also where to look for **making procedural art not look procedural**, which is a different problem
from the reef's density or the Arctic's depth. Five things do the work, and each was a visible failure
before it was a rule:

- **Composition is beds, not a scatter.** Four or five rough horizontal lines with plants rooted on
  them. A uniform scatter of the same motifs reads as wallpaper no matter how well each one is drawn.
- **Everything grows upward, and leans rather than spins.** Free rotation is the single largest tell:
  a freely rotated field has no "up", which is exactly the property of a repeating pattern. The lean
  then *fans* away from the centre line, a few degrees at the margins, which is what a held bunch does.
- **Motifs anchor at the root, not the centre.** `RenderTransformOrigin` is the foot of the stem, so
  scale and lean both leave that point alone — a plant grows out of the ground and bends from it.
- **Stem length is independent of head size**, and the stem *bends*: its foot sits off to one side of
  its head and the curve is spent between the two. A stem that bows out and returns to the same x is a
  swollen stalk, not a bend.
- **Nothing is drawn from one formula twice.** Leaf blades take their own asymmetric edges and tip
  droop; a bed hung with six identical lens shapes reads as a machined part.

Two further things it does that an animated scene cannot afford:

- **It shades freely, and draws far more than an animated scene could.** Petals carry gradients, discs
  and berries a radial highlight, and a full window holds some hundreds of plants across nine or so
  beds. Gradients are normally a scene's dominant per-frame cost — but this one rasterises once into a
  single cached texture, so all of it is free from the second frame onward (0.0% of a core at idle,
  against the reef's 10.7). Detail is the thing a still scene can spend without limit.
- **It draws a different bunch every launch.** Fourteen motifs exist; a planting picks four to six
  flowers and three or four fillers from a per-instance seed. Showing everything every time averages
  every launch into the same picture. A *resize* re-lays-out the planting it already has rather than
  replanting it, so the arrangement is stable within a session.

## Authoring a new theme

**Pro theme (flat, professional)** — like Dark/Light:
1. `Colors.<Name>.xaml` with the full base-palette key set.
2. `Theme.<Name>.xaml` is optional — skip it (like Dark) for a pure palette, or add region overrides
   *without* a scene (like Light's grey-frame zoning) to art-direct the chrome.
3. Add the name to the `ThemeOption` enum (`ShellConfig.cs`).

**Immersive theme** — like Ocean:
1. `Colors.<Name>.xaml` — palette tuned so surfaces are translucent enough for the scene to read while
   text stays legible (Ocean: deep-teal glass surfaces, light text, bright accent).
2. `Theme.<Name>.xaml` — override the region tokens you want translucent + a `Scene.{Region}` template
   (typically `Scene.Window`).
3. The scene visual: a `UserControl` in `Themes/` (or a `VisualBrush`/`ShaderEffect` behind the same
   `Scene.*` key — `ThemedRegion` only cares that it's a `DataTemplate`).
4. Add the name to `ThemeOption`.

**Still-immersive theme** — like Flowers: as above, but the backdrop goes behind **`StillScene.{Region}`**
and the scene registers no clocks (derive from `AnimatedScene` for the build cycle and the cache pass;
just never call `Loop`/`Animate`). The battery policy then leaves it up, which is correct — there is no
animation to save. Getting this key wrong is invisible on mains and blanks the theme on battery.

## Shared control styles

`Styles.xaml` carries the app's own template for the common controls a view drops in — the combo box, the date
picker and the calendar it opens, the check box and the expander, beside the buttons, text boxes, list boxes and
scroll bars. Like every shared
template they bind the palette directly with `{StaticResource}`, so they follow every theme and a theme switch
rebuilds them with the window. The `Dark` prefix on their keys names the family, not a theme.

Each of these control types also has a **keyless style** based on its keyed one, so a control that names no style
is themed all the same — `DefaultControlStyleTests` pins them:

```xml
<Style TargetType="ComboBox" BasedOn="{StaticResource DarkComboBox}"/>
```

Naming the keyed style (`Style="{StaticResource DarkComboBox}"`) still works and changes nothing, and a view's own
style for one of these controls is `BasedOn` the keyed one so it keeps the theme's template.

- **`DarkComboBox`** draws the closed box and its drop-down list. An editable combo (`IsEditable="True"`) types
  into the template's own `PART_EditableTextBox`, and only the arrow opens the list.
- **`DarkDatePicker`** draws the box, its watermark and the calendar button. The picker builds its calendar itself
  and styles it with `CalendarStyle` — `DarkDatePickerCalendar`, which is `DarkCalendar` lifted off the page with a
    shadow. The calendar's page builds its own day and month cells, styled through `DarkCalendarItem`,
    `DarkCalendarDayButton` and `DarkCalendarButton`.
  - **`DarkCheckBox`** draws a rounded box in the surface tone, filled with the accent and ticked while checked, a bar
    while indeterminate, its words beside it.
  - **`DarkExpander`** draws a section folded under its heading: the whole heading row is the toggle, its chevron turning
    as it opens. It opens downward only.

## Feature participation

The only coupling between a feature, the shell, and a theme is **string resource keys** — the
token/region/scene contract. Core never references a feature; a feature never references Core or a theme.
Three optional levels:

1. **Free** — bind the generic palette/semantic keys (`BgBrush`, `Surface2Brush`, `TextBrush`, …). The
   feature is themed in every theme with no work; an immersive theme that makes `BgBrush` translucent
   gets the scene behind the page for free.
2. **Named region** — wrap the view root in `ThemedRegion Region="MyFeature"` and bind `MyFeature.*`
   tokens. Any theme *may* art-direct `Scene.MyFeature` / `MyFeature.Bg`; if none does, it falls back to
   the generic surface.
3. **Contributed defaults** — ship a `ResourceDictionary` in the feature assembly and advertise its pack
   URIs via `IThemeContribution` (`Features.Common`). `FeatureManager` discovers it by reflection across
   the loaded `Nexaflow.Features.*.dll`s (same path as `IPageRegistration`) and `ThemeManager` merges it
   at layer 3 — below the active theme, so a theme can override any contributed key by name.

```csharp
public sealed class MyThemeContribution : IThemeContribution
{
    public IReadOnlyList<Uri> ResourceDictionaryUris =>
    [
        new("pack://application:,,,/Nexaflow.Features.MyFeature;component/Theming/MyFeature.xaml"),
    ];
}
```

Add a feature later → existing themes don't name its region → it falls back. Update a theme → it can
art-direct a feature it was never compiled against. Both sides stay independently shippable.

## Rule: a feature never hard-codes a colour

Every colour a feature paints — **even one it "owns"** (a status pip, a chart/pie series, a selection
or search wash, post-it paper) — must resolve from a theme resource so a theme can retune it. There is
no "this colour is intrinsic to the feature" exception: expose it as a token *just in case*. Never ship
a literal `#RRGGBB`, `Color.FromRgb(...)` or `Brushes.X` as the **final** value. In order of preference:

1. **Reuse an existing token** — palette (`TextBrush`, `AccentBrush`, `BorderBrush`, surfaces…) or
   semantic (`SuccessBrush` / `WarningBrush` / `DangerBrush`, `OnAccentBrush`).
2. **The categorical `Swatch.*` bank** when you need *N mutually-distinct* colours (pie/chart series,
   category dots, colour pickers). Distinctness is the point — don't use the close-together chrome tones.
   `Theme.Flowers.xaml` is the worked example of a theme *retuning* the bank: the defaults are bright
   pastels tuned for a near-black canvas and they wash out on cream, so it restates all twelve a stop
   deeper in the botanical plate's own hues — the contract is that they stay mutually separable, not
   that they stay these particular values.
3. **A feature-owned token via `IThemeContribution`** when the colour is specific to the feature (e.g.
   the scratchpad's `PostIt.*`, a log-level tint). It merges below the active theme, so any theme
   overrides it by string key. This is the same seam as `IPageRegistration` — no Core⇄feature reference.

**XAML** binds the key: `Foreground="{StaticResource SuccessBrush}"`. **Code-drawn surfaces** (OnRender
panels, a margin beside the text surface) can't bind, so read the resource at paint time with a literal *fallback*:

```csharp
Application.Current?.Resources["AccentBrush"] as Brush ?? Brushes.DodgerBlue   // fallback ONLY for design-time/tests
```

**A colour the user picks** is a `ColorSpec` (`Visuals.Common/Theming`), saved as its string: empty for the
theme's own, `swatch:Teal` for a `Swatch.*` token — which keeps following the theme — or `#AARRGGBB` for a fixed
colour. Offer it with the shared `ColorPicker`, which leads with the theme default and the swatch bank. The ribbon
is the user: each button's icon-and-text, background and border colours are `ColorSpec`s, and a custom background
is tinted on hover by the `Ribbon.HoverOverlay` token rather than replaced.

The literal is the last resort, never the source of truth. For a translucent wash, pull the token's
`Color` and reapply alpha (see `VirtualizedRowsControl.SelectionWash` / `HexRenderPanel.MakeSemiAccent`).
Theme switching restarts the window, so a fresh read per paint always reflects the current theme.

**Genuinely-not-a-colour exceptions** (leave as literals): `Transparent`; drop-shadow `Color="Black"`;
and scene art (`OceanReefScene` etc., which *is* the theme). A modal scrim is no longer one of them: it is
the `ScrimBrush` token (`Tokens.xaml`), which `Visuals.Common`'s `ModalCard` and the shell's overlay host
bind, so a theme can retune it. A view that paints its own scrim around a card is a hand-rolled modal, and
`HandRolledModalRatchetTests` fails on it.

### Diagram tokens (markdown)

Markdown diagrams resolve their colours from `LayoutStyle` (built by `WpfStyles.FromTheme()`),
not from `Application.Resources` directly — the builders run against a style so they also work on the
light scratchpad surface. Four families there answer to the theme by string key:

| Keys | Default when the theme is silent |
|---|---|
| `QrDarkBrush` / `QrLightBrush`, `BarcodeDarkBrush` / `BarcodeLightBrush` | Fixed dark-on-light. **Not** theme-derived on purpose: a scannable mark stops scanning if a theme inverts it. |
| `C4PersonBrush`, `C4SystemBrush`, `C4ContainerBrush`, `C4ComponentBrush`, `C4ExternalBrush`, `C4BoundaryBrush`, `C4DeploymentNodeBrush` | **Derived** — a grading of `AccentBrush` (deeper = higher abstraction) plus `TextMutedBrush` for external. |
| `Swatch.*` → `LayoutStyle.Series` | The shared ten-colour categorical bank. |
| `Element<symbol>Brush` — `ElementNBrush`, `ElementOBrush`, `ElementClBrush`, … → `LayoutStyle.Elements` | Fixed mid-tones in the colours chemists read elements by (nitrogen blue, oxygen red, sulfur yellow, halogens green), chosen to read on a light page and a dark one. An element with no entry — carbon among them — draws in `TextBrush`. |

The C4 family is the one worth understanding, because "map the standard scheme onto the theme" is the
rule and not a compromise. C4-PlantUML's canonical colours (person `#08427b`, system `#1168bd`,
container `#438dd5`, component `#85bbf0`, external `#999999`) carry their meaning in the *grading* —
depth tracks abstraction level, grey means someone else owns it — so `C4Palette` reproduces the grading
from the active accent instead of the literal blues. A diagram therefore still reads as C4 under any
theme, and a theme retunes it rather than being overruled by it. Pin a level (to the canonical hex, or
anything else) by contributing the key:

```xml
<SolidColorBrush x:Key="C4ContainerBrush" Color="#438DD5" />
```

A diagram's own `UpdateElementStyle($bgColor="#…")` is a literal author choice and wins over both the
token and the derived default; card ink is then picked for contrast against whatever fill results, so a
pale override gets dark text without the author asking.

## Keeping Dark (and the other plain themes) identical

- Region tokens in `Tokens.xaml` alias the exact palette brush each region used before → no visual
  change for any theme that doesn't override them.
- `ThemedRegion` with no `Scene.*` / `{Region}.Bg` renders nothing extra.
- `Theme.Dark.xaml` is intentionally empty — a pure palette (`ThemeManager.Load` would also skip a
  missing optional layer entirely). `Theme.Light.xaml` is a *Pro* theme — region overrides only
  (a soft grey frame around lighter content), no scene. `Theme.Flowers.xaml` is *still immersive*: a
  warm paper frame over a drawn botanical plate (`FlowerbedScene`) behind `StillScene.Window`, which
  never animates and is therefore never battery-suppressed. `Theme.Ocean.xaml` (reef), `Theme.Nature.xaml` (forest),
  `Theme.Sandstone.xaml` (cut-stone wall), `Theme.Gothic.xaml` (midnight tower) and
  `Theme.Arctic.xaml` (polar dusk) are *dark immersive* — overrides + a `Scene.Window`
  (`OceanReefScene` / `ForestScene` / `SandstoneWall` / `GothicScene` / `ArcticScene`). `Theme.Sunny.xaml` is a *light immersive* — a
  bright sky with drifting balloons/confetti (`SunnyScene`) behind translucent white panels, showing
  the same `Scene.Window` mechanism works for light themes too. `Theme.Desert.xaml` is light immersive as well —
  a windswept desert (`DesertScene`) behind a cream sand veil.
- Cross-dictionary `{StaticResource}` (a token in `Tokens.xaml` aliasing a colour in `Colors.*.xaml`)
  resolves because the palette is merged first — the same pattern `Styles.xaml` already relied on.

## The Avalonia shell

`Nexaflow.Shell` carries the same themes on Avalonia, keyed the same, so a view ported from Core finds every brush and
template it names; `ThemeVariantTests` holds every key the WPF themes define to being found under the same theme.

- **A theme is a theme variant.** `NexaThemes` names one per `ThemeOption`, each inheriting Avalonia's `Dark` or `Light`.
  Switching theme sets `Application.RequestedThemeVariant`: every themed reference is `{DynamicResource}`, so open
  windows follow at once, with no window rebuilt. A language change still rebuilds the window.
- **A theme is one dictionary**, `Themes/<Theme>.axaml`, added to the application's `ThemeDictionaries` under its
  variant the first time it is shown. Its own entries are the theme's region overrides and `Scene.*` templates; its
  palette (`Colors.<Theme>.axaml`) and the region tokens (`Tokens.axaml`) are `ResourceInclude`s beneath them, so an
  override wins by key. Not `MergeResourceInclude`: that copies the included entries into the dictionary itself,
  where an override of the same key is a duplicate and throws as the theme loads.
- **Feature contributions** are `ResourceInclude`s in the application's merged dictionaries, below every theme, so a
  theme still overrides a contributed key by name.
- **Fluent is the base**, and it has palettes for its own `Light` and `Dark` only, read once as it loads but for their
  accent. A theme draws Fluent's controls in the palette of the variant it inherits, with its own `AccentColor` as
  Fluent's accent; both palettes are declared in `App.axaml` so the accent can follow the theme.
- **Styles are selectors, and the later of two matching styles wins**, whatever their specificity: a style that adds
  to another (`Button.dialog.primary` over `Button.dialog`) comes after it in `Themes/Styles.axaml`. A variant of a
  primary button (`danger`, `warning`) sets only its `Background`; the pointer-over, pressed and disabled states draw
  the button's own.
- **Scenes** derive from `Nexaflow.Visuals.Avalonia.Common/Controls/AnimatedScene`, the same `Loop` / `Animate` /
  `Follow` / `Cache` model, with their motions written as curves (`Themes/Scenes/SceneMotion`). Avalonia turns an
  element about its centre by default, so each scene's layer sets `RenderTransformOrigin` to the top-left, as WPF's
  is; a scale or a skew about another point goes through `SceneMotion.About`. `SceneBackdropTests` builds and paints
  every one.
- **The base controls keep the WPF shell's look**, not Fluent's: the combo box, the toggle switch, the scroll bar and scroll
  viewer, and the plain list row (`PlainListBoxItem`) have control themes in `Themes/ControlThemes.axaml`, keyed by type in the
  application's resources, so they are found before Fluent's. Their template parts are the ones Avalonia's code asks for — the
  toggle switch moves its knob by the width of `PART_SwitchKnob`, so that canvas is as wide as the knob travels.
- **Icons are drawn as WPF draws them.** An emoji icon is drawn in the first face that holds it — the surrounding text's, then
  the faces WPF's composite font maps the character's block to (Segoe UI Emoji first for emoji and most dingbats, Segoe UI
  Symbol for arrows and shapes) — named outright, since Avalonia hands a missing glyph to the platform's own match. It is tinted
  with the foreground: the glyph's own outline, read through GDI where Skia gives a colour glyph no path.
  `IconAppearance.Ink="Colour"` on a container draws its icons in their own colours instead.
- **Fluent's class names are taken.** A shell class named like one of Fluent's (`accent` on a button) picks up Fluent's look as
  well as its own, so a shell class is named for what it does (`accentText`).
- **Text is smoothed as the system smooths it** — subpixel (ClearType) or grayscale, which WPF follows — with baselines on whole
  pixels; each shell window takes this as it is built (`ShellTextOptions`).

## File map

| File | Role |
|------|------|
| `Core/ThemeManager.cs` | Assembles the merged dictionaries in precedence order; skips missing optional layers |
| `Core/Themes/Colors.<Theme>.xaml` | Layer 1 — the base palette (one per theme) |
| `Core/Themes/Tokens.xaml` | Layer 2 — region tokens, default-aliasing the palette |
| `Core/Themes/Theme.<Theme>.xaml` | Layer 4 — per-theme region overrides + `Scene.*` (Dark = empty, Ocean = the reef) |
| `Core/Themes/Styles.xaml` | Layer 5 — shared control templates |
| `Core/Themes/OceanReefScene.xaml(.cs)` | The Ocean scene (theme art) |
| `Core/Themes/ArcticScene.xaml(.cs)` | The Arctic scene (theme art) — the depth/grouping worked example |
| `Core/Themes/FlowerbedScene.xaml(.cs)` | The Flowers plate (theme art) — the *still* scene, and the not-looking-procedural worked example |
| `Core/Themes/DesertScene.xaml(.cs)` + `DesertWind.cs` | The Desert scene (theme art) and the wind it follows — the one-shared-model worked example |
| `Visuals.Common/Controls/AnimatedScene.cs` + `CurveAnimation.cs` | The scene base (build cycle, clocks, caching, `SceneTime`, `Follow`) and the curve-driven animation |
| `Visuals.Common/Controls/ThemedRegion.cs` + `Themes/Generic.xaml` | The generic scene/veil wrapper |
| `Features.Common/IThemeContribution.cs` | The optional feature contribution seam |
| `Core/App.xaml`, `App.xaml.cs` | Bootstrap merge + the startup `Apply` call |

## Roadmap / not done yet

All three are now tracked as nodes — `theme-per-feature-regions`, `theme-reduce-motion`,
`theme-immersive-tuning` — so they show up in `$nfi query --status should` alongside every other gap
rather than only in this file. The reasoning stays here; the status lives there.

- **Per-feature region tokens (opt-in, panels only)** (`theme-per-feature-regions`). Most feature views bind the generic palette
  (`SurfaceBrush`/`Surface2Brush`/`BorderBrush`…) directly. That's correct and fully themed — *not* a
  bug — but it means a theme can't art-direct one feature differently from the rest (e.g. tint the
  Console panel unlike the JSON tree, or show a `Scene.*` behind only one feature), because they all
  resolve to the same shell-wide brushes. Making a feature independently styleable is the
  `FileList.PanelBg` pattern: wrap its container(s) in `ThemedRegion Region="<Feature>"`, add
  `<Feature>.*` surface/border tokens to `Tokens.xaml` that default-alias the palette (so plain themes
  stay pixel-identical), repoint that feature's *panel* bindings to them, then let a theme override
  the tokens / supply `Scene.<Feature>`. **Scope when doing this:**
  - It only covers **surface/background/border** containers (panels, headers, list/row fills). Leave
    `TextBrush`/`AccentBrush` foregrounds on the shared tokens — text and accents should stay consistent.
  - It does **not** include the shared control templates in `Styles.xaml` (buttons, combo, scrollbar,
    toggle, textbox): those are app-wide controls and should look the same everywhere, so they keep
    binding the palette directly.
  - It's **opt-in per feature** — only worth doing for a feature you actually want a theme to treat
    distinctly. Adding region tokens for all features up-front just creates palette-aliasing churn with
    no visible change until a theme uses them.
- **Per-theme tuning of the remaining immersive themes** (Sunny, Nature, Sandstone) toward their own
  scenes (`theme-immersive-tuning`). Every seam it needs already exists — this is tuning, not a feature.
- **"Reduce motion / performance" switch** to disable scenes, falling back to the flat `{Region}.Bg`
  (`theme-reduce-motion`). Distinct from the battery suppression that already ships: that one is
  automatic and conditional on AC state, this is the user's standing choice and outranks it.
