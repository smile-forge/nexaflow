using System.ComponentModel;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Nexaflow.Features.Git.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Git.Views;

/// <summary>
/// Draws a <see cref="GitViewletViewModel"/>: the Git bar over a repository folder. Everything it shows or does is bound to the
/// view-model; what is here is what is not state — reading the repository each time the bar is shown, and the outcome line's
/// fade, which holds the outcome for a few seconds and then lets it go, starting over whenever a new one is reported.
/// </summary>
[ViewFor(typeof(GitViewletViewModel))]
public partial class GitViewletView : UserControl
{
    /// <summary>How long an outcome stays fully readable before it starts to fade.</summary>
    private static readonly TimeSpan ResultHeld = TimeSpan.FromSeconds(3.5);

    /// <summary>How long the fade takes.</summary>
    private static readonly TimeSpan ResultFading = TimeSpan.FromSeconds(1.5);

    /// <summary>Held at full strength, then faded out; when it ends the line goes back to its own opacity and is hidden.</summary>
    private static readonly Animation ResultFade = new()
    {
        Duration = ResultHeld + ResultFading,
        FillMode = FillMode.None,
        Children =
        {
            new KeyFrame { Cue = new Cue(0d), Setters = { new Setter(OpacityProperty, 1d) } },
            new KeyFrame { Cue = new Cue(ResultHeld / (ResultHeld + ResultFading)), Setters = { new Setter(OpacityProperty, 1d) } },
            new KeyFrame { Cue = new Cue(1d), Setters = { new Setter(OpacityProperty, 0d) } },
        },
    };

    private readonly GitViewletViewModel? _model;
    private CancellationTokenSource? _fading;

    public GitViewletView() => InitializeComponent();

    internal GitViewletView(GitViewletViewModel model) : this()
    {
        _model      = model;
        DataContext = model;
        model.PropertyChanged += OnModelPropertyChanged;
    }

    /// <summary>Shown again — the folder opened, or the browser came back to it: the repository is read afresh.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is not null) _ = _model.RefreshAsync();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GitViewletViewModel.ActionResult)) _ = ShowActionResultAsync();
    }

    /// <summary>Shows the outcome now reported and fades it away, cutting short the fade of any earlier one.</summary>
    private async Task ShowActionResultAsync()
    {
        _fading?.Cancel();
        _fading = null;

        if (string.IsNullOrEmpty(_model?.ActionResult))
        {
            ActionResultText.IsVisible = false;
            return;
        }

        var fading = _fading = new CancellationTokenSource();
        ActionResultText.IsVisible = true;

        await ResultFade.RunAsync(ActionResultText, fading.Token);

        if (fading.IsCancellationRequested) return;
        ActionResultText.IsVisible = false;
        _fading = null;
    }
}
