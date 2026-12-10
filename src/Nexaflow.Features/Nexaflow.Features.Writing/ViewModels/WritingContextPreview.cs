using Nexaflow.Markdown.Engine;

namespace Nexaflow.Features.Writing.ViewModels;

/// <summary>A Markdown page's preview: its text as it stands, and the pictures it shows, read where the page reads them.</summary>
public sealed record WritingContextPreview(string Markdown, IContentPictures Pictures);
