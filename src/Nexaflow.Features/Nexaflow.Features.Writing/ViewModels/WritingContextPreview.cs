using Nexaflow.Markdown.Engine;

namespace Nexaflow.Features.Writing.ViewModels;

/// <summary>
/// A Writing page's preview: its source as it stands, the language it is written in — null for Markdown — so it is drawn as the page draws
/// it, and the pictures it shows, read where the page reads them.
/// </summary>
public sealed record WritingContextPreview(string Source, string? WrittenIn, IContentPictures Pictures);
