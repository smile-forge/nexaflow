using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

using Nexaflow.IO.Common.Shell;
using Nexaflow.Localization;
using Nexaflow.Shell.Themes;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Shell.ViewModels;

/// <summary>
/// The Shell section of Options and the setup wizard: the choices on screen, compared whole against those last saved, and saved
/// into the config it was made over. Every choice applies live — the theme, the battery policy, the text size and the safety log
/// all follow at once (<see cref="ShellAppearance"/>); only a language change needs the window rebuilt, which Options does.
/// </summary>
public sealed partial class ShellConfigViewModel : ObservableObject
{
    /// <summary>Every theme: the invariant name the config stores, beside the name it is shown by.</summary>
    public IReadOnlyList<ThemeChoice> ThemeOptions { get; } =
        [.. Enum.GetValues<ThemeOption>().Select(t => new ThemeChoice(t.ToString(), ThemeChoice.Shown(t)))];

    /// <summary>The installed language packs, read from their file names (nothing is loaded to list them).</summary>
    public IReadOnlyList<LanguageInfo> LanguageOptions { get; }

    /// <summary>The config the page shows, which <see cref="Apply"/> saves the choices into.</summary>
    public ShellConfig Config { get; }

    /// <summary>Sizes offered for <see cref="TextFontSize"/>. A fixed list rather than a spinner over the whole clamped range: every
    /// step here is one a reader would actually pick, and the large end is coarse because a point either way stops mattering once
    /// the text is that big.</summary>
    public IReadOnlyList<double> TextSizeOptions { get; } = [9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 24, 28, 32];

    /// <summary>How long a workspace left may stay ready, offered for <see cref="DormantWorkspaceMinutes"/>: steps a person moving
    /// between tasks would pick, from closing it at once to an hour.</summary>
    public IReadOnlyList<DormancyOption> DormancyOptions { get; } =
    [
        new(0, Str.Get("Shell.Options.Shell.DormantEndAtOnce")),
        new(1, Str.Get("Shell.Options.Shell.DormantOneMinute")),
        .. new[] { 5, 15, 30, 60 }.Select(minutes => new DormancyOption(minutes, Str.Format("Shell.Options.Shell.DormantMinutesFormat", minutes))),
    ];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private ThemeChoice _selectedTheme;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private LanguageInfo _selectedLanguage;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private double _textFontSize;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private bool _compactView;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private bool _prestartAtLogin;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private bool _keepWindowReady;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private DormancyOption _selectedDormancy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private bool _disableAnimationsOnBattery;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private bool _enhancedAiProtection;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChanges))] private bool _safetyLogging;
    [ObservableProperty] private IReadOnlyList<Color> _swatches = [];

    public ThemeOption Theme    => Enum.Parse<ThemeOption>(SelectedTheme.Value);
    public string      Language => SelectedLanguage.Code;

    /// <summary>Every choice the page saves, as one value, so the page and its saved state compare whole.</summary>
    private readonly record struct Choices(
        string Theme, string Language, double TextFontSize, bool CompactView, bool PrestartAtLogin, bool KeepWindowReady, int DormantWorkspaceMinutes,
        bool DisableAnimationsOnBattery, bool EnhancedAiProtection, bool SafetyLogging);

    private Choices Current => new(SelectedTheme.Value, SelectedLanguage.Code, TextFontSize, CompactView, PrestartAtLogin, KeepWindowReady,
                                   SelectedDormancy.Minutes, DisableAnimationsOnBattery, EnhancedAiProtection, SafetyLogging);

    // What the page last saved, or opened on — taken after the language and size were snapped onto offered values, since a config
    // the page had to normalise is not an edit the user made.
    private Choices _saved;

    /// <summary>True while any choice differs from the one last saved.</summary>
    public bool HasChanges => Current != _saved;

    private readonly SessionLogProvider _sessionLog;
    private readonly ShellAppearance _appearance;

    private readonly ILoginStartup _loginStartup;

    /// <param name="cfg">The config the page shows and saves into.</param>
    /// <param name="language">The session's UI language, whose installed packs the picker offers.</param>
    /// <param name="sessionLog">The session's log, which the safety-logging choice opens and closes as it is applied.</param>
    /// <param name="appearance">How windows look, which the theme, battery and size choices apply to as they are saved.</param>
    /// <param name="loginStartup">The sign-in entry the start-at-login toggle writes.</param>
    public ShellConfigViewModel(ShellConfig cfg, LanguageManager language, SessionLogProvider sessionLog, ShellAppearance appearance,
                                ILoginStartup loginStartup)
    {
        Config          = cfg;
        _loginStartup   = loginStartup;
        _sessionLog     = sessionLog;
        _appearance     = appearance;
        LanguageOptions = language.Available;

        _selectedTheme = ThemeOptions.First(t => t.Value == cfg.Theme.ToString());
        // As a code the list offers, so the picker shows a selection: the "English" an older build stored, or a language whose pack
        // has since been removed, both open on English — which is what the app is running in.
        var configured    = LanguageManager.Normalize(cfg.Language);
        _selectedLanguage = LanguageOptions.FirstOrDefault(l => l.Code == configured)
                            ?? LanguageOptions.First(l => l.Code == LanguageManager.FallbackCode);
        // Snapped onto an offered size so the picker shows a selection: a config carrying 13.5 (or anything off-list, including a
        // value a future build offered) would otherwise open blank and, once touched, silently become whichever size the user
        // happened to click past.
        _textFontSize               = NearestOfferedSize(cfg.TextFontSize);
        _compactView                = cfg.CompactView;
        _prestartAtLogin            = cfg.PrestartAtLogin;
        _keepWindowReady            = cfg.KeepWindowReady;
        // Snapped onto an offered time, as the size is, so the picker shows a selection.
        _selectedDormancy           = DormancyOptions.MinBy(o => Math.Abs(o.Minutes - cfg.DormantWorkspaceMinutes))!;
        _disableAnimationsOnBattery = cfg.DisableAnimationsOnBattery;
        _enhancedAiProtection       = cfg.EnhancedAiProtection;
        _safetyLogging              = cfg.SafetyLogging;
        _saved                      = Current;
        _swatches                   = appearance.Themes.Swatches(cfg.Theme);
    }

    partial void OnSelectedThemeChanged(ThemeChoice value)
    {
        if (Enum.TryParse<ThemeOption>(value.Value, out var theme))
            Swatches = _appearance.Themes.Swatches(theme);
    }

    /// <summary>
    /// Saves the choices into the config and applies them: the login start-up entry, how windows look, and the safety log — live;
    /// the AI host's log follows the next time the host starts.
    /// </summary>
    public void Apply()
    {
        var cfg = Config;
        cfg.Theme                      = Theme;
        cfg.Language                   = Language;
        cfg.TextFontSize               = TextFontSize;
        cfg.CompactView                = CompactView;
        cfg.PrestartAtLogin            = PrestartAtLogin;
        cfg.KeepWindowReady            = KeepWindowReady;
        cfg.DormantWorkspaceMinutes    = SelectedDormancy.Minutes;
        cfg.DisableAnimationsOnBattery = DisableAnimationsOnBattery;
        cfg.EnhancedAiProtection       = EnhancedAiProtection;
        cfg.SafetyLogging              = SafetyLogging;

        // The login Run entry follows the toggle (it takes effect next login).
        _loginStartup.Set(PrestartAtLogin);

        _appearance.Apply(cfg);
        _sessionLog.Apply(SafetyLogging);

        _saved = Current;
        OnPropertyChanged(nameof(HasChanges));
    }

    /// <summary>The offered size closest to <paramref name="size"/>, after clamping it into the range <see cref="TextTypography"/>
    /// will accept.</summary>
    private double NearestOfferedSize(double size)
    {
        var clamped = TextTypography.Clamp(size);
        var nearest = TextSizeOptions[0];
        foreach (var option in TextSizeOptions)
            if (Math.Abs(option - clamped) < Math.Abs(nearest - clamped))
                nearest = option;
        return nearest;
    }
}

/// <summary>A time a workspace left may stay ready, as the Shell page offers it. Read aloud — by a screen reader, by UI
/// Automation — as its label.</summary>
public sealed record DormancyOption(int Minutes, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One theme the picker offers: <paramref name="Value"/> is what is saved, <paramref name="Display"/> what is read.</summary>
public sealed record ThemeChoice(string Value, string Display)
{
    public override string ToString() => Display;

    /// <summary>A theme's name in the window's language.</summary>
    public static string Shown(ThemeOption theme) => theme switch
    {
        ThemeOption.Dark      => Str.Get("Shell.Theme.Dark"),
        ThemeOption.Light     => Str.Get("Shell.Theme.Light"),
        ThemeOption.Ocean     => Str.Get("Shell.Theme.Ocean"),
        ThemeOption.Sunny     => Str.Get("Shell.Theme.Sunny"),
        ThemeOption.Arctic    => Str.Get("Shell.Theme.Arctic"),
        ThemeOption.Desert    => Str.Get("Shell.Theme.Desert"),
        ThemeOption.Gothic    => Str.Get("Shell.Theme.Gothic"),
        ThemeOption.Nature    => Str.Get("Shell.Theme.Nature"),
        ThemeOption.Flowers   => Str.Get("Shell.Theme.Flowers"),
        ThemeOption.Sandstone => Str.Get("Shell.Theme.Sandstone"),
        _                     => theme.ToString(),
    };
}
