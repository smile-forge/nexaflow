using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Projects.Views;

/// <summary>
/// Draws an <see cref="AiSummaryViewletViewModel"/>: the AI summary over a folder. What is here is what only layout can say —
/// whether the summary is taller than the room the two-bar mode gives it, which is when the ··· that expands it shows — and
/// putting the caret at the end of the text when writing starts.
/// </summary>
[ViewFor(typeof(AiSummaryViewletViewModel))]
public partial class AiSummaryViewletView : UserControl
{
    private readonly AiSummaryViewletViewModel? _model;

    public AiSummaryViewletView() => InitializeComponent();

    public AiSummaryViewletView(AiSummaryViewletViewModel model) : this()
    {
        _model      = model;
        DataContext = model;
        ContentArea.SizeChanged += (_, _) => CheckOverflow();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is not null) _model.PropertyChanged += OnModelChanged;
        CheckOverflow();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AiSummaryViewletViewModel.IsEditing):
                if (_model is { IsEditing: true })
                    Dispatcher.UIThread.Post(() =>
                    {
                        EditBox.Focus();
                        EditBox.CaretIndex = EditBox.Text?.Length ?? 0;
                    }, DispatcherPriority.Input);
                CheckOverflow();
                break;

            case nameof(AiSummaryViewletViewModel.IsDoubleBar):
            case nameof(AiSummaryViewletViewModel.SavedText):
                CheckOverflow();
                break;
        }
    }

    /// <summary>Shows the ··· while the summary, read in the two-bar mode, is taller than the room it is given.</summary>
    private void CheckOverflow()
    {
        if (_model is not { IsEditing: false, IsDoubleBar: true })
        {
            OverflowButton.IsVisible = false;
            return;
        }

        SummaryText.Measure(new Size(Math.Max(0, ContentArea.Bounds.Width), double.PositiveInfinity));
        OverflowButton.IsVisible = SummaryText.DesiredSize.Height > ContentArea.Bounds.Height;
    }
}
