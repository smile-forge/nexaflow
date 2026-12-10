using System.ComponentModel;
using System.Globalization;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Services;
using Nexaflow.Shell.Themes;

namespace Nexaflow.Shell.Windows;

/// <summary>
/// The shell's file picker, over the shared file pane: This PC's places, the folder tree and what each folder holds, as far as the
/// caller's <see cref="FileReach"/> goes. It opens one file, chooses several — every file selected — or, as a Save As, takes a
/// name and says what writing it would mean: the file it makes, the room it takes, and what it replaces.
/// </summary>
public partial class FileBrowserWindow : Window
{
    private readonly PickerPane? _picker;
    private readonly IReadOnlyList<string>? _extensions;
    private readonly bool _several;

    /// <summary>What a save can be written as; the one chosen is <see cref="_chosen"/>. Empty for an open.</summary>
    private IReadOnlyList<SaveFileType> _types = [];

    private int _chosen;
    private bool _saving;
    private long _bytes;
    private string? _folder;

    /// <summary>The file chosen, or the file a save would write, as the runtime names it; null until there is one.</summary>
    private string? _selected;

    /// <summary>The files chosen when choosing several, as the runtime names them.</summary>
    private IReadOnlyList<string> _selectedMany = [];

    /// <summary>What the caller is answered with, once OK has been pressed.</summary>
    private IReadOnlyList<string> _answer = [];

    public FileBrowserWindow() => InitializeComponent();

    private FileBrowserWindow(IFileSystems fileSystems, IReadOnlyList<string>? extensions, FileReach reach, bool several) : this()
    {
        ShellTextOptions.ApplyTo(this);
        _extensions = extensions;
        _several    = several;
        _picker     = new PickerPane(fileSystems, reach, PickerPane.OfExtensions(extensions), Choose);
        PaneView.DataContext = _picker.Pane;
        _picker.Pane.PropertyChanged          += OnPaneChanged;
        _picker.Pane.Location.PropertyChanged += OnLocationChanged;

        if (several) ChoiceLabel.Text = Str.Get("Shell.Picker.FilesLabel");
        HeaderText.Text = several ? Str.Get("Shell.Picker.SelectFiles")
                        : extensions is { Count: > 0 }
                            ? Str.Format("Shell.Picker.SelectFileOfFormat", string.Join(", ", extensions.Select(ext => "*" + ext)))
                            : Str.Get("Shell.Picker.SelectFile");
    }

    /// <summary>Asks for a file over <paramref name="owner"/>; the file chosen, or null when cancelled.</summary>
    /// <param name="extensions">The extensions offered (".exe"); null or empty offers any file.</param>
    public static async Task<string?> PickAsync(Window owner, IFileSystems fileSystems, string? initialPath = null,
                                                IReadOnlyList<string>? extensions = null, FileReach reach = FileReach.Anywhere)
    {
        var picker = new FileBrowserWindow(fileSystems, extensions, reach, several: false);
        // The dialog draws first and opens onto the file after: reading the way there can take a moment.
        picker.Opened += async (_, _) => await picker.StartAsync(initialPath);
        return await picker.ShowDialog<bool>(owner) && picker._answer is [var one] ? one : null;
    }

    /// <summary>Asks for one file or several — every file selected — over <paramref name="owner"/>; empty when cancelled.</summary>
    public static async Task<IReadOnlyList<string>> PickManyAsync(Window owner, IFileSystems fileSystems, string? initialPath = null,
                                                                  IReadOnlyList<string>? extensions = null, FileReach reach = FileReach.Anywhere)
    {
        var picker = new FileBrowserWindow(fileSystems, extensions, reach, several: true);
        picker.Opened += async (_, _) => await picker.StartAsync(initialPath);
        return await picker.ShowDialog<bool>(owner) ? picker._answer : [];
    }

    /// <summary>Asks, as a Save As, for the file to write; null when cancelled.</summary>
    /// <param name="types">What the file can be written as, the first offered first; more than one is a choice.</param>
    /// <param name="bytes">How many bytes are about to be written, or 0 where the caller cannot say before it runs. It buys the reader a
    /// size, a free-space check and a warning over a file already there.</param>
    public static async Task<string?> PickSaveAsync(Window owner, IFileSystems fileSystems, string suggestedName,
                                                    IReadOnlyList<SaveFileType> types, string? initialPath = null, long bytes = 0,
                                                    FileReach reach = FileReach.Anywhere)
    {
        IReadOnlyList<string> extensions = [.. types.Select(type => type.Extension)];
        var picker = new FileBrowserWindow(fileSystems, extensions.Count > 0 ? extensions : null, reach, several: false);

        var start = SavePicking.Start(initialPath, extensions);
        picker.Opened += async (_, _) => await picker.StartAsync(start);
        picker.Saving(suggestedName, types, start, bytes);

        return await picker.ShowDialog<bool>(owner) && picker._answer is [var one] ? one : null;
    }

    /// <summary>Opens the pane where the caller asked, the file given selected.</summary>
    private async Task StartAsync(string? initialPath)
    {
        if (_picker is null) return;
        var file = await _picker.StartAsync(initialPath);
        // The reader may have closed the dialog while the way was being read.
        if (file is null || !IsVisible) return;
        PaneView.ShownList.SelectedItem = file;
        PaneView.ShownList.ScrollIntoView(file);
    }

    // ── Choosing ──────────────────────────────────────────────────────────

    /// <summary>The selection moved: an Open takes its files, never the folders holding them; a Save takes a file's name, since
    /// choosing one is choosing to replace it — and the warning that then appears is the point of showing files here at all.</summary>
    private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FilePaneModel.Selection) || _picker is null) return;
        var files = _picker.Pane.Selection.Where(row => !row.IsFolder && row.Place is null).ToList();

        if (_saving)
        {
            if (files is [var named]) NameBox.Text = Stem(named.ShownName);
            Weigh();
            return;
        }

        _selected     = files.Count == 1 ? files[0].Path : null;
        _selectedMany = _several ? [.. files.Select(row => row.Path)] : _selected is { } one ? [one] : [];
        ShowChoice(files);
    }

    /// <summary>A save's folder is the one the pane stands in.</summary>
    private void OnLocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FilePaneLocation.Folder) || !_saving || _picker is null) return;
        _folder = _picker.Pane.IsHome ? null : _picker.Pane.CurrentPath;
        Weigh();
    }

    /// <summary>The footer and OK for an Open: the files chosen.</summary>
    private void ShowChoice(IReadOnlyList<FilePaneItem> files)
    {
        SelectedPathText.Text = files.Count switch
        {
            0 => string.Empty,
            1 => Shown(files[0].Path),
            _ when _several => Str.Format("Shell.Picker.Ticked", files.Count, string.Join(", ", files.Select(row => row.ShownName))),
            _ => string.Empty,
        };
        OkButton.IsEnabled = _selectedMany.Count > 0;
    }

    /// <summary>Opening a file — a double-click, Enter — chooses it: an Open answers with it, a Save takes its name and stops there,
    /// since confirming on the same gesture would overwrite it before the reader had read what they were replacing.</summary>
    private bool Choose(FilePaneItem file)
    {
        if (_saving)
        {
            NameBox.Text = Stem(file.ShownName);
            NameBox.Focus();
            NameBox.SelectAll();
            return true;
        }

        // Choosing several, with others selected beside it: the double-click is one more of them, answered with the rest.
        if (!_several || !_selectedMany.Contains(file.Path))
        {
            _selected     = file.Path;
            _selectedMany = [file.Path];
        }
        _ = AnswerAsync();
        return true;
    }

    private string Shown(string path) => _picker?.Shown(path) ?? path;

    // ── Saving ────────────────────────────────────────────────────────────

    /// <summary>Turns the picker into a Save As: a name to edit, what to write it as where there is a choice, the file it would write,
    /// and what writing it would mean.</summary>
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

    /// <summary>
    /// Works the folder showing and the name typed into the file that would be written, and says what writing it would cost. On this
    /// computer that is the room it takes and what it replaces; elsewhere — a distro, a phone — only whether the place takes the name.
    /// Runs on every keystroke and every move through the pane.
    /// </summary>
    private void Weigh()
    {
        if (SavePicking.Named(_folder, NameBox.Text, _extensions, _types.Count > 0 ? _types[_chosen].Extension : null) is not { } target)
        {
            _selected          = null;
            WhereText.Text     = Str.Get("Shell.Picker.PickAFolder");
            RoomText.Text      = string.Empty;
            FlagText.IsVisible = false;
            OkButton.IsEnabled = false;
            OkButton.Content   = Str.Get("Shell.Picker.Save");
            OkButton.Classes.Set("warning", false);
            return;
        }

        if (_picker is not null && _folder is { } folder && !_picker.IsOnThisComputer(folder))
        {
            var refusal = _picker.FileSystems.NameRefusal(folder, Path.GetFileName(target));
            _selected          = refusal is null ? target : null;
            WhereText.Text     = Shown(target);
            RoomText.Text      = string.Empty;
            FlagText.Text      = refusal ?? string.Empty;
            FlagText.IsVisible = refusal is not null;
            if (refusal is not null) FlagText.Foreground = Tone("DangerBrush");
            OkButton.IsEnabled = refusal is null;
            OkButton.Content   = Str.Get("Shell.Picker.Save");
            OkButton.Classes.Set("warning", false);
            return;
        }

        var room = SaveRoom.For(target, _bytes);

        _selected          = room.Target;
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

    // ── Answering ─────────────────────────────────────────────────────────

    /// <summary>Answers with what was chosen — named as the caller's reach names it — and closes.</summary>
    private async Task AnswerAsync()
    {
        if (_picker is null) return;
        IReadOnlyList<string> chosen = _saving ? (_selected is { } target ? [target] : []) : _selectedMany;
        if (chosen.Count == 0) return;

        var answer = new List<string>(chosen.Count);
        foreach (var path in chosen) answer.Add(await _picker.AnswerAsync(path));
        _answer = answer;
        Close(true);
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => _ = AnswerAsync();

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
