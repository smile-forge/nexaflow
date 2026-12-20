using System.Text.Json.Nodes;

using Nexaflow.Features.WindowsApps.ViewModels;
using Nexaflow.Features.WindowsApps.Models;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the installed-apps page, over made-up programs (<see cref="FakeApps"/>): what the model is told of them, what each
/// read answers, and the search. What changes an application — uninstalling, modifying, repairing, resetting, moving — is tried over
/// <see cref="FakePrograms"/> and <see cref="FakeStorePackages"/>, which write down what is asked of them and change nothing on this
/// computer: no test uninstalls, resets, repairs, moves, stops or modifies a real application.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("windowsapps-ai-act")]
public class WindowsAppsAgentTests
{
    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    private static WindowsAppsViewModel Model(OpenedPage page) => (WindowsAppsViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:WindowsApps")]
    [CoversNode("windowsapps-ai-context")]
    public void TheModelIsToldWhatIsInstalled_AndWhatIsSelected() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var asked = await page.AskAsync("What is installed?", ModelPlays.Answering("Two things."));

        StringAssert.Contains(asked.Instructions(), "2 installed applications: Contoso Studio, Fabrikam Reader");

        Model(page).SetSelection([Model(page).Apps.Single(app => app.Name == "Contoso Studio")]);

        StringAssert.Contains(page.Context, "1 selected");
        StringAssert.Contains(page.Context, "Contoso Studio 7.1.0 — Contoso Ltd");
        Assert.IsFalse(page.Context.Contains("Fabrikam"));
    });

    [TestMethod]
    [AgentCovers("context:WindowsApps")]
    [CoversNode("windowsapps-ai-context")]
    public void TheModelIsToldTheScanFailed_NotThatNothingIsInstalled() => OnUi(PageSamples.WindowsApps(new FakeApps { Fails = true }), async page =>
    {
        StringAssert.Contains(page.Context, "the scan failed");

        var run = await page.CalledAsync("list_installed_applications");

        StringAssert.Contains(run.AnswerToStep(0), "the scan failed");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/get_application_details")]
    [CoversNode("windowsapps-ai-act-get-application-details")]
    public void GetApplicationDetails_FindsByPartOfAName() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var run = await page.CalledAsync("get_application_details", new JsonObject { ["name"] = "studio" });

        run.AssertCalledOnce("get_application_details");
        StringAssert.Contains(run.AnswerToStep(0), "Publisher: Contoso Ltd");
        StringAssert.Contains(run.AnswerToStep(0), "Version: 7.1.0");

        var missing = await page.CalledAsync("get_application_details", new JsonObject { ["name"] = "Northwind" });

        StringAssert.Contains(missing.AnswerToStep(0), "No installed application matches 'Northwind'.");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/list_installed_applications")]
    [CoversNode("windowsapps-ai-act-list-installed-applications")]
    public void ListInstalledApplications_NamesEveryOne_WhateverIsSelected() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        Model(page).SetSelection([Model(page).Apps[0]]);

        var run = await page.CalledAsync("list_installed_applications");

        run.AssertCalledOnce("list_installed_applications");
        StringAssert.Contains(run.AnswerToStep(0), "Contoso Studio");
        StringAssert.Contains(run.AnswerToStep(0), "Fabrikam Reader");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/refresh_applications")]
    [AgentCovers("action:WindowsApps/WindowsApps_Refresh")]
    [CoversNode("windowsapps-ai-act-refresh-applications")]
    public void RefreshApplications_ScansAgain_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var byHandApps = new FakeApps();
        var byToolApps = new FakeApps();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.WindowsApps(byHandApps));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.WindowsApps(byToolApps));
        byHandApps.Later.Add(new() { Name = "Northwind Notes", Version = "1.0" });
        byToolApps.Later.Add(new() { Name = "Northwind Notes", Version = "1.0" });
        Assert.IsFalse(Model(byTool).Apps.Any(app => app.Name == "Northwind Notes"), "the page still lists what it scanned before the install");

        byHand.Press("WindowsApps_Refresh");
        await byHand.SettleUntilAsync(() => Model(byHand).Apps.Any(app => app.Name == "Northwind Notes"), "the button scans again");

        var run = await byTool.CalledAsync("refresh_applications");

        run.AssertCalledOnce("refresh_applications");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        CollectionAssert.AreEqual(Model(byHand).Apps.Select(app => app.Name).ToArray(), Model(byTool).Apps.Select(app => app.Name).ToArray());
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/search_page")]
    public void SearchPage_FindsByName_AndNarrowsNothing() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Reader" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "id=Fabrikam Reader");
        Assert.AreEqual(2, Model(page).Rows.Count, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/show_search_results")]
    public void ShowSearchResults_NarrowsTheListToTheOnesChosen() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Contoso"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["Contoso Studio"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me the studio.", model);

        Assert.AreEqual(1, Model(page).Rows.Count);
    });

    // ── What changes an application: by the buttons, and by the tools once the person has agreed ─────

    /// <summary>A computer's worth of made-up apps, and the page over it.</summary>
    private sealed record Machine(FakePrograms Programs, FakeStorePackages Store, FakeBackgroundPolicy Policy)
    {
        public static Machine New() => new(new FakePrograms(), new FakeStorePackages(), new FakeBackgroundPolicy());

        public PageSample Sample() => PageSamples.WindowsApps([Programs, Store], Policy);
    }

    private const string CameraFamily = "Contoso.Camera_8wekyb3d8bbwe";

    private static InstalledAppItem Row(OpenedPage page, string name) => Model(page).Apps.Single(app => app.Name == name);

    /// <summary>Two pages over two machines that are alike: one is worked by the buttons, one by the tools.</summary>
    private static async Task<(OpenedPage ByHand, Machine Hand, OpenedPage ByTool, Machine Tool)> TwoMachinesAsync()
    {
        var (hand, tool) = (Machine.New(), Machine.New());
        return (await OpenedPage.OpenAsync(hand.Sample()), hand, await OpenedPage.OpenAsync(tool.Sample()), tool);
    }

    /// <summary>Opens the Advanced options pane of Contoso Camera as the row menu does, and waits for what it scans.</summary>
    private static async Task<AppAdvancedOptionsViewModel> OpenPaneByHandAsync(OpenedPage page, bool move = false)
    {
        if (move) Model(page).ShowMoveCommand.Execute(Row(page, "Contoso Camera"));
        else Model(page).ShowAdvancedOptionsCommand.Execute(Row(page, "Contoso Camera"));
        await Model(page).AdvancedOptions!.Loaded;
        return Model(page).AdvancedOptions!;
    }

    private static JsonObject Camera(JsonObject? more = null)
    {
        var arguments = new JsonObject { ["name"] = "Contoso Camera" };
        foreach (var (key, value) in more ?? []) arguments[key] = value?.DeepClone();
        return arguments;
    }

    [TestMethod]
    [AgentCovers("tool:WindowsApps/uninstall_application")]
    [AgentCovers("action:WindowsApps/WindowsApps_Uninstall")]
    [CoversNode("windowsapps-ai-act-uninstall-application")]
    public void UninstallApplication_AsksFirst_AndUninstallsAsTheRowMenuDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            await Model(byHand).UninstallCommand.ExecuteAsync(Row(byHand, "Contoso Studio"));
            Assert.AreEqual("Contoso Studio", hand.Programs.Uninstalled.Single(), "the menu, once the person has said yes, runs the uninstaller");

            var several = await byTool.CalledAsync("uninstall_application", new JsonObject { ["name"] = "Contoso" });
            StringAssert.Contains(several.AnswerToStep(0), "2 installed applications match");
            var none = await byTool.CalledAsync("uninstall_application", new JsonObject { ["name"] = "Northwind" });
            StringAssert.Contains(none.AnswerToStep(0), "No installed application matches");
            Assert.AreEqual(0, tool.Programs.Uninstalled.Count, "a name that fits two programs, or none, uninstalls nothing");

            var answer = await byTool.AskedFirstAsync("uninstall_application", new JsonObject { ["name"] = "Contoso Studio" }, () => tool.Programs.Uninstalled.Count == 0);

            StringAssert.Contains(answer, "Uninstalled Contoso Studio");
            CollectionAssert.AreEqual(hand.Programs.Uninstalled, tool.Programs.Uninstalled);
            CollectionAssert.AreEqual(Model(byHand).Apps.Select(app => app.Name).ToArray(), Model(byTool).Apps.Select(app => app.Name).ToArray(), "the list is read again");
            Assert.AreEqual(byHand.Context, byTool.Context);
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/modify_application")]
    [AgentCovers("action:WindowsApps/WindowsApps_Modify")]
    [CoversNode("windowsapps-ai-act-modify-application")]
    public void ModifyApplication_AsksFirst_AndStartsTheInstallerAsTheRowMenuDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            Model(byHand).ModifyCommand.Execute(Row(byHand, "Contoso Studio"));
            await byHand.SettleUntilAsync(() => hand.Programs.Modified.Count == 1, "the menu starts the installer");

            var leftover = await byTool.CalledAsync("modify_application", new JsonObject { ["name"] = "Fabrikam Reader" });
            StringAssert.Contains(leftover.AnswerToStep(0), "cannot be modified");

            var answer = await byTool.AskedFirstAsync("modify_application", new JsonObject { ["name"] = "Contoso Studio" }, () => tool.Programs.Modified.Count == 0);
            await byTool.SettleUntilAsync(() => tool.Programs.Modified.Count == 1, "the installer is started");

            StringAssert.Contains(answer, "has been started");
            CollectionAssert.AreEqual(hand.Programs.Modified, tool.Programs.Modified);
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/remove_application_record")]
    [AgentCovers("action:WindowsApps/WindowsApps_RemoveFromList")]
    [CoversNode("windowsapps-ai-act-remove-application-record")]
    public void RemoveApplicationRecord_AsksFirst_AndTakesALeftoverOffTheListAsTheRowMenuDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            await Model(byHand).DeleteRecordCommand.ExecuteAsync(Row(byHand, "Fabrikam Reader"));
            Assert.AreEqual("Fabrikam Reader", hand.Programs.RecordsRemoved.Single());

            var working = await byTool.CalledAsync("remove_application_record", new JsonObject { ["name"] = "Contoso Studio" });
            StringAssert.Contains(working.AnswerToStep(0), "is not a leftover");
            Assert.AreEqual(0, tool.Programs.RecordsRemoved.Count, "a program that can still be uninstalled keeps its entry");

            var answer = await byTool.AskedFirstAsync("remove_application_record", new JsonObject { ["name"] = "Fabrikam Reader" }, () => tool.Programs.RecordsRemoved.Count == 0);

            StringAssert.Contains(answer, "Removed the record of Fabrikam Reader");
            CollectionAssert.AreEqual(Model(byHand).Apps.Select(app => app.Name).ToArray(), Model(byTool).Apps.Select(app => app.Name).ToArray());
            Assert.AreEqual(byHand.Context, byTool.Context);
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/show_application_advanced_options")]
    [AgentCovers("tool:WindowsApps/close_application_advanced_options")]
    [AgentCovers("action:WindowsApps/WindowsApps_AdvancedOptions")]
    [AgentCovers("action:WindowsApps/WindowsApps_ShowMove")]
    [AgentCovers("action:WindowsApps/WindowsApps_AdvancedClose")]
    [CoversNode("windowsapps-ai-act-show-application-advanced-options")]
    [CoversNode("windowsapps-ai-act-close-application-advanced-options")]
    public void ShowApplicationAdvancedOptions_OpensAndClosesThePaneAsTheRowMenuAndItsCloseDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, _, byTool, _) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var win32 = await byTool.CalledAsync("show_application_advanced_options", new JsonObject { ["name"] = "Contoso Studio" });
            StringAssert.Contains(win32.AnswerToStep(0), "Win32 program");
            var section = await byTool.CalledAsync("show_application_advanced_options", Camera(new JsonObject { ["section"] = "elsewhere" }));
            StringAssert.Contains(section.AnswerToStep(0), "only section is 'move'");
            Assert.IsNull(Model(byTool).AdvancedOptions, "nothing opens for a program that has none, or a section that is not one");

            var handPane = await OpenPaneByHandAsync(byHand);
            var run = await byTool.CalledAsync("show_application_advanced_options", Camera());

            run.AssertCalledOnce("show_application_advanced_options");
            Assert.AreEqual(0, run.Approver.BatchRequests, "looking asks nothing");
            var toolPane = Model(byTool).AdvancedOptions!;
            Assert.AreEqual(handPane.Item.Name, toolPane.Item.Name);
            Assert.AreEqual(handPane.MoveHighlighted, toolPane.MoveHighlighted);
            Assert.AreEqual(byHand.Context, byTool.Context);
            StringAssert.Contains(run.AnswerToStep(0), "Drives: C: (current), D:");
            StringAssert.Contains(run.AnswerToStep(0), "Contoso Camera Filters Pack");

            handPane.CloseCommand.Execute(null);
            await byTool.CalledAsync("close_application_advanced_options");
            Assert.IsNull(Model(byHand).AdvancedOptions);
            Assert.IsNull(Model(byTool).AdvancedOptions, "the tool closes the pane as its close button does");

            await OpenPaneByHandAsync(byHand, move: true);
            await byTool.CalledAsync("show_application_advanced_options", Camera(new JsonObject { ["section"] = "move" }));
            Assert.IsTrue(Model(byHand).AdvancedOptions!.MoveHighlighted);
            Assert.IsTrue(Model(byTool).AdvancedOptions!.MoveHighlighted, "section 'move' calls out the Move card as Move… does");
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/show_application_advanced_options")]
    [AgentCovers("action:WindowsApps/WindowsApps_RefreshAddOns")]
    [CoversNode("windowsapps-ai-act-show-application-advanced-options")]
    public void ShowApplicationAdvancedOptions_ReadsTheAddOnsAgain_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var handPane = await OpenPaneByHandAsync(byHand);
            await OpenPaneByHandAsync(byTool);
            hand.Store.InstallAddOn("Contoso Camera Stickers");
            tool.Store.InstallAddOn("Contoso Camera Stickers");
            Assert.AreEqual(2, handPane.AddOns.Count, "the pane lists what it scanned before the install");

            handPane.RefreshAddOnsCommand.Execute(null);
            await byHand.SettleUntilAsync(() => handPane.AddOns.Count == 3, "the button scans again");

            var run = await byTool.CalledAsync("show_application_advanced_options", Camera());

            StringAssert.Contains(run.AnswerToStep(0), "Contoso Camera Stickers");
            CollectionAssert.AreEqual(handPane.AddOns.Select(addOn => addOn.Name).ToArray(), Model(byTool).AdvancedOptions!.AddOns.Select(addOn => addOn.Name).ToArray());
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/repair_application")]
    [AgentCovers("action:WindowsApps/WindowsApps_Repair")]
    [CoversNode("windowsapps-ai-act-repair-application")]
    public void RepairApplication_AsksFirst_AndRepairsAsTheRepairButtonDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var handPane = await OpenPaneByHandAsync(byHand);
            handPane.RepairCommand.Execute(null);
            await byHand.SettleUntilAsync(() => handPane.Status is not null, "the button repairs");

            var answer = await byTool.AskedFirstAsync("repair_application", Camera(), () => tool.Store.Repaired.Count == 0);

            StringAssert.Contains(answer, "Contoso Camera");
            CollectionAssert.AreEqual(hand.Store.Repaired, tool.Store.Repaired);
            Assert.AreEqual(handPane.Status, Model(byTool).AdvancedOptions!.Status);
            Assert.AreEqual(byHand.Context, byTool.Context);
            var win32 = await byTool.CalledAsync("repair_application", new JsonObject { ["name"] = "Contoso Studio" });
            StringAssert.Contains(win32.AnswerToStep(0), "Win32 program");
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/reset_application")]
    [AgentCovers("action:WindowsApps/WindowsApps_Reset")]
    [CoversNode("windowsapps-ai-act-reset-application")]
    public void ResetApplication_AsksFirst_AndResetsAsTheResetButtonDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var handPane = await OpenPaneByHandAsync(byHand);
            await handPane.ResetCommand.ExecuteAsync(null);

            var answer = await byTool.AskedFirstAsync("reset_application", Camera(), () => tool.Store.Reset.Count == 0);

            StringAssert.Contains(answer, "Contoso Camera");
            CollectionAssert.AreEqual(hand.Store.Reset, tool.Store.Reset);
            Assert.AreEqual(handPane.Status, Model(byTool).AdvancedOptions!.Status);
            Assert.AreEqual(byHand.Context, byTool.Context);
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/terminate_application")]
    [AgentCovers("action:WindowsApps/WindowsApps_Terminate")]
    [CoversNode("windowsapps-ai-act-terminate-application")]
    public void TerminateApplication_AsksFirst_AndStopsAsTheTerminateButtonDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var handPane = await OpenPaneByHandAsync(byHand);
            handPane.TerminateCommand.Execute(null);
            await byHand.SettleUntilAsync(() => handPane.Status is not null, "the button stops the app");

            var answer = await byTool.AskedFirstAsync("terminate_application", Camera(), () => tool.Store.Terminated.Count == 0);

            StringAssert.Contains(answer, "2");
            CollectionAssert.AreEqual(hand.Store.Terminated, tool.Store.Terminated);
            Assert.AreEqual(handPane.Status, Model(byTool).AdvancedOptions!.Status, "how many were stopped, as the pane says");
            Assert.AreEqual(byHand.Context, byTool.Context);
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/move_application")]
    [AgentCovers("action:WindowsApps/WindowsApps_Move")]
    [AgentCovers("action:WindowsApps/WindowsApps_MoveVolume")]
    [CoversNode("windowsapps-ai-act-move-application")]
    public void MoveApplication_AsksFirst_AndMovesAsTheDriveAndMoveButtonDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var handPane = await OpenPaneByHandAsync(byHand, move: true);
            handPane.SelectedVolume = handPane.Volumes.Single(volume => volume.MountPoint == @"D:\");
            handPane.MoveCommand.Execute(null);
            await byHand.SettleUntilAsync(() => handPane.Status is not null, "the button moves the app");

            var nowhere = await byTool.CalledAsync("move_application", Camera(new JsonObject { ["drive"] = "Z:" }));
            StringAssert.Contains(nowhere.AnswerToStep(0), "The drives on offer: C:, D:");
            var already = await byTool.CalledAsync("move_application", Camera(new JsonObject { ["drive"] = "c" }));
            StringAssert.Contains(already.AnswerToStep(0), "would change nothing");
            Assert.AreEqual(0, tool.Store.Moved.Count, "a drive that is not on offer, or the one it is on, moves nothing");

            var answer = await byTool.AskedFirstAsync("move_application", Camera(new JsonObject { ["drive"] = "D:" }), () => tool.Store.Moved.Count == 0);

            StringAssert.Contains(answer, "Contoso Camera");
            CollectionAssert.AreEqual(hand.Store.Moved, tool.Store.Moved);
            var toolPane = Model(byTool).AdvancedOptions!;
            Assert.AreEqual(handPane.Status, toolPane.Status);
            Assert.AreEqual(handPane.SelectedVolume!.MountPoint, toolPane.SelectedVolume!.MountPoint, "the dropdown is left on the drive it moved to");
            Assert.AreEqual(handPane.MoveHighlighted, toolPane.MoveHighlighted);
            Assert.AreEqual(byHand.Context, byTool.Context);
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/remove_application_addon")]
    [AgentCovers("action:WindowsApps/WindowsApps_RemoveAddOn")]
    [CoversNode("windowsapps-ai-act-remove-application-addon")]
    public void RemoveApplicationAddon_AsksFirst_AndRemovesAsTheAddOnRemoveDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var handPane = await OpenPaneByHandAsync(byHand);
            await handPane.RemoveAddOnCommand.ExecuteAsync(handPane.AddOns.Single(addOn => addOn.Name.EndsWith("Filters Pack")));
            Assert.AreEqual("Contoso Camera Filters Pack", hand.Store.AddOnsRemoved.Single());

            var several = await byTool.CalledAsync("remove_application_addon", Camera(new JsonObject { ["addon"] = "Contoso Camera" }));
            StringAssert.Contains(several.AnswerToStep(0), "2 add-ons match");
            var none = await byTool.CalledAsync("remove_application_addon", Camera(new JsonObject { ["addon"] = "Northwind" }));
            StringAssert.Contains(none.AnswerToStep(0), "No add-on 'Northwind'");
            Assert.AreEqual(0, tool.Store.AddOnsRemoved.Count);

            var answer = await byTool.AskedFirstAsync("remove_application_addon", Camera(new JsonObject { ["addon"] = "filters" }), () => tool.Store.AddOnsRemoved.Count == 0);

            StringAssert.Contains(answer, "Contoso Camera Filters Pack was removed");
            CollectionAssert.AreEqual(hand.Store.AddOnsRemoved, tool.Store.AddOnsRemoved);
            CollectionAssert.AreEqual(handPane.AddOns.Select(addOn => addOn.Name).ToArray(), Model(byTool).AdvancedOptions!.AddOns.Select(addOn => addOn.Name).ToArray(), "the add-on leaves the pane's list, and the app stays");
            Assert.AreEqual(handPane.Status, Model(byTool).AdvancedOptions!.Status);
        }
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/set_application_background_mode")]
    [AgentCovers("action:WindowsApps/WindowsApps_BackgroundMode")]
    [CoversNode("windowsapps-ai-act-set-application-background-mode")]
    public void SetApplicationBackgroundMode_AsksFirst_AndSetsAsTheDropdownDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, hand, byTool, tool) = await TwoMachinesAsync();
        using (byHand) using (byTool)
        {
            var handPane = await OpenPaneByHandAsync(byHand);
            handPane.SelectedBackgroundMode = handPane.BackgroundModes.Single(option => option.Mode == BackgroundAppMode.Never);
            Assert.AreEqual(BackgroundAppMode.Never, hand.Policy.Get(CameraFamily), "choosing in the dropdown sets the policy");

            var unknown = await byTool.CalledAsync("set_application_background_mode", Camera(new JsonObject { ["mode"] = "sometimes" }));
            StringAssert.Contains(unknown.AnswerToStep(0), "The modes are");

            var answer = await byTool.AskedFirstAsync("set_application_background_mode", Camera(new JsonObject { ["mode"] = "never" }),
                                                      () => tool.Policy.Get(CameraFamily) == BackgroundAppMode.PowerOptimized);

            StringAssert.Contains(answer, "Contoso Camera");
            Assert.AreEqual(hand.Policy.Get(CameraFamily), tool.Policy.Get(CameraFamily));
            var toolPane = Model(byTool).AdvancedOptions!;
            Assert.AreEqual(handPane.SelectedBackgroundMode, toolPane.SelectedBackgroundMode);
            Assert.AreEqual(handPane.Status, toolPane.Status);
        }
    });
}
