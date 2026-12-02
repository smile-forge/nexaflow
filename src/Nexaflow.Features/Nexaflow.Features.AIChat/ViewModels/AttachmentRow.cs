using CommunityToolkit.Mvvm.ComponentModel;

namespace Nexaflow.Features.AIChat.ViewModels;

/// <summary>
/// A file attached to a conversation, as its chip shows it: the path, and whether the file system found nothing there. An
/// attachment is only a reference, so its file can be moved or deleted after it was attached.
/// </summary>
public sealed partial class AttachmentRow(string path) : ObservableObject
{
    /// <summary>The attached file's path, as it was attached.</summary>
    public string Path { get; } = path;

    /// <summary>True once the file system has found nothing at <see cref="Path"/>; false until it has answered.</summary>
    [ObservableProperty] private bool _isMissing;
}
