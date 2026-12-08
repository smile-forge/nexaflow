using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Font.Models;
using Nexaflow.Interaction;

namespace Nexaflow.Features.Font.ViewModels;

/// <summary>
/// The shell-modal overlay for choosing a font to add to the compare list: the machine's installed families, each set in itself,
/// narrowed as a name is typed, plus a "Load from file…" route. The family list is read off the UI thread, once per session.
/// Drawn by the view marked for it, which the shell's overlay host finds.
/// </summary>
public sealed partial class FontPickerViewModel : ObservableObject, IShellOverlay
{
    private readonly IShellServices _shell;
    private readonly Action<string> _onPickInstalled;
    private readonly Action<string> _onPickFile;
    private IReadOnlyList<FontPickerRow> _all = [];

    public bool DismissOnBackdrop => true;

    /// <summary>The families whose name holds <see cref="SearchText"/> — every family while it is empty.</summary>
    public RangeObservableCollection<FontPickerRow> Fonts { get; } = [];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _isLoading = true;

    public FontPickerViewModel(IShellServices shell, InstalledFonts installed, Action<string> onPickInstalled, Action<string> onPickFile)
    {
        _shell = shell;
        _onPickInstalled = onPickInstalled;
        _onPickFile = onPickFile;
        Loaded = LoadAsync(installed);
    }

    /// <summary>The installed families, listed.</summary>
    public Task Loaded { get; }

    private async Task LoadAsync(InstalledFonts installed)
    {
        _all = [.. (await installed.FamilyNamesAsync()).Select(name => new FontPickerRow(name))];
        Fonts.ReplaceAll(Matching());
        IsLoading = false;
    }

    partial void OnSearchTextChanged(string value) => Fonts.ReplaceAll(Matching());

    private IEnumerable<FontPickerRow> Matching() =>
        string.IsNullOrWhiteSpace(SearchText)
            ? _all
            : _all.Where(f => f.DisplayName.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase));

    [RelayCommand]
    private void Pick(FontPickerRow? row)
    {
        if (row is null) return;
        _onPickInstalled(row.DisplayName);
        _shell.CloseOverlay();
    }

    /// <summary>Enter in the search box: the first family that matches, as if it were clicked.</summary>
    [RelayCommand]
    private void PickFirst() => Pick(Fonts.FirstOrDefault());

    [RelayCommand]
    private async Task LoadFromFileAsync()
    {
        var path = await _shell.PickOpenFileAsync(FontFileTypes.PickerExtensions);
        if (string.IsNullOrEmpty(path)) return;
        _onPickFile(path);
        _shell.CloseOverlay();
    }

    [RelayCommand]
    private void Cancel() => _shell.CloseOverlay();
}

/// <summary>One installed family in the picker: its name, and the family itself to set its sample in.</summary>
public sealed record FontPickerRow(string DisplayName)
{
    public FontLook Look { get; } = FontLook.Installed(DisplayName);
}
