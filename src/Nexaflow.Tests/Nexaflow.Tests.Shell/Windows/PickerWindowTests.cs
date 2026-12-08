using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Session;
using Nexaflow.Session.FileSystems;
using Nexaflow.Shell.Themes;
using Nexaflow.Shell.Windows;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Shell.Features;
using Nexaflow.Visuals.Avalonia.Common.Tables;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Windows;

/// <summary>
/// The shell's file and folder pickers over the shared file pane, on the shell's own application and themes, over a real scratch
/// folder and the file systems one runtime publishes: each opens where it is asked, offers only what the caller asked for, and answers
/// with what the reader chose — a Save As saying, before anything is written, that a file already there would be replaced.
/// </summary>
[TestClass]
[DoNotParallelize]
public class PickerWindowTests
{
    private string _scratch = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = Path.Combine(TestTemp.Root, "nexafs_picker_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_scratch, "inner"));
        File.WriteAllText(Path.Combine(_scratch, "notes.txt"), "x");
        File.WriteAllText(Path.Combine(_scratch, "photo.png"), "x");
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    // ── Harness ───────────────────────────────────────────────────────────────

    /// <summary>The file systems one runtime publishes — This PC and the disks — routed as the session routes them, This PC's places
    /// collected on the UI thread as the shell does.</summary>
    private static IFileSystems FileSystems()
    {
        var shell = Substitute.For<IShellServices>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>())
             .Returns(c => new DispatcherDelay(c.ArgAt<TimeSpan>(0), c.ArgAt<Action>(1)));
        shell.RunOnUiAsync(Arg.Any<Func<Task<IReadOnlyList<FilePaneItem>>>>())
             .Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Func<Task<IReadOnlyList<FilePaneItem>>>>()));

        var ai         = Substitute.For<IAIService>();
        var configs    = new Dictionary<Type, IFeatureConfig>();
        var vfs        = VirtualFileSystem.Instance;
        var companions = new FileCompanions(shell);
        var operations = new FileOperationQueue(shell, vfs, companions);
        var registry   = new FileSystemFeatureRegistry(shell, ai, configs, vfs, operations, companions);
        var thisPc     = new ThisPcFileSystemProvider(shell, vfs, registry);
        var disks      = new WindowsFileSystemProvider(shell, vfs, registry, companions);
        var routed     = new RuntimeFileSystems(() => [thisPc, disks], new ShellFilePaneHost(shell));
        shell.FileSystems.Returns(routed);
        return routed;
    }

    private static Window Owner()
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var owner = new Window { Width = 1200, Height = 800 };
        owner.Show();
        return owner;
    }

    /// <summary>Runs the UI thread's work until <paramref name="done"/>, so the pane's reads reach the dialog as they do in the app.</summary>
    private static void Until(Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!done())
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, $"timed out waiting for {what}");
            Dispatcher.UIThread.RunJobs();
            foreach (var window in Windows()) window.UpdateLayout();
            if (!done()) Thread.Sleep(5);
        }
    }

    private static IEnumerable<Window> Windows() =>
        Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows
            : [];

    /// <summary>The dialog <paramref name="owner"/> has open, once it has drawn.</summary>
    private static T Dialog<T>(Window owner) where T : Window
    {
        T? dialog = null;
        Until(() => (dialog = owner.OwnedWindows.OfType<T>().FirstOrDefault()) is { IsVisible: true }, typeof(T).Name + " to open");
        return dialog!;
    }

    private static TControl Named<TControl>(Control root, string automationId) where TControl : Control =>
        root.GetVisualDescendants().OfType<TControl>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static NexaGrid FileList(Window dialog) => Named<NexaGrid>(dialog, "FileListView");

    private static List<string> RowNames(NexaGrid list) =>
        [.. list.RealizedRows.Where(row => row.IsVisible).OrderBy(row => row.Index).Select(row => ((FilePaneItem)row.DataContext!).Name)];

    private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static bool SamePath(string? a, string b) =>
        a is not null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    // ── The folder picker ─────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("win-cux-folder-picker")]
    public void TheFolderPicker_OpensOnTheFolderGiven_ListsOnlyFolders_AndAnswersWithIt() => HeadlessShell.Run(() =>
    {
        var owner  = Owner();
        var answer = FolderBrowserWindow.PickAsync(owner, FileSystems(), _scratch);
        var dialog = Dialog<FolderBrowserWindow>(owner);
        var ok     = Named<Button>(dialog, "FolderBrowser_Ok");
        var list   = FileList(dialog);

        Until(() => ok.IsEnabled && RowNames(list).Count == 1, "the folder to open");
        CollectionAssert.AreEqual(new[] { "inner" }, RowNames(list), "a folder picker lists the folders the folder holds, not its files");

        Press(ok);
        Until(() => answer.IsCompleted, "the picker to answer");
        Assert.IsTrue(SamePath(answer.Result, _scratch), $"answered {answer.Result}");
        owner.Close();
    });

    [TestMethod]
    [CoversNode("win-cux-folder-picker")]
    public void TheFolderPicker_AnswersWithTheFolderSelected_OverTheOneItStandsIn() => HeadlessShell.Run(() =>
    {
        var owner  = Owner();
        var answer = FolderBrowserWindow.PickAsync(owner, FileSystems(), _scratch);
        var dialog = Dialog<FolderBrowserWindow>(owner);
        var list   = FileList(dialog);
        Until(() => RowNames(list).Count == 1, "the folder to open");

        list.SelectedItem = list.RealizedRows.Single(row => row.IsVisible).DataContext;
        Press(Named<Button>(dialog, "FolderBrowser_Ok"));
        Until(() => answer.IsCompleted, "the picker to answer");

        Assert.IsTrue(SamePath(answer.Result, Path.Combine(_scratch, "inner")), $"answered {answer.Result}");
        owner.Close();
    });

    [TestMethod]
    [CoversNode("win-cux-folder-picker")]
    public void Cancelling_AnswersNothing() => HeadlessShell.Run(() =>
    {
        var owner  = Owner();
        var answer = FolderBrowserWindow.PickAsync(owner, FileSystems(), _scratch);
        var dialog = Dialog<FolderBrowserWindow>(owner);

        Press(Named<Button>(dialog, "FolderBrowser_Cancel"));
        Until(() => answer.IsCompleted, "the picker to close");
        Assert.IsNull(answer.Result);
        owner.Close();
    });

    // ── The file picker ───────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("win-cux-file-picker")]
    public void TheFilePicker_OffersTheFilesOfTheExtensionsAsked_AndTheFoldersOnTheWay() => HeadlessShell.Run(() =>
    {
        var owner  = Owner();
        var answer = FileBrowserWindow.PickAsync(owner, FileSystems(), _scratch, [".txt"]);
        var dialog = Dialog<FileBrowserWindow>(owner);
        var ok     = Named<Button>(dialog, "FileBrowser_Ok");
        var list   = FileList(dialog);

        Until(() => RowNames(list).Count == 2, "the folder to open");
        CollectionAssert.AreEquivalent(new[] { "inner", "notes.txt" }, RowNames(list));
        Assert.IsFalse(ok.IsEnabled, "a folder is no answer to an Open");

        list.SelectedItem = list.RealizedRows.Select(row => row.DataContext).OfType<FilePaneItem>().Single(item => item.Name == "notes.txt");
        Until(() => ok.IsEnabled, "the file chosen to be offered");
        Press(ok);
        Until(() => answer.IsCompleted, "the picker to answer");

        Assert.IsTrue(SamePath(answer.Result, Path.Combine(_scratch, "notes.txt")), $"answered {answer.Result}");
        owner.Close();
    });

    [TestMethod]
    [CoversNode("win-cux-file-picker")]
    public void TheFilePicker_GivenAFile_OpensOnItsFolderWithTheFileChosen() => HeadlessShell.Run(() =>
    {
        var file   = Path.Combine(_scratch, "photo.png");
        var owner  = Owner();
        var answer = FileBrowserWindow.PickAsync(owner, FileSystems(), file);
        var dialog = Dialog<FileBrowserWindow>(owner);
        var ok     = Named<Button>(dialog, "FileBrowser_Ok");

        Until(() => ok.IsEnabled, "the file given to be chosen");
        Assert.AreEqual("photo.png", (FileList(dialog).SelectedItem as FilePaneItem)?.Name);

        Press(ok);
        Until(() => answer.IsCompleted, "the picker to answer");
        Assert.IsTrue(SamePath(answer.Result, file), $"answered {answer.Result}");
        owner.Close();
    });

    [TestMethod]
    [CoversNode("win-cux-file-picker")]
    public void ChoosingSeveral_AnswersWithEveryFileSelected() => HeadlessShell.Run(() =>
    {
        var owner  = Owner();
        var answer = FileBrowserWindow.PickManyAsync(owner, FileSystems(), _scratch);
        var dialog = Dialog<FileBrowserWindow>(owner);
        var list   = FileList(dialog);
        Until(() => RowNames(list).Count == 3, "the folder to open");

        foreach (var file in list.RealizedRows.Select(row => row.DataContext).OfType<FilePaneItem>().Where(item => !item.IsFolder))
            list.SelectedItems.Add(file);
        var ok = Named<Button>(dialog, "FileBrowser_Ok");
        Until(() => ok.IsEnabled, "the files chosen to be offered");
        Press(ok);
        Until(() => answer.IsCompleted, "the picker to answer");

        CollectionAssert.AreEquivalent(new[] { "notes.txt", "photo.png" }, answer.Result.Select(Path.GetFileName).ToArray());
        owner.Close();
    });

    // ── Save As ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("win-cux-file-picker")]
    public void SaveAs_OverAFileAlreadyThere_OffersToReplaceIt_AndANewName_ToSave() => HeadlessShell.Run(() =>
    {
        var owner  = Owner();
        var answer = FileBrowserWindow.PickSaveAsync(owner, FileSystems(), "notes.txt", [new SaveFileType("Text", ".txt")], _scratch, bytes: 10);
        var dialog = Dialog<FileBrowserWindow>(owner);
        var ok     = Named<Button>(dialog, "FileBrowser_Ok");

        Until(() => ok.IsEnabled && Equals(ok.Content, Str.Get("Shell.Picker.Replace")), "the save to weigh the file already there");

        dialog.FindControl<TextBox>("NameBox")!.Text = "fresh";
        Until(() => Equals(ok.Content, Str.Get("Shell.Picker.Save")), "a new name to be a plain save");

        Press(ok);
        Until(() => answer.IsCompleted, "the picker to answer");
        Assert.IsTrue(SamePath(answer.Result, Path.Combine(_scratch, "fresh.txt")), $"answered {answer.Result}");
        Assert.IsFalse(File.Exists(Path.Combine(_scratch, "fresh.txt")), "the picker names the file; the caller writes it");
        owner.Close();
    });
}
