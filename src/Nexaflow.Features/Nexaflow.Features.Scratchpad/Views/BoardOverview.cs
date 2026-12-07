using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using Nexaflow.Features.Scratchpad.ViewModels;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Features.Scratchpad.Views;

/// <summary>
/// What the board's overview shows, and where the board is. The board has no size of its own — it is wherever its notes happen to be, its
/// origin negative as soon as one is dragged up and left — so this follows every note as it moves, grows or changes colour, tells the surface
/// the extent they cover, and draws each one on the overview in its own paper, from the same theme tokens the notes are painted with.
/// </summary>
internal sealed class BoardOverview : IPanZoomOverview, IDisposable
{
    private readonly PanZoomSurface _surface;
    private readonly ObservableCollection<PostItViewModel> _notes;
    private readonly HashSet<PostItViewModel> _followed = [];

    public BoardOverview(PanZoomSurface surface, ObservableCollection<PostItViewModel> notes)
    {
        _surface = surface;
        _notes   = notes;

        _notes.CollectionChanged += OnNotesChanged;
        _surface.ActualThemeVariantChanged += OnThemeChanged;
        Follow(_notes);
        Moved();
    }

    public event EventHandler? Changed;

    public void Draw(DrawingContext context, OverviewPlacement placement)
    {
        foreach (var note in _notes)
        {
            if (Paper(note.Color) is { } paper)
                context.FillRectangle(paper, placement.Of(new Rect(note.X, note.Y, note.Width, note.Height)));
        }
    }

    /// <summary>The paper a note of <paramref name="color"/> is painted with, as the theme in force has it.</summary>
    private IBrush? Paper(string color) =>
        _surface.TryFindResource($"PostIt.{color}.Fill", _surface.ActualThemeVariant, out var found) ? found as IBrush : null;

    private void OnNotesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var note in _followed) note.PropertyChanged -= OnNoteChanged;
            _followed.Clear();
            Follow(_notes);
        }
        else
        {
            if (e.OldItems is { } gone)
                foreach (PostItViewModel note in gone)
                    if (_followed.Remove(note)) note.PropertyChanged -= OnNoteChanged;
            if (e.NewItems is { } come) Follow(come.Cast<PostItViewModel>());
        }
        Moved();
    }

    private void Follow(IEnumerable<PostItViewModel> notes)
    {
        foreach (var note in notes)
            if (_followed.Add(note)) note.PropertyChanged += OnNoteChanged;
    }

    private void OnNoteChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PostItViewModel.X):
            case nameof(PostItViewModel.Y):
            case nameof(PostItViewModel.Width):
            case nameof(PostItViewModel.Height):
                Moved();
                break;
            case nameof(PostItViewModel.Color):
                Changed?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The notes cover another part of the board: the surface reckons against it, and the overview draws them where they now are.</summary>
    private void Moved()
    {
        _surface.Extent = PanZoomGeometry.Bounds(_notes.Select(n => (n.X, n.Y, n.Width, n.Height)));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _notes.CollectionChanged -= OnNotesChanged;
        _surface.ActualThemeVariantChanged -= OnThemeChanged;
        foreach (var note in _followed) note.PropertyChanged -= OnNoteChanged;
        _followed.Clear();
    }
}
