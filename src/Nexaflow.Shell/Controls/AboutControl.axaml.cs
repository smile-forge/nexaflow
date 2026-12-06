using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;

using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;
using Nexaflow.Shell.Lifetime;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The About page of Options: the app's version and whether a newer release is offered (Check for updates / Update), the source,
/// the system components Nexaflow relies on, the bundled third-party notices (<c>Assets/ThirdPartyNotices.md</c>), and resetting
/// every setting. Draws an <see cref="AboutViewModel"/>, which carries the session's components and its update offer.
/// </summary>
[ViewFor(typeof(AboutViewModel))]
public partial class AboutControl : UserControl
{
    private static readonly Uri NoticesAsset = new($"avares://{typeof(AboutControl).Assembly.GetName().Name}/Assets/ThirdPartyNotices.md");

    /// <summary>What the page shows while it is on screen: its view-model, taken as it loads.</summary>
    private AboutViewModel? _model;

    /// <summary>The components the page lists while it is on screen: its view-model's.</summary>
    private ExternalDependencyRegistry? _dependencies;

    public AboutControl()
    {
        InitializeComponent();
        TextClipboarding.Offer(this);
    }

    /// <summary>The page drawing <paramref name="model"/>, as the view registry makes it.</summary>
    internal AboutControl(AboutViewModel model) : this() => DataContext = model;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        VersionText.Text     = Str.Format("Shell.About.VersionFormat", App.Version);
        NoticesView.Document = new EditedDocument(LoadNotices());

        _model = DataContext as AboutViewModel;
        Follow(_model?.Dependencies);

        // The startup check, a toast's Update or this page's own buttons can each move it on while the page is open.
        if (_model is { } model) model.Updates.Changed += OnUpdatesChanged;
        ShowUpdateStatus();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        Follow(null);
        if (_model is { } model) model.Updates.Changed -= OnUpdatesChanged;
        _model = null;
    }

    /// <summary>Lists <paramref name="dependencies"/> and follows its probes, letting go of the one followed before; nothing for null.</summary>
    private void Follow(ExternalDependencyRegistry? dependencies)
    {
        if (_dependencies is { } followed) followed.Updated -= OnComponentsUpdated;
        _dependencies = dependencies;
        if (dependencies is null) return;

        // The registry raises this after every probe, the ones Re-check starts included.
        dependencies.Updated += OnComponentsUpdated;
        ShowComponents();
        dependencies.StartProbe();
    }

    private void OnComponentsUpdated(object? sender, EventArgs e) => ShowComponents();

    /// <summary>The component list from the registry's latest probe — the first usually finishes after the page is on screen.</summary>
    private void ShowComponents()
    {
        if (_dependencies is not { } registry) return;
        var rows = registry.Reports.Select(r => new ComponentRow(r, ThemeBrush)).ToList();
        ComponentsList.ItemsSource = rows;

        var missing = registry.Reports.Count(r => r.IsBlocking);
        ComponentsSummary.Text = !registry.IsReady ? Str.Get("Shell.About.Checking")
            : missing > 0    ? Str.Format("Shell.About.MissingFormat", missing)
            : rows.Count > 0 ? Str.Get("Shell.About.AllPresent")
                             : string.Empty;

        // Opened for a real problem only, and never closed again: a later probe must not fight a user who opened it.
        if (missing > 0) ComponentsToggle.IsChecked = true;

        var empty = registry.IsReady && rows.Count == 0;
        ComponentsEmptyText.Text      = empty ? Str.Get("Shell.About.NoComponents") : string.Empty;
        ComponentsEmptyText.IsVisible = empty;
        RecheckButton.IsEnabled       = registry.IsReady;
    }

    /// <summary>The theme's brush named <paramref name="key"/>, or null on a theme that lacks it — About must still draw.</summary>
    private IBrush? ThemeBrush(string key)
        => this.TryFindResource(key, ActualThemeVariant, out var found) ? found as IBrush : null;

    private async void OnRecheckClick(object? sender, RoutedEventArgs e)
    {
        if (_dependencies is not { } registry) return;
        RecheckButton.IsEnabled = false;
        try { await registry.RefreshAsync(); }
        catch { /* the registry already reports a failed probe as Unknown; nothing to add here */ }
        finally { ShowComponents(); }
    }

    private void OnUpdatesChanged(object? sender, EventArgs e) => ShowUpdateStatus();

    /// <summary>Where this build stands against its newest release, and the one thing to do about it: Update while a release is
    /// offered, Check for updates otherwise — each disabled while either is under way.</summary>
    private void ShowUpdateStatus()
    {
        if (_model is not { } model) return;
        var status = model.Updates.Status;

        UpdateStatusText.Text = status.Stage switch
        {
            AppUpdateStage.Checking      => Str.Get("Shell.About.Updates.Checking"),
            AppUpdateStage.Current       => Str.Get("Shell.About.Updates.Current"),
            AppUpdateStage.Available     => Str.Format("Shell.About.Updates.AvailableFormat", status.Offer?.Version ?? string.Empty),
            AppUpdateStage.CheckFailed   => Str.Get("Shell.About.Updates.CheckFailed"),
            AppUpdateStage.Installing    => Str.Format("Shell.About.Updates.InstallingFormat", status.Offer?.Version ?? string.Empty),
            AppUpdateStage.InstallFailed => Str.Get("Shell.About.Updates.InstallFailed"),
            _                            => Str.Get("Shell.About.Updates.Unchecked"),
        };

        var tone = status.Stage switch
        {
            AppUpdateStage.Available                                   => "AccentBrush",
            AppUpdateStage.CheckFailed or AppUpdateStage.InstallFailed => "WarningBrush",
            _                                                          => "TextMutedBrush",
        };
        if (ThemeBrush(tone) is { } brush) UpdateStatusText.Foreground = brush;
        ToolTip.SetTip(UpdateStatusText, status.Failure);

        InstallUpdateButton.IsVisible = status.IsOffered;
        InstallUpdateButton.IsEnabled = status.CanInstall;
        CheckUpdatesButton.IsVisible  = !status.IsOffered;
        CheckUpdatesButton.IsEnabled  = status.CanCheck;
    }

    private void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        if (_model is { } model) _ = model.Updates.CheckAsync();
    }

    private void OnInstallUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_model is { } model) _ = model.Updates.InstallAsync();
    }

    private static string LoadNotices()
    {
        if (!AssetLoader.Exists(NoticesAsset)) return string.Empty;
        using var reader = new StreamReader(AssetLoader.Open(NoticesAsset));
        return reader.ReadToEnd();
    }

    /// <summary>Reset Config: confirmed in the session's window (<see cref="AboutViewModel.Shell"/>), then every setting is wiped and the
    /// app starts again.</summary>
    private void OnResetClick(object? sender, RoutedEventArgs e)
        => _model?.Shell?.ShowConfirmation(
            Str.Get("Shell.About.Reset.Ask"),
            Str.Get("Shell.About.Reset.AskBody"),
            () => ShellLifetime.Running?.ResetAndRestart(),
            () => { });
}
