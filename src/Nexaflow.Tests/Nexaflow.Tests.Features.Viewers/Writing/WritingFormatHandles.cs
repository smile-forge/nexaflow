using Nexaflow.Features.Writing.Markdown;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Plugins;

namespace Nexaflow.Tests.Features.Writing;

/// <summary>The Writing formats as the page's registration and draft handler are handed them, already loaded.</summary>
internal static class WritingFormatHandles
{
    /// <summary>The Markdown sub-feature alone.</summary>
    public static IReadOnlyList<ISubfeatureHandle<IWritingFormat>> Markdown { get; } = [new Loaded(new MarkdownWritingFormat())];

    private sealed class Loaded(IWritingFormat format) : ISubfeatureHandle<IWritingFormat>
    {
        public string Owner => "writing";
        public string Id => format.Id;
        public string DisplayName => format.DisplayName;
        public string Description => format.DisplayName;
        public int Order => 0;
        public bool DefaultEnabled => true;
        public string AssemblyFile => format.GetType().Assembly.Location;
        public bool IsLoaded => true;
        public IWritingFormat Value => format;
    }
}
