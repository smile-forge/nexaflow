using System.Text.Json.Nodes;

using Microsoft.Win32;

using Nexaflow.Features.WindowsRegistry.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the registry page, rooted at a key the test makes under <c>HKCU\Software\Nexaflow.Tests</c> and removes: what the
/// model is told of it, what the reads answer and what the two writes leave in it. Nothing outside that key is written, and no write
/// needs elevating.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-registry-ai-act")]
public class WindowsRegistryAgentTests
{
    /// <summary>The page rooted at a key holding two values and one subkey with a value of its own.</summary>
    private static void OnUi(Func<OpenedPage, RegistryKey, string, Task> body)
    {
        var path = $@"Software\Nexaflow.Tests\{Guid.NewGuid():N}";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
            key.SetValue("Greeting", "hello", RegistryValueKind.String);
            key.SetValue("Retries", 3, RegistryValueKind.DWord);
            using (var child = key.CreateSubKey("Child"))
                child.SetValue("Inner", "deeper", RegistryValueKind.String);

            AgentTest.OnUi(PageSamples.Registry(path), page => body(page, key, path));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    private static RegistryViewModel Model(OpenedPage page) => (RegistryViewModel)page.ViewModel;

    private static JsonObject Value(string name, string value, string? type = null)
    {
        var arguments = new JsonObject { ["name"] = name, ["value"] = value };
        if (type is not null) arguments["type"] = type;
        return arguments;
    }

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:WindowsRegistry")]
    [CoversNode("win-registry-ai-context")]
    public void TheModelIsToldWhereThePageIsAndWhatTheKeyHolds() => OnUi(async (page, _, path) =>
    {
        var asked = await page.AskAsync("Where am I?", ModelPlays.Answering("At a test key."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, $@"HKCU\{path}");
        StringAssert.Contains(told, "(1 subkey, 3 values)");
        Assert.IsFalse(told.Contains("hello"), "what a value holds is read by asking for it");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_list_subkeys")]
    [CoversNode("win-registry-ai-act-registry-list-subkeys")]
    public void ListSubkeys_NamesThoseBelow_AndSaysWhenThereIsNoSuchKey() => OnUi(async (page, _, _) =>
    {
        var run = await page.CalledAsync("registry_list_subkeys");

        run.AssertCalledOnce("registry_list_subkeys");
        StringAssert.Contains(run.AnswerToStep(0), "Child");

        var missing = await page.CalledAsync("registry_list_subkeys", new JsonObject { ["path"] = "Northwind" });
        StringAssert.Contains(missing.AnswerToStep(0), "There is no readable key");

        var above = await page.CalledAsync("registry_list_subkeys", new JsonObject { ["path"] = @"..\.." });
        StringAssert.Contains(above.AnswerToStep(0), "Only downward");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_get_values")]
    [CoversNode("win-registry-ai-act-registry-get-values")]
    public void GetValues_ReadsTheKey_AndMovesThePageToTheOneAsked() => OnUi(async (page, _, path) =>
    {
        var run = await page.CalledAsync("registry_get_values");

        run.AssertCalledOnce("registry_get_values");
        StringAssert.Contains(run.AnswerToStep(0), "hello");
        StringAssert.Contains(run.AnswerToStep(0), "Retries");

        var missing = await page.CalledAsync("registry_get_values", new JsonObject { ["path"] = "Northwind" });
        StringAssert.Contains(missing.AnswerToStep(0), "There is no readable key");
        Assert.AreEqual($@"HKCU\{path}", Model(page).CurrentKeyPath, "the page does not go to a key that is not there");

        var below = await page.CalledAsync("registry_get_values", new JsonObject { ["path"] = "Child" });
        StringAssert.Contains(below.AnswerToStep(0), "deeper");
        Assert.AreEqual($@"HKCU\{path}\Child", Model(page).CurrentKeyPath);
    });

    // ── Writing, under the test's own key ─────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_set_value")]
    [CoversNode("win-registry-ai-act-registry-set-value")]
    public void SetValue_AsksFirst_AndChangesOnlyAValueThatIsThere() => OnUi(async (page, key, _) =>
    {
        var declined = await page.CalledAsync("registry_set_value", Value("Greeting", "goodbye"),
                                              approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual("hello", key.GetValue("Greeting"));

        var run = await page.CalledAsync("registry_set_value", Value("Greeting", "goodbye"));

        run.AssertCalledOnce("registry_set_value");
        Assert.AreEqual("goodbye", key.GetValue("Greeting"));
        Assert.AreEqual("goodbye", Model(page).Values.Single(v => v.RawName == "Greeting").Data);

        var absent = await page.CalledAsync("registry_set_value", Value("Absent", "x", "String"));

        StringAssert.Contains(absent.AnswerToStep(0), "Value 'Absent' does not exist");
        Assert.IsNull(key.GetValue("Absent"), "a change makes nothing new");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_insert_value")]
    [CoversNode("win-registry-ai-act-registry-insert-value")]
    public void InsertValue_AsksFirst_AndWritesOverNothing() => OnUi(async (page, key, _) =>
    {
        var declined = await page.CalledAsync("registry_insert_value", Value("Limit", "0x10", "DWord"),
                                              approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.IsNull(key.GetValue("Limit"));

        var run = await page.CalledAsync("registry_insert_value", Value("Limit", "0x10", "DWord"));

        run.AssertCalledOnce("registry_insert_value");
        Assert.AreEqual(16, key.GetValue("Limit"));
        Assert.AreEqual(RegistryValueKind.DWord, key.GetValueKind("Limit"));

        var taken = await page.CalledAsync("registry_insert_value", Value("Greeting", "over", "String"));

        StringAssert.Contains(taken.AnswerToStep(0), "Value 'Greeting' already exists");
        Assert.AreEqual("hello", key.GetValue("Greeting"));
    });

    [TestMethod]
    [AgentCovers("action:WindowsRegistry/Registry_PromptConfirm")]
    [AgentCovers("action:WindowsRegistry/Registry_ModifyValue")]
    [CoversNode("win-registry-ai-act-registry-set-value")]
    public void ThePromptsOk_WritesWhatTheSetToolWrites() => OnUi(async (page, key, _) =>
    {
        Model(page).EditValueCommand.Execute(Model(page).Values.Single(v => v.RawName == "Greeting"));
        Model(page).InputPrompt!.Value = "goodbye";
        page.Settle();
        page.Press("Registry_PromptConfirm");
        await page.SettleUntilAsync(() => key.GetValue("Greeting") as string == "goodbye", "the prompt's OK writes the value");
        var byHand = (Data: key.GetValue("Greeting"), Kind: key.GetValueKind("Greeting"));

        key.SetValue("Greeting", "hello", RegistryValueKind.String);
        await page.CalledAsync("registry_set_value", Value("Greeting", "goodbye"));

        Assert.AreEqual(byHand, (key.GetValue("Greeting"), key.GetValueKind("Greeting")));
    });

    [TestMethod]
    [AgentCovers("action:WindowsRegistry/Registry_NewValue")]
    [AgentCovers("action:WindowsRegistry/Registry_NewValue_String")]
    [AgentCovers("action:WindowsRegistry/Registry_NewValue_ExpandString")]
    [AgentCovers("action:WindowsRegistry/Registry_NewValue_MultiString")]
    [AgentCovers("action:WindowsRegistry/Registry_NewValue_DWord")]
    [AgentCovers("action:WindowsRegistry/Registry_NewValue_QWord")]
    [AgentCovers("action:WindowsRegistry/Registry_NewValue_Binary")]
    [CoversNode("win-registry-ai-act-registry-insert-value")]
    public void TheNewValueMenu_MakesWhatTheInsertToolMakes_OfEveryKind() => OnUi(async (page, key, _) =>
    {
        var empties = new (string Kind, string Wire)[]
        {
            ("String", ""), ("ExpandString", ""), ("MultiString", ""), ("DWord", "0"), ("QWord", "0"), ("Binary", ""),
        };
        foreach (var (kind, wire) in empties)
        {
            Model(page).NewValueCommand.Execute(kind);
            Model(page).InputPrompt!.Value = "ByHand" + kind;
            page.Settle();
            page.Press("Registry_PromptConfirm");
            await page.SettleUntilAsync(() => key.GetValue("ByHand" + kind) is not null, "the prompt's OK makes the " + kind + " value");

            await page.CalledAsync("registry_insert_value", Value("ByTool" + kind, wire, kind));

            Assert.AreEqual(key.GetValueKind("ByHand" + kind), key.GetValueKind("ByTool" + kind), kind);
            Assert.AreEqual(key.GetValue("ByHand" + kind)?.ToString(), key.GetValue("ByTool" + kind)?.ToString(), kind);
        }
    });

    // ── Searching ─────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/search_page")]
    [CoversNode("win-registry-search")]
    public void SearchPage_FindsKeysByWhatTheirValuesHold_AndStaysWhereItIs() => OnUi(async (page, _, path) =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "deeper" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), $@"id=HKCU\{path}\Child");
        Assert.AreEqual($@"HKCU\{path}", Model(page).CurrentKeyPath, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/show_search_results")]
    [CoversNode("win-registry-search")]
    public void ShowSearchResults_GoesToTheKeyChosen() => OnUi(async (page, _, path) =>
    {
        var chosen = System.Text.Json.JsonSerializer.Serialize(new { ids = new[] { $@"HKCU\{path}\Child" } });
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"deeper"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", chosen),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Take me there.", model);

        Assert.AreEqual($@"HKCU\{path}\Child", Model(page).CurrentKeyPath);
    });

    // ── Keys and values, under the test's own key, with the shell a test's ──────

    private static void OnUiDoubled(DoubledShell shell, Func<OpenedPage, RegistryKey, string, Task> body)
    {
        var path = $@"Software\Nexaflow.Tests\{Guid.NewGuid():N}";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
            key.SetValue("Greeting", "hello", RegistryValueKind.String);
            key.SetValue("Retries", 3, RegistryValueKind.DWord);
            using (var child = key.CreateSubKey("Child"))
                child.SetValue("Inner", "deeper", RegistryValueKind.String);

            AgentTest.OnUi(PageSamples.RegistryDoubled(path, shell), page => body(page, key, path));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    private static JsonObject Named(string name, string field = "name") => new() { [field] = name };

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_create_key")]
    [AgentCovers("action:WindowsRegistry/Registry_NewKey")]
    [CoversNode("win-registry-ai-act-registry-create-key")]
    public void CreateKey_AsksFirst_AndMakesWhatTheNewKeyPromptMakes() => OnUiDoubled(new DoubledShell(), async (page, key, path) =>
    {
        Model(page).NewKeyCommand.Execute(null);
        Model(page).InputPrompt!.Value = "ByHand";
        Model(page).InputPrompt!.ConfirmCommand.Execute(null);
        await page.SettleUntilAsync(() => key.OpenSubKey("ByHand") is not null, "the prompt's OK makes the key");
        Model(page).NavigateTo($@"HKCU\{path}");

        var answer = await page.AskedFirstAsync("registry_create_key", Named("ByTool"), () => key.OpenSubKey("ByTool") is null);

        StringAssert.Contains(answer, "Created");
        Assert.IsNotNull(key.OpenSubKey("ByTool"));
        Assert.AreEqual($@"HKCU\{path}\ByTool", Model(page).CurrentKeyPath, "the page goes into the key it made, as the prompt does");
        Model(page).NavigateTo($@"HKCU\{path}");
        var again = await page.CalledAsync("registry_create_key", Named("ByTool"));
        StringAssert.Contains(again.AnswerToStep(0), "already there");
        var bad = await page.CalledAsync("registry_create_key", Named(@"a\b"));
        StringAssert.Contains(bad.AnswerToStep(0), "is not a name a key can have");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_rename_key")]
    [AgentCovers("action:WindowsRegistry/Registry_RenameKey")]
    [CoversNode("win-registry-ai-act-registry-rename-key")]
    public void RenameKey_AsksFirst_AndRenamesAsTheRenamePromptDoes() => OnUiDoubled(new DoubledShell(), async (page, key, path) =>
    {
        Model(page).NavigateTo($@"HKCU\{path}\Child");
        Model(page).RenameKeyCommand.Execute(null);
        Model(page).InputPrompt!.Value = "ChildByHand";
        Model(page).InputPrompt!.ConfirmCommand.Execute(null);
        await page.SettleUntilAsync(() => key.OpenSubKey("ChildByHand") is not null, "the prompt's OK renames the key");
        var byHand = Model(page).CurrentKeyPath;
        Model(page).NavigateTo($@"HKCU\{path}");

        var answer = await page.AskedFirstAsync("registry_rename_key", new JsonObject { ["path"] = "ChildByHand", ["new_name"] = "ChildByTool" },
                                                () => key.OpenSubKey("ChildByHand") is not null);

        StringAssert.Contains(answer, "ChildByTool");
        Assert.IsNull(key.OpenSubKey("ChildByHand"));
        Assert.AreEqual("deeper", key.OpenSubKey("ChildByTool")!.GetValue("Inner"), "the values go with the key");
        Assert.AreEqual(byHand.Replace("ChildByHand", "ChildByTool"), Model(page).CurrentKeyPath);
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_delete_key")]
    [AgentCovers("action:WindowsRegistry/Registry_DeleteKey")]
    [CoversNode("win-registry-ai-act-registry-delete-key")]
    public void DeleteKey_AsksFirst_AndDeletesAsTheDeleteButtonDoes() => OnUiDoubled(new DoubledShell(), async (page, key, path) =>
    {
        using (var spare = key.CreateSubKey("Spare")) spare.SetValue("Here", 1);
        Model(page).NavigateTo($@"HKCU\{path}\Spare");
        await Model(page).DeleteKeyCommand.ExecuteAsync(null);
        Assert.IsNull(key.OpenSubKey("Spare"), "the button, once the person has said yes, deletes the key");
        Assert.AreEqual($@"HKCU\{path}", Model(page).CurrentKeyPath, "and goes to its parent");

        var missing = await page.CalledAsync("registry_delete_key", Named("Northwind", "path"));
        StringAssert.Contains(missing.AnswerToStep(0), "There is no readable key");
        var none = await page.CalledAsync("registry_delete_key", new JsonObject());
        StringAssert.Contains(none.AnswerToStep(0), "No 'path' provided");

        var answer = await page.AskedFirstAsync("registry_delete_key", Named("Child", "path"), () => key.OpenSubKey("Child") is not null);

        StringAssert.Contains(answer, "Deleted");
        Assert.IsNull(key.OpenSubKey("Child"), "the key and what it held are gone");
        Assert.AreEqual($@"HKCU\{path}", Model(page).CurrentKeyPath);
        Assert.AreEqual("hello", key.GetValue("Greeting"), "nothing else was touched");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_delete_value")]
    [AgentCovers("action:WindowsRegistry/Registry_DeleteValue")]
    [CoversNode("win-registry-ai-act-registry-delete-value")]
    public void DeleteValue_AsksFirst_AndDeletesAsTheDeleteButtonDoes() => OnUiDoubled(new DoubledShell(), async (page, key, _) =>
    {
        key.SetValue("ByHand", "x");
        key.SetValue("ByTool", "x");
        Model(page).Refresh();
        await Model(page).DeleteValueCommand.ExecuteAsync(Model(page).Values.Single(v => v.RawName == "ByHand"));
        Assert.IsNull(key.GetValue("ByHand"), "the button, once the person has said yes, deletes the value");

        var missing = await page.CalledAsync("registry_delete_value", Named("Absent"));
        StringAssert.Contains(missing.AnswerToStep(0), "does not exist");
        var unnamed = await page.CalledAsync("registry_delete_value", Named(""));
        StringAssert.Contains(unnamed.AnswerToStep(0), "default value cannot be deleted");

        var answer = await page.AskedFirstAsync("registry_delete_value", Named("ByTool"), () => key.GetValue("ByTool") is not null);

        StringAssert.Contains(answer, "Deleted");
        Assert.IsNull(key.GetValue("ByTool"));
        Assert.IsNull(Model(page).Values.FirstOrDefault(v => v.RawName == "ByTool"), "the page shows the key as it now is");
        Assert.AreEqual("hello", key.GetValue("Greeting"));
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_export_key")]
    [AgentCovers("action:WindowsRegistry/Registry_Export")]
    [AgentCovers("action:WindowsRegistry/Registry_ExportKey")]
    [CoversNode("win-registry-ai-act-registry-export-key")]
    public void ExportKey_AsksFirst_AndWritesWhatTheExportButtonWrites() => OnUiDoubled(new DoubledShell(), async (page, key, path) =>
    {
        var folder = TestTemp.CreateSubdirectory("agent-reg-").FullName;
        var byHand = Path.Combine(folder, "hand.reg");
        var byTool = Path.Combine(folder, "tool.reg");
        var shell = new DoubledShell { PicksSave = byHand };
        using var opened = await OpenedPage.OpenAsync(PageSamples.RegistryDoubled(path, shell));

        await Model(opened).ExportCommand.ExecuteAsync(null);
        Assert.IsTrue(File.Exists(byHand), "the button writes the file picked");

        var notReg = await opened.CalledAsync("registry_export_key", Named(Path.Combine(folder, "x.txt"), "file"));
        StringAssert.Contains(notReg.AnswerToStep(0), "full path of a .reg file");

        var answer = await opened.AskedFirstAsync("registry_export_key", Named(byTool, "file"), () => !File.Exists(byTool));

        StringAssert.Contains(answer, "Exported");
        Assert.IsTrue(File.Exists(byTool));
        Assert.AreEqual(File.ReadAllText(byHand), File.ReadAllText(byTool), "the same key, the same file");
        StringAssert.Contains(File.ReadAllText(byTool), "Greeting");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_import_file")]
    [AgentCovers("action:WindowsRegistry/Registry_Import")]
    [CoversNode("win-registry-ai-act-registry-import-file")]
    public void ImportFile_AsksFirst_AndMergesWhatTheImportButtonMerges() => OnUiDoubled(new DoubledShell(), async (page, key, path) =>
    {
        var folder = TestTemp.CreateSubdirectory("agent-reg-").FullName;
        string RegFile(string name, string value)
        {
            var file = Path.Combine(folder, name + ".reg");
            File.WriteAllText(file, $"Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\{path}]\r\n\"{name}\"=\"{value}\"\r\n", System.Text.Encoding.Unicode);
            return file;
        }

        var byHand = RegFile("FromHand", "merged");
        var byTool = RegFile("FromTool", "merged");
        var shell = new DoubledShell { PicksFile = byHand };
        using var opened = await OpenedPage.OpenAsync(PageSamples.RegistryDoubled(path, shell));

        await Model(opened).ImportCommand.ExecuteAsync(null);
        Assert.AreEqual("merged", key.GetValue("FromHand"), "the button merges the file picked");
        Assert.IsTrue(Model(opened).Values.Any(v => v.RawName == "FromHand"), "and shows the key again");

        var notReg = await opened.CalledAsync("registry_import_file", Named(Path.Combine(folder, "x.txt"), "file"));
        StringAssert.Contains(notReg.AnswerToStep(0), "full path of a .reg file");
        var absent = await opened.CalledAsync("registry_import_file", Named(Path.Combine(folder, "absent.reg"), "file"));
        StringAssert.Contains(absent.AnswerToStep(0), "There is no file");

        var answer = await opened.AskedFirstAsync("registry_import_file", Named(byTool, "file"), () => key.GetValue("FromTool") is null);

        StringAssert.Contains(answer, "Imported");
        Assert.AreEqual("merged", key.GetValue("FromTool"), "the tool merges the same way");
        Assert.IsTrue(Model(opened).Values.Any(v => v.RawName == "FromTool"), "and shows the key again, as the button does");
        Assert.AreEqual("hello", key.GetValue("Greeting"), "nothing the files do not name was touched");
    });
}
