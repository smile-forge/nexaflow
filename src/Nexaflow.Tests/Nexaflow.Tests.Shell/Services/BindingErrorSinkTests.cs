using Avalonia.Controls;
using Avalonia.Data;

using Microsoft.Extensions.Logging;

using Nexaflow.Session.Services.Logging;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Services;

/// <summary>
/// The binding errors an app under UI automation writes down for its journey: Avalonia's own, heard by the sink the app puts in
/// place of Avalonia's under <c>--uiTest</c> and handed to the logs, where only the binding-error destination takes them — and
/// nothing else Avalonia logs. How a line is signed and written once is the session's (<c>BindingErrorLogProvider</c>).
/// </summary>
[TestClass]
[DoNotParallelize]   // Avalonia's log sink is process-wide
[CoversNode("binding-error-log")]
public class BindingErrorSinkTests
{
    private string _dir = "";

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(TestTemp.Root, "nexaflow-binding-sink-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string[] Written()
    {
        var file = Path.Combine(_dir, BindingErrorLogProvider.FileName);
        return File.Exists(file) ? File.ReadAllLines(file) : [];
    }

    [TestMethod]
    public void ABindingToAMemberTheObjectLacks_IsWrittenDown_WhereTheHarnessReads() => HeadlessShell.Run(() =>
    {
        using var logs = new LoggerFactory([new BindingErrorLogProvider(() => _dir)]);
        using (BindingErrorSink.Attach(logs))
        {
            var text = new TextBlock { DataContext = new Uri("https://example.com") };
            text.Bind(TextBlock.TextProperty, new Binding("NoSuchMember"));
        }

        var written = Written();
        Assert.AreEqual(1, written.Length, string.Join(Environment.NewLine, written));
        StringAssert.Contains(written[0], "NoSuchMember");
        CollectionAssert.AreEqual(written, AppLaunchRecipe.ReadBindingErrors(_dir).ToArray(), "the harness reads where the app writes");
    });

    [TestMethod]
    public void WhatIsNotABindingError_IsNotTakenByTheSink()
    {
        using var logs = new LoggerFactory([new BindingErrorLogProvider(() => _dir)]);
        using (BindingErrorSink.Attach(logs))
        {
            Avalonia.Logging.Logger.TryGet(Avalonia.Logging.LogEventLevel.Warning, Avalonia.Logging.LogArea.Layout)?
                .Log(this, "a layout cycle in {Control}", "Grid");
            Assert.IsNull(Avalonia.Logging.Logger.TryGet(Avalonia.Logging.LogEventLevel.Information, Avalonia.Logging.LogArea.Binding),
                "a binding note below a warning is not an error");
        }

        Assert.AreEqual(0, Written().Length, "the harness fails a journey on each line, so only binding errors are written");
    }

    [TestMethod]
    public void Detaching_PutsBackTheSinkItReplaced()
    {
        var before = Avalonia.Logging.Logger.Sink;
        using var logs = new LoggerFactory([new BindingErrorLogProvider(() => _dir)]);

        BindingErrorSink.Attach(logs).Dispose();

        Assert.AreSame(before, Avalonia.Logging.Logger.Sink);
    }
}
