using System.Linq;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.SystemInfo;

/// <summary>
/// The models behind the Services and Environment Variables pages, apart from any page: what the shared filter keeps, how
/// a service is found by what a person calls it, what the list tells the AI, and the entry edits of a ';' list value.
/// </summary>
[TestClass]
public class SystemInfoListModelTests
{
    private static ServiceRow Service(string name, string display, string status = "Running",
                                      string startMode = ServiceStartModes.Automatic)
        => new(name, display, "A service.", true, status, startMode);

    private static ServiceList Services(params ServiceRow[] rows)
    {
        var list = new ServiceList();
        list.Replace(rows);
        return list;
    }

    // ── The filter ────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("sysinfo-services-grid")]
    public void TheFilter_KeepsTypedTextOnAnyField_AndABlankBoxKeepsEverything()
    {
        var list = Services(Service("Spooler", "Print Spooler"), Service("wuauserv", "Windows Update"));

        list.Filter.Text = "  PRINT ";
        CollectionAssert.AreEqual(new[] { "Spooler" }, list.Visible().Select(r => r.Name).ToArray());

        list.Filter.Text = "wuau";
        CollectionAssert.AreEqual(new[] { "wuauserv" }, list.Visible().Select(r => r.Name).ToArray());

        list.Filter.Text = "   ";
        Assert.AreEqual(2, list.Visible().Count);
    }

    [TestMethod]
    [CoversNode("sysinfo-search")]
    public void ASearch_OutranksTheTypedText_AndPinsOutrankAQuery()
    {
        var list = Services(Service("Spooler", "Print Spooler"), Service("wuauserv", "Windows Update"), Service("BITS", "Background Transfer"));
        list.Filter.Text = "spooler";

        list.Filter.Query(SearchSyntax.ParseRequest("windows"));
        CollectionAssert.AreEqual(new[] { "wuauserv" }, list.Visible().Select(r => r.Name).ToArray(), "the query, not the box's text");

        list.Filter.Pin(["bits", "Spooler"]);
        CollectionAssert.AreEqual(new[] { "Spooler", "BITS" }, list.Visible().Select(r => r.Name).ToArray(), "the pins, by name, case aside");

        list.Filter.DropSearch();
        Assert.IsFalse(list.Filter.IsSearching);
        CollectionAssert.AreEqual(new[] { "Spooler" }, list.Visible().Select(r => r.Name).ToArray(), "back to the typed text");
    }

    // ── Services ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("sysinfo-services-grid")]
    public void AService_IsFoundByItsName_ThenItsDisplayName_ThenPartOfIt()
    {
        var list = Services(Service("Spooler", "Print Spooler"), Service("PrintNotify", "Printer Extensions"));

        Assert.AreEqual("Spooler", list.Find(" spooler ")?.Name);
        Assert.AreEqual("PrintNotify", list.Find("printer extensions")?.Name);
        Assert.AreEqual("Spooler", list.Find("Print Spool")?.Name);
        Assert.IsNull(list.Find("nothing like it"));
    }

    [TestMethod]
    [CoversNode("sysinfo-ai-context")]
    public void TheList_TellsTheAiHowManyRun_Stop_AndStartThemselves()
    {
        var list = Services(Service("A", "A"), Service("B", "B", "Stopped", ServiceStartModes.Manual),
                            Service("C", "C", "Running", ServiceStartModes.AutomaticDelayed));

        StringAssert.StartsWith(list.Describe("BOX"),
            "Windows Services on BOX: 3 services — 2 running, 1 stopped, 2 automatic-start.");
    }

    // ── A ';' list value ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("sysinfo-envvars-pathlist")]
    public void AListValue_SplitsIntoItsEntries_KeepingEmptyOnes()
    {
        Assert.IsTrue(EnvValueEntries.IsList(@"C:\a;"));
        Assert.IsFalse(EnvValueEntries.IsList(@"C:\a"));
        CollectionAssert.AreEqual(new[] { @"C:\a", "", @"C:\b" }, EnvValueEntries.Split(@"C:\a;;C:\b").ToArray());
        Assert.AreEqual(0, EnvValueEntries.Split("").Count);
    }

    [TestMethod]
    [CoversNode("sysinfo-envvars-pathlist")]
    public void EachEntryEdit_GivesBackTheNewValue_AndAnEditWithNowhereToGoChangesNothing()
    {
        Assert.AreEqual("x", EnvValueEntries.Append("", "x"));
        Assert.AreEqual("a;b;c", EnvValueEntries.Append("a;b", "c"));
        Assert.AreEqual("a;c", EnvValueEntries.Remove("a;b;c", "b"));
        Assert.AreEqual("a;b", EnvValueEntries.Remove("a;b", "z"));
        Assert.AreEqual("b;a;c", EnvValueEntries.MoveUp("a;b;c", "b"));
        Assert.AreEqual("a;c;b", EnvValueEntries.MoveDown("a;b;c", "b"));
        Assert.AreEqual("a;b", EnvValueEntries.MoveUp("a;b", "a"), "the first entry has nowhere higher to go");
        Assert.AreEqual("a;b", EnvValueEntries.MoveDown("a;b", "b"), "the last entry has nowhere lower to go");
    }

    [TestMethod]
    [CoversNode("sysinfo-ai-context")]
    public void TheVariables_TellTheAiWherePathIsSet()
    {
        var bundle = new EnvVarsBundle([new EnvVarRow("Path", "a", EnvScope.User)],
                                       [new EnvVarRow("TEMP", "t", EnvScope.Machine), new EnvVarRow("OS", "x", EnvScope.Machine)]);

        StringAssert.StartsWith(bundle.Describe("BOX"),
            "Environment variables on BOX: 1 user, 2 machine (system). PATH is set (user/no-machine).");
        Assert.AreSame(bundle.Machine, bundle.ScopeRows(EnvScope.Machine));
    }
}
