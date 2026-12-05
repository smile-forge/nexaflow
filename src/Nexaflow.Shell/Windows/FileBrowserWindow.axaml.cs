using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Services;
using Nexaflow.Shell.Themes;
using Nexaflow.Visuals.Avalonia.Common.Layout;

namespace Nexaflow.Shell.Windows;

/// <summary>
/// The shell's themed file picker: This PC's places as a tree, read as each folder is opened. It opens one file, ticks several, or
/// — as a Save As — takes a name and says what writing it would mean: the file it makes, the room it takes, and what it replaces.
/// </summary>
public partial class FileBrowserWindow : Window
{
    private readonly FileBrowserViewModel _viewModel;
    private readonly IReadOnlyList<string>? _extensions;

    /// <summary>The files ticked, when choosing several; null when choosing one.</summary>
    private readonly List<FileNodeViewModel>? _ticked;

    /// <summary>What a save can be written as; the one chosen is <see cref="_chosen"/>. Empty for an open.</summary>
    private IReadOnlyList<SaveFileType> _types = [];

    private int _chosen;
    private bool _saving;
    private long _bytes;
    private string? _folder;

    /// <summary>The file chosen, or the file a save would write; null until there is one.</summary>
    public string? SelectedPath { get; private set; }

    /// <summary>What an Open choosing several answers: the files ticked, in the order they were ticked, or else the one selected.</summary>
    public IReadOnlyList<string> SelectedPaths =>
        _ticked is { Count: > 0 } ticked ? [.. ticked.Select(node => node.FullPath)]
        : SelectedPath is { } one        ? [one]
        : [];

    public FileBrowserWindow() : this(null) { }

    public FileBrowserWindow(IReadOnlyList<string>? extensions, WorkspaceRuntime? workspace = null, bool several = false)
    {
        InitializeComponent();
        ShellTextOptions.ApplyTo(this);
        _extensions = extensions;
        if (several)
        {
            _ticked          = [];
            ChoiceLabel.Text = Str.Get("Shell.Picker.FilesLabel");
        }
        DataContext = _viewModel = new FileBrowserViewModel(extensions, workspace, ticked: several ? OnTicked : null);
        HeaderText.Text = several ? Str.Get("Shell.Picker.SelectFiles")
                        : extensions is { Count: > 0 }
                            ? Str.Format("Shell.Picker.SelectFileOfFormat", string.Join(", ", extensions.Select(ext => "*" + ext)))
                            : Str.Get("Shell.Picker.SelectFile");
    }

    /// <summary>Asks for a file over <paramref name="owner"/>; the file chosen, or null when cancelled.</summary>
    /// <param name="extensions">The extensions offered (".exe"); null or empty offers any file.</param>
    public static async Task<string?> PickAsync(Window owner, string? initialPath = null, IReadOnlyList<string>? extensions = null,
                                                WorkspaceRuntime? workspace = null)
    {
        var picker = new FileBrowserWindow(extensions, workspace);
        // The dialog draws first and opens onto the file after: reading the way there can take a moment.
        picker.Opened += async (_, _) => await picker.NavigateToAsync(initialPath);
        return await picker.ShowDialog<bool>(owner) ? picker.SelectedPath : null;
    }

    /// <summary>Asks for one file or several — a tick beside each — over <paramref name="owner"/>; empty when cancelled.</summary>
    public static async Task<IReadOnlyList<string>> PickManyAsync(Window owner, string? initialPath = null,
                                                                  IReadOnlyList<string>? extensions = null, WorkspaceRuntime? workspace = null)
    {
        var picker = new FileBrowserWindow(extensions, workspace, several: true);
        picker.Opened += async (_, _) => await picker.NavigateToAsync(initialPath);
        return await picker.ShowDialog<bool>(owner) ? picker.SelectedPaths : [];
    }

    /// <summary>Asks, as a Save As, for the file to write; null when cancelled.</summary>
    /// <param name="types">What the file can be written as, the first offered first; more than one is a choice.</param>
    /// <param name="bytes">How many bytes are about to be written, or 0 where the caller cannot say before it runs. It buys the reader a
    /// size, a free-space check and a warning over a file already there.</param>
    public static async Task<string?> PickSaveAsync(Window owner, string suggestedName, IReadOnlyList<SaveFileType> types,
                                                    string? initialPath = null, long bytes = 0, WorkspaceRuntime? workspace = null)
    {
        IReadOnlyList<string> extensions = [.. types.Select(type => type.Extension)];
        var picker = new FileBrowserWindow(extensions.Count > 0 ? extensions : null, workspace);

        var start = SavePicking.Start(initialPath, extensions);
        picker.Opened += async (_, _) => await picker.NavigateToAsync(start);
        picker.Saving(suggestedName, types, start, bytes);

        return await picker.ShowDialog<bool>(owner) ? picker.SelectedPath : null;
    }

    // ── Choosing several ──────────────────────────────────────────────────

    /// <summary>A file ticked or unticked: the footer names the files ticked, and OK takes them.</summary>
    private void OnTicked(FileNodeViewModel node)
    {
        if (_ticked is null) return;
        if (node.IsTicked) { if (!_ticked.Contains(node)) _ticked.Add(node); }
        else _ticked.Remove(node);
        ShowChoice();
    }

    /// <summary>The footer and OK for an Open: the files ticked, or else the one file selected.</summary>
    private void ShowChoice()
    {
        if (_ticked is { Count: > 0 } ticked)
        {
            SelectedPathText.Text = ticked.Count == 1
                ? ticked[0].FullPath
                : Str.Format("Shell.Picker.Ticked", ticked.Count, string.Join(", ", ticked.Select(node => node.DisplayName)));
            OkButton.IsEnabled = true;
            return;
        }
        SelectedPathText.Text = SelectedPath ?? string.Empty;
        OkButton.IsEnabled    = SelectedPath is not null;
    }

    /// <summary>Space ticks the file selected, when choosing several.</summary>
    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || FileTree.SelectedItem is not FileNodeViewModel { CanTick: true } node) return;
        node.IsTicked = !node.IsTicked;
        e.Handled     = true;
    }

    // ── Saving ────────────────────────────────────────────────────────────

    /// <summary>Turns the browser into a Save As: a name to edit, what to write it as where there is a choice, the file it would
    /// write, and what writing it would mean.</summary>
    private void Saving(string suggested, IReadOnlyList<SaveFileType> types, string folder, long bytes)
    {
        _saving = true;
        _bytes  = bytes;
        _folder = folder;
        _types  = types;
        _chosen = 0;

        HeaderText.Text = Str.Get("Shell.Picker.SaveAs");
        SubText.Text    = types.Count == 1 && types[0].Extension.TrimStart('.') is { Length: > 0 } kind
                              ? Str.Format("Shell.Picker.SaveWhereFormat", kind.ToUpperInvariant())
                              : Str.Get("Shell.Picker.SaveWhere");

        SubText.IsVisible  = true;
        SaveFoot.IsVisible = true;
        OpenFoot.IsVisible = false;

        // One kind of file is said beside the name; several are a choice there, the first chosen.
        ExtText.Text             = types.Count == 1 ? types[0].Extension : string.Empty;
        ExtText.IsVisible        = types.Count <= 1;
        TypeChoice.IsVisible     = types.Count > 1;
        TypeChoice.ItemsSource   = types.Count > 1 ? types.Select(type => Str.Format("Shell.Picker.TypeFormat", type.Name, type.Extension)).ToList() : null;
        TypeChoice.SelectedIndex = types.Count > 1 ? 0 : -1;

        // The stem is what a reader retypes; the extension is the caller's and goes back on whatever they leave.
        NameBox.Text = Stem(suggested);
        Weigh();

        Opened += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void OnTypeChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (!_saving || TypeChoice.SelectedIndex < 0) return;
        _chosen = TypeChoice.SelectedIndex;
        Weigh();
    }

    private string Stem(string name) =>
        _types.FirstOrDefault(type => name.EndsWith(type.Extension, StringComparison.OrdinalIgnoreCase)) is { } named
            ? name[..^named.Extension.Length]
            : name;

    /// <summary>Works the folder showing and the name typed into the file that would be written, and says what writing it would
    /// cost. Runs on every keystroke and every move through the tree.</summary>
    private void Weigh()
    {
        if (SavePicking.Named(_folder, NameBox.Text, _extensions, _types.Count > 0 ? _types[_chosen].Extension : null) is not { } target)
        {
            SelectedPath       = null;
            WhereText.Text     = Str.Get("Shell.Picker.PickAFolder");
            RoomText.Text      = string.Empty;
            FlagText.IsVisible = false;
            OkButton.IsEnabled = false;
            OkButton.Content   = Str.Get("Shell.Picker.Save");
            OkButton.Classes.Set("warning", false);
            return;
        }

        var room = SaveRoom.For(target, _bytes);

        SelectedPath       = room.Target;
        WhereText.Text     = room.Target;
        RoomText.Text      = Costing(room);
        OkButton.IsEnabled = room.Allowed;
        OkButton.Content   = room.Replaces ? Str.Get("Shell.Picker.Replace") : Str.Get("Shell.Picker.Save");
        OkButton.Classes.Set("warning", room.Replaces && room.Allowed);

        var (flag, tone) = Warning(room);
        FlagText.Text      = flag ?? string.Empty;
        FlagText.IsVisible = flag is not null;
        if (tone is not null) FlagText.Foreground = tone;
    }

    private static string Costing(SaveRoom room)
    {
        string?[] parts =
        [
            room.Bytes > 0 ? Str.Format("Shell.Picker.WritingFormat", SizeFormatter.FormatBytes(room.Bytes)) : null,
            room.Free is { } spare ? Str.Format("Shell.Picker.FreeFormat", SizeFormatter.FormatBytes(spare), Volume(room.Target)) : null,
        ];
        return string.Join("  ·  ", parts.Where(part => part is { Length: > 0 }));
    }

    /// <summary>What is wrong with this destination, or what the reader is about to lose by using it.</summary>
    private (string? Flag, IBrush? Tone) Warning(SaveRoom room)
    {
        if (!room.Fits)
            return (Str.Format("Shell.Picker.NoRoomFormat", Volume(room.Target), SizeFormatter.FormatBytes(room.Shortfall)), Tone("DangerBrush"));

        var stopped = room.Trouble switch
        {
            SaveTrouble.NoName        => Str.Get("Shell.Picker.TroubleNoName"),
            SaveTrouble.NotAPath      => Str.Get("Shell.Picker.TroubleNotAPath"),
            SaveTrouble.NoFolder      => Str.Get("Shell.Picker.TroubleNoFolder"),
            SaveTrouble.FolderRefused => Str.Get("Shell.Picker.TroubleFolderRefused"),
            SaveTrouble.FileReadOnly  => Str.Get("Shell.Picker.TroubleFileReadOnly"),
            SaveTrouble.FileInUse     => Str.Get("Shell.Picker.TroubleFileInUse"),
            SaveTrouble.FileRefused   => Str.Get("Shell.Picker.TroubleFileRefused"),
            _                         => null,
        };
        if (stopped is not null) return (stopped, Tone("DangerBrush"));

        return room.Replaces
            ? (Str.Format("Shell.Picker.ReplacingFormat", SizeFormatter.FormatBytes(room.Replacing ?? 0), When(room.LastWritten)), Tone("WarningBrush"))
            : (null, null);
    }

    private static string Volume(string target) => Path.GetPathRoot(target)?.TrimEnd('\\') ?? "";

    private static string When(DateTime? stamp)
    {
        if (stamp is not { } at) return "";
        var clock = at.ToString("t", CultureInfo.CurrentCulture);
        return (DateTime.Now.Date - at.Date).Days switch
        {
            0 => Str.Format("Shell.Picker.TodayAtFormat", clock),
            1 => Str.Format("Shell.Picker.YesterdayAtFormat", clock),
            _ => at.ToString("g", CultureInfo.CurrentCulture),
        };
    }

    private IBrush? Tone(string key) => this.TryFindResource(key, ActualThemeVariant, out var found) ? found as IBrush : null;

    private void OnNameChanged(object? sender, TextChangedEventArgs e)
    {
        if (_saving) Weigh();
    }

    // ── The tree ──────────────────────────────────────────────────────────

    /// <summary>Opens the tree down to <paramref name="initialPath"/> (a folder, or a file's folder), selects it — the file, when one
    /// was given — and scrolls it into view.</summary>
    private async Task NavigateToAsync(string? initialPath)
    {
        if (string.IsNullOrEmpty(initialPath)) return;
        try { initialPath = Path.GetFullPath(initialPath); } catch { return; }

        var targetIsFile = File.Exists(initialPath);
        var folder = targetIsFile ? Path.GetDirectoryName(initialPath) : initialPath;
        if (string.IsNullOrEmpty(folder)) return;

        var root = Path.GetPathRoot(folder)?.TrimEnd('\\');
        var node = _viewModel.Roots.FirstOrDefault(r => string.Equals(r.FullPath.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase));
        if (node is null) return;

        await node.LoadAsync();
        node.IsExpanded = true;
        var trail = new List<object> { node };

        var relative = Path.GetRelativePath(node.FullPath, folder);
        if (relative is not "." and not "")
        {
            foreach (var segment in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                var child = node.Children.FirstOrDefault(c => c.IsDirectory && string.Equals(c.DisplayName, segment, StringComparison.OrdinalIgnoreCase));
                if (child is null) break;
                await child.LoadAsync();
                child.IsExpanded = true;
                node = child;
                trail.Add(child);
            }
        }

        // The reader may have closed the dialog while the way was being read.
        if (!IsVisible) return;

        if (targetIsFile
            && node.Children.FirstOrDefault(c => !c.IsDirectory && string.Equals(c.FullPath, initialPath, StringComparison.OrdinalIgnoreCase)) is { } file)
        {
            file.IsSelected = true;
            VirtualTreeScroll.BringIntoView(FileTree, [.. trail, file]);
            return;
        }

        node.IsSelected = true;   // the folder highlighted; OK waits for a file
        VirtualTreeScroll.BringIntoView(FileTree, trail);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (FileTree.SelectedItem is not FileNodeViewModel { FullPath.Length: > 0 } node)
        {
            if (!_saving)
            {
                SelectedPath = null;
                ShowChoice();
            }
            return;
        }

        if (_saving)
        {
            // A folder is a destination. A file is a destination and a name too, since choosing one is choosing to replace it — and
            // the warning that then appears is the point of showing files here at all.
            _folder = node.IsDirectory ? node.FullPath : Path.GetDirectoryName(node.FullPath);
            if (!node.IsDirectory) NameBox.Text = Stem(node.DisplayName);
            Weigh();
            return;
        }

        // Open: only a file is an answer, never the folder holding it.
        SelectedPath = node.IsDirectory ? null : node.FullPath;
        ShowChoice();
    }

    private void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true) is not { DataContext: FileNodeViewModel { IsDirectory: false } node })
            return;

        // Saving: a double-click takes the file's name, and stops there. Confirming on the same gesture would overwrite it before the
        // reader had read the line telling them what they were replacing.
        if (_saving)
        {
            NameBox.Text = Stem(node.DisplayName);
            NameBox.Focus();
            NameBox.SelectAll();
            e.Handled = true;
            return;
        }

        // Choosing several, with some ticked already: a double-click ticks this one too rather than answering.
        if (_ticked is { Count: > 0 } && node.CanTick)
        {
            node.IsTicked = !node.IsTicked;
            e.Handled     = true;
            return;
        }

        if (!OkButton.IsEnabled) return;
        e.Handled = true;
        Close(true);
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
