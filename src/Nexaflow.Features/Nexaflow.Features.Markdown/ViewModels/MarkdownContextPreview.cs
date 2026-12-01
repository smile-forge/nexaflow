using Nexaflow.Markdown.Engine;

namespace Nexaflow.Features.Markdown.ViewModels;

/// <summary>A Markdown page's preview: its text as it stands, and the pictures it shows, read where the page reads them.</summary>
public sealed record MarkdownContextPreview(string Markdown, IContentPictures Pictures);
