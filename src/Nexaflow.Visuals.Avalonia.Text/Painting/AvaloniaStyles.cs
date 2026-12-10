using System.Collections.Immutable;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Nexaflow.Localization;
using Nexaflow.Markdown.Code;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editor.Highlighting;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Nexaflow.Visuals.Avalonia.Icons;
using Nexaflow.Visuals.Avalonia.Text.Fonts;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// What content is drawn in on an Avalonia surface, said in the medium's own handles: the theme's brushes as inks, its typefaces as
/// faces, and the window's language for what a layout says — one <see cref="LayoutStyle"/> a showing hands every builder.
///
/// <para>
/// The same builders serve dark surfaces (the AI overlay, a chat, the markdown page) and light ones (a scratchpad post-it) by being handed
/// a different one. The light values use semi-transparent black for fills and borders, so code blocks, quotes and tables tint whatever
/// note colour sits behind them. A surface that differs in one thing says so — <c>style with { TextSize = 18 }</c>. Every value is the
/// WPF library's, so a document is drawn in the same colours by either.
/// </para>
/// </summary>
public static class AvaloniaStyles
{
    /// <summary>The family body text is set in where nothing names another.</summary>
    public const string TextFont = "Segoe UI";

    /// <summary>The family code, and source shown as it was written, is set in where nothing names another.</summary>
    public const string MonoFont = "Consolas, Courier New";

    /// <summary>Light text on dark surfaces — the app's own theme, and the default everywhere.</summary>
    public static LayoutStyle Dark => _dark ??= Made(DarkInks);

    /// <summary>Dark text on light surfaces — for the coloured scratchpad post-its.</summary>
    public static LayoutStyle Light => _light ??= Made(LightInks);

    private static LayoutStyle? _dark;
    private static LayoutStyle? _light;

    /// <summary>
    /// The active theme's brushes (TextBrush, AccentBrush, the surfaces…), so content matches whatever theme is loaded — light themes get
    /// dark text, dark ones their own accents. Any key the theme lacks, and all of them where there is no application, is
    /// <see cref="Dark"/>'s.
    /// </summary>
    public static LayoutStyle FromTheme()
    {
        IBrush Themed(string key, IBrush fallback) => Resource(key) as IBrush ?? fallback;
        IBrush? Pinned(string key) => Resource(key) as IBrush;

        var dark = DarkInks;

        return Made(new Inks
        {
            Text = Themed("TextBrush", dark.Text),
            TextMuted = Themed("TextMutedBrush", dark.TextMuted),
            Accent = Themed("AccentBrush", dark.Accent),
            Heading = Themed("AccentBrush", dark.Heading),
            DefTerm = Themed("TextBrush", dark.DefTerm),
            Citation = Themed("Accent2Brush", dark.Citation),
            Marked = Themed("MarkedBrush", dark.Marked),
            Success = Themed("SuccessBrush", dark.Success),
            Warning = Themed("WarningBrush", dark.Warning),
            Danger = Themed("DangerBrush", dark.Danger),
            Important = Themed("Accent2Brush", dark.Important),
            CodeBg = Themed("DeepBgBrush", dark.CodeBg),
            CodeBorder = Themed("BorderBrush", dark.CodeBorder),
            QuoteBg = Themed("Surface2Brush", dark.QuoteBg),
            Hr = Themed("BorderBrush", dark.Hr),
            TableBorder = Themed("BorderLightBrush", dark.TableBorder),
            TableHeaderBg = Themed("Surface2Brush", dark.TableHeaderBg),
            TableAltRowBg = Themed("SurfaceBrush", dark.TableAltRowBg),
            FigureBorder = Themed("BorderBrush", dark.FigureBorder),
            FigureBg = Themed("SurfaceBrush", dark.FigureBg),
            FooterBg = Themed("SurfaceBrush", dark.FooterBg),
            QrDark = Themed("QrDarkBrush", dark.QrDark),
            QrLight = Themed("QrLightBrush", dark.QrLight),
            BarcodeDark = Themed("BarcodeDarkBrush", dark.BarcodeDark),
            BarcodeLight = Themed("BarcodeLightBrush", dark.BarcodeLight),
            Elements = dark.Elements.ToDictionary(element => element.Key, element => Themed($"Element{element.Key}Brush", element.Value)),

            // Null unless the theme pins one: absent means C4's grading is derived from the accent and the muted text, which is the wanted
            // default rather than a missing value.
            C4Person = Pinned("C4PersonBrush"),
            C4System = Pinned("C4SystemBrush"),
            C4Container = Pinned("C4ContainerBrush"),
            C4Component = Pinned("C4ComponentBrush"),
            C4External = Pinned("C4ExternalBrush"),
            C4Boundary = Pinned("C4BoundaryBrush"),
            C4DeploymentNode = Pinned("C4DeploymentNodeBrush"),
        });
    }

    /// <summary>The brush an ink of a style made here paints with.</summary>
    public static IBrush Brush(this LayoutInk ink) => ((AvaloniaInk)ink).Brush;

    /// <summary>The typeface a face of a style made here sets words in.</summary>
    public static Typeface Typeface(this LayoutFace face) => ((AvaloniaFace)face).Typeface;

    /// <summary>
    /// A resource of the running application, in the theme it shows now — null where there is none, as in a test. The UI thread asks
    /// the theme itself; any other thread — the paper a page is printed on, a layout made in the background — asks the snapshot the UI
    /// thread keeps (<see cref="FollowTheme"/>), since the theme answers only the thread it belongs to.
    /// </summary>
    private static object? Resource(string key)
    {
        if (Application.Current is not { } app) return null;
        if (!Dispatcher.UIThread.CheckAccess()) return Volatile.Read(ref _theme).GetValueOrDefault(key);

        var value = Live(app, key);
        if (!Volatile.Read(ref _themeKeys).Contains(key))
        {
            ImmutableInterlocked.Update(ref _themeKeys, keys => keys.Add(key));
            ImmutableInterlocked.Update(ref _theme, theme => theme.SetItem(key, Frozen(value)));
        }
        return value;
    }

    /// <summary>
    /// Keeps, for every thread to read, what <paramref name="app"/>'s theme holds for the keys styles here are drawn in — its code
    /// colours and swatches from the start, and each key the UI thread has asked since — taken again whenever the theme or its
    /// resources change. An app calls it once, on the UI thread, as it starts; without it, only the UI thread sees the theme.
    /// </summary>
    public static void FollowTheme(Application app)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (ReferenceEquals(Interlocked.Exchange(ref _followed, app), app)) return;
        app.ActualThemeVariantChanged += (_, _) => Recapture(app);
        app.ResourcesChanged += (_, _) => Recapture(app);
        Recapture(app);
    }

    private static Application? _followed;

    /// <summary>Every key the snapshot holds: the code colours and swatches, which other threads ask first, and whatever the UI thread has asked.</summary>
    private static ImmutableHashSet<string> _themeKeys = [.. SyntaxTokenMap.ResourceKeys, .. SwatchPalette.Keys];

    /// <summary>What the theme held for each of <see cref="_themeKeys"/> when last taken; replaced whole, never changed in place.</summary>
    private static ImmutableDictionary<string, object?> _theme = ImmutableDictionary<string, object?>.Empty;

    private static void Recapture(Application app)
        => Volatile.Write(ref _theme, Volatile.Read(ref _themeKeys).ToImmutableDictionary(key => key, key => Frozen(Live(app, key))));

    /// <summary>A value as any thread may read it: a theme's brush is an object of the UI thread's, so its immutable copy is kept.</summary>
    private static object? Frozen(object? value) => value is IBrush brush ? brush.ToImmutable() : value;

    private static object? Live(Application app, string key) => app.TryGetResource(key, app.ActualThemeVariant, out var value) ? value : null;

    /// <summary>What a theme's brushes are, before they are made the medium's inks.</summary>
    private sealed record Inks
    {
        public required IBrush Text { get; init; }
        public required IBrush TextMuted { get; init; }
        public required IBrush Accent { get; init; }
        public required IBrush Heading { get; init; }
        public required IBrush DefTerm { get; init; }
        public required IBrush Citation { get; init; }

        /// <summary>The highlighter wash behind <c>==marked==</c> text — translucent, so it tints the surface on a light or a dark one.</summary>
        public required IBrush Marked { get; init; }

        public required IBrush Success { get; init; }
        public required IBrush Warning { get; init; }
        public required IBrush Danger { get; init; }
        public required IBrush Important { get; init; }
        public required IBrush CodeBg { get; init; }
        public required IBrush CodeBorder { get; init; }
        public required IBrush QuoteBg { get; init; }
        public required IBrush Hr { get; init; }
        public required IBrush TableBorder { get; init; }
        public required IBrush TableHeaderBg { get; init; }
        public required IBrush TableAltRowBg { get; init; }
        public required IBrush FigureBorder { get; init; }
        public required IBrush FigureBg { get; init; }
        public required IBrush FooterBg { get; init; }

        /// <summary>A scannable code's dark modules and the paper round them — dark on light whatever the theme, which a scanner needs.</summary>
        public IBrush QrDark { get; init; } = Solid(0x0B, 0x0B, 0x0F);

        public IBrush QrLight { get; init; } = Solid(0xFF, 0xFF, 0xFF);

        /// <summary>A barcode's bars and stock: a pair of their own, since a barcode is routinely printed in a brand colour.</summary>
        public IBrush BarcodeDark { get; init; } = Solid(0x0B, 0x0B, 0x0F);

        public IBrush BarcodeLight { get; init; } = Solid(0xFF, 0xFF, 0xFF);

        /// <summary>Distinct, saturated colours a chart takes in turn — saturated enough to read on a light surface or a dark one.</summary>
        public IReadOnlyList<IBrush> Series { get; init; } = DefaultSeries;

        /// <summary>
        /// The colours a chemical structure draws its elements in, by symbol — nitrogen blue, oxygen red, sulfur yellow, the halogens green —
        /// mid-tones, since a structure is read by its colours on a light page and a dark one alike.
        /// </summary>
        public IReadOnlyDictionary<string, IBrush> Elements { get; init; } = DefaultElements;

        /// <summary>The colours a theme pins C4's levels to — each null where it pins none, and C4 grades from the accent instead.</summary>
        public IBrush? C4Person { get; init; }
        public IBrush? C4System { get; init; }
        public IBrush? C4Container { get; init; }
        public IBrush? C4Component { get; init; }
        public IBrush? C4External { get; init; }
        public IBrush? C4Boundary { get; init; }
        public IBrush? C4DeploymentNode { get; init; }
    }

    private static readonly IReadOnlyList<IBrush> DefaultSeries =
    [
        Solid(0x4F, 0x8E, 0xF7), // blue
        Solid(0xFF, 0x6B, 0x6B), // red
        Solid(0x4E, 0xCB, 0x71), // green
        Solid(0xFF, 0xD0, 0x60), // amber
        Solid(0xA0, 0x60, 0xFF), // purple
        Solid(0xFF, 0x9F, 0x43), // orange
        Solid(0x48, 0xDB, 0xFB), // cyan
        Solid(0xFF, 0x6B, 0xB5), // pink
        Solid(0x1D, 0xD1, 0xA1), // teal
        Solid(0xFE, 0xCA, 0x57), // yellow
    ];

    private static readonly IReadOnlyDictionary<string, IBrush> DefaultElements = new Dictionary<string, IBrush>
    {
        ["N"] = Solid(0x3B, 0x82, 0xF6), // blue
        ["O"] = Solid(0xEF, 0x44, 0x44), // red
        ["S"] = Solid(0xCA, 0x8A, 0x04), // yellow
        ["P"] = Solid(0xEA, 0x58, 0x0C), // orange
        ["F"] = Solid(0x22, 0xA3, 0x4A), // green
        ["Cl"] = Solid(0x22, 0xA3, 0x4A), // green
        ["Br"] = Solid(0xB4, 0x53, 0x09), // brown
        ["I"] = Solid(0x93, 0x33, 0xEA), // purple
        ["B"] = Solid(0xDB, 0x27, 0x77), // pink
        ["Si"] = Solid(0xA1, 0x62, 0x07), // ochre
        ["Se"] = Solid(0xCA, 0x8A, 0x04), // yellow
    };

    private static readonly Inks DarkInks = new()
    {
        Text = Solid(0xE8, 0xEA, 0xF2),
        TextMuted = Solid(0x78, 0x80, 0xA0),
        Accent = Solid(0x4F, 0x8E, 0xF7),
        Heading = Solid(0xA8, 0xD4, 0xFF),
        DefTerm = Solid(0xD0, 0xE8, 0xFF),
        Citation = Solid(0xC8, 0xA8, 0xFF),
        Marked = Solid(0x55, 0xFF, 0xD0, 0x60),
        Success = Solid(0x4E, 0xCB, 0x71),
        Warning = Solid(0xF5, 0x9E, 0x0B),
        Danger = Solid(0xFF, 0x6B, 0x6B),
        Important = Solid(0xC8, 0xA8, 0xFF),
        CodeBg = Solid(0x08, 0x0C, 0x16),
        CodeBorder = Solid(0x2A, 0x30, 0x47),
        QuoteBg = Solid(0x2A, 0x30, 0x47),
        Hr = Solid(0x2A, 0x30, 0x47),
        TableBorder = Solid(0x3A, 0x42, 0x5C),
        TableHeaderBg = Solid(0x1E, 0x24, 0x38),
        TableAltRowBg = Solid(0x11, 0x15, 0x22),
        FigureBorder = Solid(0x3A, 0x42, 0x5C),
        FigureBg = Solid(0x11, 0x15, 0x22),
        FooterBg = Solid(0x11, 0x15, 0x22),
    };

    private static readonly Inks LightInks = new()
    {
        Text = Solid(0x1F, 0x1F, 0x23),
        TextMuted = Solid(0x5C, 0x5F, 0x66),
        Accent = Solid(0x18, 0x57, 0xC0),
        Heading = Solid(0x16, 0x33, 0x5E),
        DefTerm = Solid(0x16, 0x33, 0x5E),
        Citation = Solid(0x6A, 0x1B, 0x9A),
        Marked = Solid(0x66, 0xFF, 0xE0, 0x60),
        Success = Solid(0x1E, 0x7E, 0x4A),
        Warning = Solid(0xB4, 0x6A, 0x00),
        Danger = Solid(0xC0, 0x2A, 0x2A),
        Important = Solid(0x6A, 0x1B, 0x9A),
        CodeBg = Solid(0x18, 0x00, 0x00, 0x00),
        CodeBorder = Solid(0x33, 0x00, 0x00, 0x00),
        QuoteBg = Solid(0x12, 0x00, 0x00, 0x00),
        Hr = Solid(0x33, 0x00, 0x00, 0x00),
        TableBorder = Solid(0x40, 0x00, 0x00, 0x00),
        TableHeaderBg = Solid(0x1F, 0x00, 0x00, 0x00),
        TableAltRowBg = Solid(0x0E, 0x00, 0x00, 0x00),
        FigureBorder = Solid(0x33, 0x00, 0x00, 0x00),
        FigureBg = Solid(0x10, 0x00, 0x00, 0x00),
        FooterBg = Solid(0x10, 0x00, 0x00, 0x00),
    };

    /// <summary>A style of <paramref name="inks"/>, in the medium of the thread that asks — whose inks and faces any thread may draw.</summary>
    private static LayoutStyle Made(Inks inks)
    {
        var medium = AvaloniaMedium.OnThisThread;
        LayoutInk Ink(IBrush brush) => medium.Ink(brush);

        return new LayoutStyle((family, weight, italic) =>
            medium.Face(Typefaces.Of(Typefaces.Family(family), (FontWeight)weight, italic ? FontStyle.Italic : FontStyle.Normal)))
        {
            Text = Ink(inks.Text),
            TextMuted = Ink(inks.TextMuted),
            Accent = Ink(inks.Accent),
            Heading = Ink(inks.Heading),
            DefTerm = Ink(inks.DefTerm),
            Citation = Ink(inks.Citation),
            Marked = Ink(inks.Marked),
            Success = Ink(inks.Success),
            Warning = Ink(inks.Warning),
            Danger = Ink(inks.Danger),
            Important = Ink(inks.Important),
            CodeBg = Ink(inks.CodeBg),
            CodeBorder = Ink(inks.CodeBorder),
            QuoteBg = Ink(inks.QuoteBg),
            Hr = Ink(inks.Hr),
            TableBorder = Ink(inks.TableBorder),
            TableHeaderBg = Ink(inks.TableHeaderBg),
            TableAltRowBg = Ink(inks.TableAltRowBg),
            FigureBg = Ink(inks.FigureBg),
            FigureBorder = Ink(inks.FigureBorder),
            FooterBg = Ink(inks.FooterBg),
            QrDark = Ink(inks.QrDark),
            QrLight = Ink(inks.QrLight),
            BarcodeDark = Ink(inks.BarcodeDark),
            BarcodeLight = Ink(inks.BarcodeLight),
            Series = [.. inks.Series.Select(Ink)],
            Elements = inks.Elements.ToDictionary(element => element.Key, element => Ink(element.Value)),
            Swatches = Swatched,
            C4Person = inks.C4Person is { } person ? Ink(person) : null,
            C4System = inks.C4System is { } system ? Ink(system) : null,
            C4Container = inks.C4Container is { } container ? Ink(container) : null,
            C4Component = inks.C4Component is { } component ? Ink(component) : null,
            C4DeploymentNode = inks.C4DeploymentNode is { } node ? Ink(node) : null,
            C4External = inks.C4External is { } external ? Ink(external) : null,
            C4Boundary = inks.C4Boundary is { } boundary ? Ink(boundary) : null,
            Syntax = kind => SyntaxTokenMap.ResourceKey(kind) is { } key && Resource(key) is IBrush brush ? medium.Ink(brush) : null,
            TextFont = TextFont,
            MonoFont = MonoFont,
            IconFace = medium.Face(new Typeface(IconFonts.FluentFont, FontStyle.Normal, FontWeight.Normal, FontStretch.Normal)),
            Says = Str.Get,
        };
    }

    /// <summary>
    /// The app's shared swatch bank (<see cref="SwatchPalette"/>) as the theme tunes it now, each under its key without the word every key
    /// starts with — and every one of them still, in grey, where there is no application to resolve them against, as in a test.
    /// </summary>
    private static IReadOnlyList<LayoutSwatch> Swatched() =>
    [
        .. SwatchPalette.Keys.Select(key => new LayoutSwatch(key[(key.IndexOf('.') + 1)..], SwatchPalette.HueName(key),
                                                             Resource(key) is ISolidColorBrush { Color: var shade }
                                                                 ? new LayoutColor(shade.A, shade.R, shade.G, shade.B)
                                                                 : LayoutColors.Gray)),
    ];

    private static IBrush Solid(byte r, byte g, byte b) => Solid(0xFF, r, g, b);

    private static IBrush Solid(byte a, byte r, byte g, byte b) => new ImmutableSolidColorBrush(Color.FromArgb(a, r, g, b));
}
