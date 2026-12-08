using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

using Nexaflow.Features.AIChat.Views;
using Nexaflow.Features.Common;
using Nexaflow.Features.Json.Services;
using Nexaflow.Features.Json.ViewModels;
using Nexaflow.Features.Logs.ViewModels;
using Nexaflow.Features.Tabular.Templates;
using Nexaflow.Features.Tabular.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The text previews pages hand the conversation's preview panel, as the Avalonia shell draws them (<see cref="TextContextPreviewView"/>):
/// a JSON file's size and the selected node's entries, a table's size over its first rows, a log's length over its last or selected
/// lines — each a summary line over a snippet, the panel's own header naming the page.
/// </summary>
[TestClass]
[DoNotParallelize]
public class TextContextPreviewViewTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("textpreview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    /// <summary>A shell that runs what is marshalled to the UI thread there and then — the tests are on it already.</summary>
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });

        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(Substitute.For<IFileWatch>());
        return shell;
    }

    /// <summary>What the preview a page hands out shows, drawn as the panel draws it at about the panel's width.</summary>
    private static IReadOnlyList<string> Shown(object preview)
    {
        var view = new ViewRegistry(model => model == typeof(TextContextPreview) ? typeof(TextContextPreviewView) : null).Create(preview);
        Assert.IsInstanceOfType<TextContextPreviewView>(view, "the panel draws a text preview with the conversation's view of one");

        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 360, Height = 600, Content = view };
        window.Show();
        window.UpdateLayout();
        var shown = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        window.Close();
        return shown;
    }

    [TestMethod]
    [CoversNode("json-ai-preview")]
    public void AJsonPreview_GivesTheSize_AndFollowsTheSelectedNode() => HeadlessShell.RunAsync(async () =>
    {
        var path = Write("doc.json", "{\"name\":\"nexaflow\",\"server\":{\"host\":\"localhost\",\"port\":8080},\"tags\":[\"a\",\"b\",\"c\"]}");
        var vm = new JsonViewModel(path, VirtualFileSystem.Instance, new JsonPathEvaluator(), Substitute.For<IShellServices>());
        await vm.LoadAsync(CancellationToken.None);

        var whole = Shown(vm.CreateContextPreview());
        Assert.AreEqual(vm.FileSizeText, whole[0], "nothing selected: no path to name, and the panel's header names the file");
        StringAssert.StartsWith(whole[1], "\"name\": \"nexaflow\"");

        vm.SelectedDisplayItem = vm.DisplayItems.OfType<JsonTreeDisplayItem>().First(d => d.Node.Key == "server");
        var server = Shown(vm.CreateContextPreview());
        StringAssert.EndsWith(server[0], "$.server");
        Assert.AreEqual("\"host\": \"localhost\"\n\"port\": 8080", server[1]);
    });

    [TestMethod]
    [CoversNode("tabular-ai-preview")]
    public void ATablePreview_GivesTheSize_AndShowsTheRows() => HeadlessShell.RunAsync(async () =>
    {
        var csv = Write("people.csv", "name,age\nAda,36\nAlan,41\nGrace,85\n");
        using var vm = new TabularViewModel(csv, Substitute.For<IShellServices>(), VirtualFileSystem.Instance, Substitute.For<IAIService>(),
                                            new TabularTemplatesConfig());
        await vm.Ready;

        var shown = Shown(vm.CreateContextPreview());
        CollectionAssert.DoesNotContain(shown.ToList(), "people.csv", "the panel's header names the file");
        StringAssert.StartsWith(shown[0], "3 rows × 2 columns");
        var lines = shown[1].Split('\n');
        Assert.AreEqual("name   age", lines[0]);
        CollectionAssert.AreEqual(new[] { "Ada    36", "Alan   41", "Grace  85" }, lines[2..]);
    });

    [TestMethod]
    [CoversNode("log-viewer-ai-preview")]
    public void ALogPreview_ShowsTheLastLines_OrTheSelectedOnes() => HeadlessShell.RunAsync(async () =>
    {
        var path = Write("app.log", string.Concat(Enumerable.Range(1, 30).Select(i => $"line {i}\n")));
        using var vm = new LogViewModel(path, Shell(), VirtualFileSystem.Instance) { IsMonitoring = false };
        await vm.LoadAsync(CancellationToken.None);

        var tail = Shown(vm.CreateContextPreview());
        StringAssert.Contains(tail[0], $"{vm.LineCount:N0} lines", "the length the page's status bar shows");
        CollectionAssert.DoesNotContain(tail.ToList(), "app.log", "the panel's header names the file");
        var shown = tail[1].Split('\n');
        Assert.AreEqual(20, shown.Length, "the last lines, where a tailing log is read");
        Assert.AreEqual("line 11", shown[0]);
        Assert.AreEqual("line 30", shown[^1], "the file's closing newline is not a line");

        vm.ToggleLineSelection(7);
        vm.ToggleLineSelection(3);
        var selected = Shown(vm.CreateContextPreview());
        StringAssert.EndsWith(selected[0], "2 selected");
        Assert.AreEqual("line 3\nline 7", selected[1], "the selection, in file order");
    });
}
