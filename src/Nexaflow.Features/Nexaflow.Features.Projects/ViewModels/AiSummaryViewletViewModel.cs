using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.Projects.Model;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// The AI summary viewlet over a folder: the summary written for it, and editing it in place — Edit opens the text for
/// writing, Save (offered once the text differs) keeps it, Escape leaves it as it was. In the two-bar mode the title shows
/// and a clipped summary can be expanded to the large mode; whether it is clipped is the view's to measure.
/// </summary>
public sealed partial class AiSummaryViewletViewModel : ObservableObject
{
    private readonly ProjectOperations _ops;
    private readonly string _folderPath;

    /// <summary>The host the viewlet sits in: its display mode, and asking for another.</summary>
    public IViewletController Controller { get; }

    /// <summary>The folder's summary as last saved.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveEditCommand))]
    private string _savedText;

    /// <summary>The summary is open for writing.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveEditCommand))]
    private bool _isEditing;

    /// <summary>The text being written while <see cref="IsEditing"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveEditCommand))]
    private string _editText = string.Empty;

    /// <summary>The viewlet stands in its two-bar mode, where it carries its own title and a clipped summary can expand.</summary>
    public bool IsDoubleBar => Controller.CurrentMode == ViewletDisplayMode.DoubleBar;

    public AiSummaryViewletViewModel(ProjectOperations ops, string folderPath, IViewletController controller)
    {
        _ops        = ops;
        _folderPath = folderPath;
        Controller  = controller;
        _savedText  = ops.ReadDirectorySummary(folderPath) ?? string.Empty;
        controller.ModeChanged += _ => OnPropertyChanged(nameof(IsDoubleBar));
    }

    /// <summary>Saves <paramref name="text"/> as the folder's summary. One that cannot be written (access denied) leaves
    /// the saved summary as it was.</summary>
    public void Save(string text)
    {
        try
        {
            _ops.WriteDirectorySummary(_folderPath, text);
            SavedText = text;
        }
        catch (UnauthorizedAccessException) { /* the summary on disk is unchanged */ }
        catch (IOException)                 { /* the summary on disk is unchanged */ }
    }

    [RelayCommand]
    private void Edit()
    {
        EditText  = SavedText;
        IsEditing = true;
    }

    [RelayCommand(CanExecute = nameof(CanSaveEdit))]
    private void SaveEdit()
    {
        Save(EditText);
        IsEditing = false;
    }

    private bool CanSaveEdit() => IsEditing && !string.Equals(EditText, SavedText, StringComparison.Ordinal);

    [RelayCommand]
    private void CancelEdit() => IsEditing = false;

    /// <summary>Asks the host for the large mode, where the whole summary fits.</summary>
    [RelayCommand]
    private void Expand() => Controller.SetDisplayMode(ViewletDisplayMode.Large);
}
