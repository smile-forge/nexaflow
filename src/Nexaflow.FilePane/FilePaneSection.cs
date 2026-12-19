using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.FilePane;

/// <summary>
/// A heading in a pane's arranged list — "Today", "Less likely to matter" — over the rows an arrangement gathered beneath it,
/// shut or open. Drawn across the list and never selected; a press on it shuts or opens it
/// (<see cref="FilePaneListing.ToggleSection"/>).
/// </summary>
public sealed class FilePaneSection : IGridSection, INotifyPropertyChanged
{
    private string _heading = string.Empty;
    private IReadOnlyList<FilePaneItem> _rows = [];
    private bool _isOpen = true;

    internal FilePaneSection(string key) => Key = key;

    /// <summary>What the heading is known by from one reading of the place to the next.</summary>
    public string Key { get; }

    public string Heading => _heading;

    /// <summary>The rows beneath it, a stack standing for its files.</summary>
    public IReadOnlyList<FilePaneItem> Rows => _rows;

    /// <summary>How many of the place's rows it holds, a stack's files each counted.</summary>
    public string CountLabel => _rows.Sum(row => row is FilePaneStack stack ? stack.Members.Count : 1).ToString("N0", CultureInfo.CurrentCulture);

    public bool IsOpen => _isOpen;

    internal void Hold(string heading, IReadOnlyList<FilePaneItem> rows, bool open)
    {
        if (_heading != heading) { _heading = heading; Raise(nameof(Heading)); }
        if (!ReferenceEquals(_rows, rows)) { _rows = rows; Raise(nameof(Rows)); Raise(nameof(CountLabel)); }
        if (_isOpen != open) { _isOpen = open; Raise(nameof(IsOpen)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
