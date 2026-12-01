using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Help;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Help;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Help;

/// <summary>
/// The Help feature over help pages of the test's own (<see cref="IHelpPages"/>): the page it registers, the tools it keeps on every
/// page, and the pictures it decodes. How the session reads, finds and searches the pages the app ships is tested with its own library
/// in the shell's suite, which drives this page and these tools over it too.
/// </summary>
[TestClass]
[CoversNode("help")]
public class HelpFeatureTests
{
    [TestMethod]
    public void TheHelpPage_IsTitledAsThePagesNameHelp_AndIsTheKindTheHelpButtonOpens()
    {
        var page = new HelpPageRegistration(Substitute.For<IShellServices>(), new Pages()).CreatePageDefinition([]);

        Assert.AreEqual(Pages.HelpIsCalled, page.Title, "what help is called is the pages' own word for it, in the user's language");
        Assert.AreEqual(IHelpPageModel.PageKind, HelpPageRegistration.StaticPageKind, "the kind the shell's Help button opens");
    }

    [TestMethod]
    [CoversNode("help-ai-tools")]
    public async Task TheHelpTools_AreOfferedOnEveryPage_AndReadThePagesAsTheyAreWritten()
    {
        IStandingClientTools offered = new HelpClientTools(new Pages());

        CollectionAssert.AreEquivalent(new[] { "list_help_topics", "search_help", "read_help" }, offered.Tools.Select(tool => tool.Name).ToArray());

        var read = await offered.Tools.Single(tool => tool.Name == "read_help").InvokeAsync(new JsonObject { ["topic"] = "Text" }, CancellationToken.None);
        Assert.AreEqual(Pages.TextPage, read.ModelText);
    }

    [TestMethod]
    public void APicture_IsReadOnce_AndLetGoWhenThePagesAreReadAgain()
    {
        var pages = new Pages();
        var pictures = new HelpPictures(pages);
        var text = pages.Topics.Single();

        var first = pictures.Resolve(text, "images/shot.png");

        Assert.IsNotNull(first, "a picture the pages hold is read");
        Assert.AreSame(first, pictures.Resolve(text, "images/shot.png"), "and kept, so whatever draws it decodes it once");

        pages.ReadAgain();
        Assert.AreNotSame(first, pictures.Resolve(text, "images/shot.png"), "and let go when the pages are read again");
    }

    /// <summary>One help page and its one picture, as the session would hand them over.</summary>
    private sealed class Pages : IHelpPages
    {
        public const string HelpIsCalled = "Aide";

        public const string TextPage = "# Text viewer\n\nOpen any text file.\n\n![a screenshot](images/shot.png)\n";

        // A 1×1 PNG — the smallest picture WPF will decode.
        private static readonly byte[] Png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

        private static readonly HelpTopic Text = new("Text", "Text viewer", "Nexaflow.Features.Text/help/Text.md");

        public string Title => HelpIsCalled;

        public IReadOnlyList<HelpTopic> Topics => [Text];

        public event Action? Changed;

        public void ReadAgain() => Changed?.Invoke();

        public HelpTopic? Find(string? topic) => string.Equals(topic, Text.Topic, StringComparison.OrdinalIgnoreCase) ? Text : null;

        public HelpDocument Load(string? topic) => new(Text, TextPage);

        public string? Source(HelpTopic topic) => TextPage;

        public string AssistantContext(HelpDocument doc) => doc.Markdown;

        public Task EnsureIndexedAsync() => Task.CompletedTask;

        public IReadOnlyList<HelpSearchResult> Search(TextSearchMatcher matcher, string? excludeTopic) => [];

        public IReadOnlyList<HelpHit> Hits(TextSearchMatcher matcher, string? currentTopic, int cap, out int total)
        {
            total = 0;
            return [];
        }

        public string? TopicFromLink(string? url) => null;

        public string? AnchorFromLink(string? url) => null;

        public string? PictureName(HelpTopic page, string src) => src == "images/shot.png" ? "Nexaflow.Features.Text/help/images/shot.png" : null;

        public byte[]? ReadPicture(string name) => name.EndsWith("shot.png", StringComparison.Ordinal) ? [.. Png] : null;
    }
}
