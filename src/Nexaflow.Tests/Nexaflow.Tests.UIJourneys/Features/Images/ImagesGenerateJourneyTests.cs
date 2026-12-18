using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.Features.Images.UI;

/// <summary>
/// A picture drawn from the file view's New picker, the user driving. In a workspace that draws pictures with Z-Image
/// Turbo, New offers Gen Image: chosen, it shows what to draw and what Z-Image offers — its three shapes and a seed, and
/// nothing it does not take — and Create draws the picture in the background into the folder under the name given.
/// <para>
/// <c>NEXAFLOW_TEST_STORE</c> names the test model store, holding Z-Image Turbo as the app keeps it, each file verified, which the
/// app is started on as its <c>NEXAFLOW_AI_DIR</c>; without it the journey is inconclusive.
/// </para>
/// Interactive desktop only — run with <c>--filter "TestCategory=UI"</c>.
/// </summary>
[TestClass]
[TestCategory("UI")]
[TestCategory("OwnedModel")]
[CoversNode("images-gen-image")]
public class ImagesGenerateJourneyTests : ImageEditJourneyBase
{
    /// <summary>A picture drawn from the New picker, then one drawn into a canvas on Artist's start screen, then variations drawn into
    /// it to choose from, then one of them recalled from the history and more like it drawn: all by Z-Image Turbo, the workspace's alone.</summary>
    [TestMethod]
    [SecondLaunch(SecondLaunchReason.SecondState, "The workspace draws with Z-Image Turbo from the app's own model folder; without it the journey is inconclusive, and the Images journey runs without.")]
    [CoversNode("images-start")]
    [CoversNode("images-variations")]
    [CoversNode("images-made-with")]
    [CoversNode("images-generation-history")]
    public void ImagesGenerate_Journey()
    {
        RunStep("a picture drawn from the New picker lands in the folder under its name", APictureDrawnFromTheNewPickerLandsInTheFolderUnderItsName);
        RunStep("a picture drawn into a canvas arrives as a layer, and Generate layer can be let go or stopped", () => { OpenArtistStartScreen(); CanvasGeneratesAsALayer(); });
        RunStep("variations drawn into the canvas are chosen from, kept, and how a layer was made drawn again", CanvasDrawsVariationsToChooseFrom);
        RunStep("every picture drawn is in the history, from which one is recalled and more like it drawn", TheHistoryDrawsAgain);
        AssertJourney();
    }
    private const string AiDirVariable = "NEXAFLOW_TEST_STORE";

    private string _aiDir = "";
    private string _folder = "";

    /// <summary>The first picture loads Z-Image's parts before it draws; the variations after it are several pictures more.</summary>
    protected override TimeSpan JourneyBudget => TimeSpan.FromMinutes(12);

    protected override IReadOnlyDictionary<string, string> LaunchEnvironment =>
        new Dictionary<string, string> { ["NEXAFLOW_AI_DIR"] = _aiDir };

    /// <summary>
    /// A workspace open on an empty folder, drawing pictures with Z-Image Turbo alone: its own models already set up, so none the
    /// folder also holds — HiDream for high quality — is given a job it was not.
    /// </summary>
    protected override void SeedConfig(string configDir)
    {
        var aiDir = Environment.GetEnvironmentVariable(AiDirVariable);
        if (string.IsNullOrEmpty(aiDir) || !Directory.Exists(aiDir))
        {
            Assert.Inconclusive($"{AiDirVariable} names no folder of Nexaflow's own models on this machine.");
            return;
        }
        OwnedModelFolder.RequirePictureCheck(aiDir, AiDirVariable);
        _aiDir  = aiDir;
        _folder = Path.Combine(TestTemp.Root, "nexaflow-gen-image-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);

        var version = FileVersionInfo.GetVersionInfo(BuiltOutput.App).FileVersion ?? "1.0.0.0";
        var workspaces = Path.Combine(configDir, "workcontexts");
        Directory.CreateDirectory(workspaces);
        File.WriteAllText(Path.Combine(workspaces, $"config_{version}.json"), $$"""
            {
              "ConfigName": "workcontexts",
              "FriendlyName": "Workspaces",
              "Contexts": [
                {
                  "DefaultTabs": [
                    { "PageKind": "FileSystem", "PageParams": { "mode": "path", "path": {{JsonSerializer.Serialize(_folder)}} }, "Pane": 0, "Title": "pictures", "IsActive": true }
                  ],
                  "LastSessionTabs": [],
                  "Name": "Default",
                  "Color": "#5B8CFF",
                  "Icon": "⬡"
                }
              ]
            }
            """);
        var abilities = Path.Combine(configDir, "Contexts", "Default", "ai-abilities");
        Directory.CreateDirectory(abilities);
        File.WriteAllText(Path.Combine(abilities, $"config_{version}.json"), """
            {
              "ConfigName": "ai-abilities",
              "FriendlyName": "AI",
              "Columns": [
                { "Id": "draw", "ProviderName": "Nexaflow", "Model": "z-image-turbo", "Kind": "ImageGeneration", "AssemblyFileName": "Nexaflow.Providers.AiHost.dll" }
              ],
              "Assignments": {
                "ImageGeneration": [ "draw" ]
              },
              "LocalSeeded": true
            }
            """);
    }

    [TestCleanup]
    public void CleanupFolder()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); } catch { }
    }

    private void APictureDrawnFromTheNewPickerLandsInTheFolderUnderItsName()
    {
        CheckDoes("New opens the picker", "NewMenuAction", () => WaitForId("CreateFileNameBox", 6) is not null, 10);
        CheckDoes("Gen Image shows what it draws with", "GenerateImageCreateAction", () => WaitForId("Images_GenerateOptions", 6) is not null);
        NeedsHere("Images_GenerateDownload", "Z-Image Turbo");
        CheckPresent("Its options sit in the picker", "Images_GeneratePrompt");
        Check("Z-Image is offered with no other quality, size, detail, keep-out or transparency", () =>
            FindInAppWindows("Images_GenerateQuality") is null && FindInAppWindows("Images_GenerateSize") is null
            && FindInAppWindows("Images_GenerateDetail") is null && FindInAppWindows("Images_GenerateKeepOut") is null
            && FindInAppWindows("Images_GenerateTransparent") is null);
        Check("Create waits for what to draw", () => WaitForId("FileSystem_CreateConfirm") is { } create && !create.IsEnabled);

        Check("What to draw is typed", () => TypeInto("Images_GeneratePrompt", "A lighthouse on a cliff at dusk, oil painting"));
        Check("Its three shapes are offered, and landscape picked", () => PickShape(1));
        Check("A seed is typed", () => TypeInto("Images_GenerateSeed", "42"));
        Check("The name is given", () => TypeInto("CreateFileNameBox", "lighthouse"));
        Check("Create is offered now", () => WaitForFs(() => WaitForId("FileSystem_CreateConfirm")?.IsEnabled == true, 2));

        CheckDoes("Create closes the picker and sets the picture drawing", "FileSystem_CreateConfirm", () => WaitForGone("CreateFileNameBox", 4));
        Check("The picture lands in the folder under its name", () =>
            WaitForFs(() => File.Exists(Path.Combine(_folder, "lighthouse.png")), Affordable(180)));

        
    }

    /// <summary>Picks the shape at <paramref name="index"/> of the three Z-Image draws.</summary>
    private bool PickShape(int index)
    {
        if (WaitForId("Images_GenerateShape")?.AsComboBox() is not { } shapes || shapes.Items.Length != 3) return false;
        var picked = shapes.Select(index);
        return WaitForFs(() => shapes.SelectedItem?.Name == picked.Name, 2);
    }

    private void CanvasGeneratesAsALayer()
    {
        CheckPresent("The start screen shows", "Images_Start", 15);
        Check("What to draw is described", () => TypeInto("Images_GeneratePrompt", "A lighthouse on a cliff at dusk, oil painting"));
        CheckDoes("Generate opens the canvas, the picture shown drawing in its layers", "Images_StartGenerate",
                  () => WaitForFs(() => Exists("Image_LayersPanel"), 15) && WaitForFs(() => Exists("Image_LayersPendingStop"), 5));
        Check("The picture arrives as the canvas's first layer", () => WaitForFs(() => !Exists("Image_LayersPendingStop") && LayerCount() == 2, Affordable(240)));

        CheckPresent("What is being generated shows in the layers panel, beneath its heading", "Image_LayersPictures");
        CheckDoes("Generate layer is set up", "Image_LayersGenerate", () => WaitForFs(() => Exists("Image_LayersGenerateGo"), 3));
        CheckDoes("and let go", "Image_LayersGenerateCancel", () => WaitForGone("Image_LayersGenerateGo", 3));
        CheckDoes("Generate layer again", "Image_LayersGenerate", () => WaitForFs(() => Exists("Image_LayersGenerateGo"), 3));
        Check("What to draw is described", () => TypeInto("Images_GeneratePrompt", "Gulls in flight"));
        CheckDoes("Set going, it shows drawing", "Image_LayersGenerateGo", () => WaitForFs(() => Exists("Image_LayersPendingStop"), 5));
        CheckDoes("Stopped, it goes, adding nothing", "Image_LayersPendingStop", () => WaitForGone("Image_LayersPendingStop", 10) && LayerCount() == 2);


    }

    /// <summary>The name a layer drawn for "A rowing boat on a calm sea" is known by: its first words.</summary>
    private const string KeptLayer = "A rowing boat on a…";

    /// <summary>
    /// Variations drawn into the canvas: Z-Image's own settings, fewer steps, two asked for at once, each shown on the canvas in turn,
    /// two more drawn into the same strip, and all four kept as one group; then two more, one kept, and how that layer was drawn —
    /// from Made with and from the layer's menu — recalled and drawn again as variations, which are let go. Made with's reading
    /// out and Copy prompt need no model, and are the Images edit journey's.
    /// </summary>
    private void CanvasDrawsVariationsToChooseFrom()
    {
        CheckDoes("Generate layer is set up", "Image_LayersGenerate", () => WaitForFs(() => Exists("Image_LayersGenerateGo"), 3));
        Check("What to draw is described", () => TypeInto("Images_GeneratePrompt", "A rowing boat on a calm sea"));
        CheckPresent("More settings are offered for what Z-Image lets be chosen", "Images_SamplerSettings");
        CheckDoes("and open on its steps", "Images_SamplerMore", () => WaitForFs(() => Exists("Images_SamplerSteps"), 3));
        Check("No guidance or LoRA strength is offered: Z-Image Turbo takes neither", () =>
            FindInAppWindows("Images_SamplerGuidance") is null && FindInAppWindows("Images_SamplerLoraStrength") is null);
        Check("Fewer steps are typed", () => TypeInto("Images_SamplerSteps", "4") && StepsText() == "4");
        CheckDoes("Reset gives the model its own back", "Images_SamplerReset", () => WaitForFs(() => StepsText() != "4", 2));
        Check("Fewer steps are typed again", () => TypeInto("Images_SamplerSteps", "4") && StepsText() == "4");
        Check("Two are asked for at once", () => PickHowMany(2));

        int layers = LayerCount();
        CheckDoes("Set going, the strip holds a place for each", "Image_LayersGenerateGo", () => WaitForFs(() => VariationCount() == 2, 5));
        CheckPresent("Its pictures are listed in the strip", "Image_VariationsList");
        Check("Both arrive, ready to choose from", () => WaitForFs(() => Enabled("Image_VariationsKeepAll"), Affordable(240)));
        CheckDoes("→ shows the other on the canvas, laying nothing", "Image_VariationsNext", () => LayerCount() == layers);
        CheckDoes("← shows the first again", "Image_VariationsPrevious", () => LayerCount() == layers);
        CheckDoes("Choosing one by its picture shows it", "Image_VariationsChoose", () => LayerCount() == layers);
        CheckDoes("More draws two more into the same strip", "Image_VariationsMore", () => WaitForFs(() => VariationCount() == 4, 5));
        Check("They arrive", () => WaitForFs(() => Enabled("Image_VariationsMore"), Affordable(240)));
        CheckDoes("Keep all lays them as one group", "Image_VariationsKeepAll", () => WaitForGone("Image_Variations", 10) && LayerCount() > layers);

        CheckDoes("Generate layer again", "Image_LayersGenerate", () => WaitForFs(() => Exists("Image_LayersGenerateGo"), 3));
        Check("Two are asked for", () => PickHowMany(2));
        layers = LayerCount();
        CheckDoes("Set going", "Image_LayersGenerateGo", () => WaitForFs(() => VariationCount() == 2, 5));
        Check("One arrives", () => WaitForFs(() => Enabled("Image_VariationsKeep"), Affordable(240)));
        CheckDoes("Keep lays the one shown, and only it", "Image_VariationsKeep", () => WaitForGone("Image_Variations", 10) && LayerCount() == layers + 1);

        CheckDoes("The layer kept carries how it was drawn: Made with opens on it", "Image_MadeWith", () => WaitForFs(() => Exists("Image_MadeWithRecall"), 3));
        CheckDoes("Recall sets Generate layer up as it was made", "Image_MadeWithRecall", () => WaitForFs(() => Exists("Image_LayersGenerateGo"), 3));
        CheckDoes("and is let go", "Image_LayersGenerateCancel", () => WaitForGone("Image_LayersGenerateGo", 3));
        CheckDoes("Made with opens again", "Image_MadeWith", () => WaitForFs(() => Exists("Image_MadeWithMore"), 3));
        CheckDoes("More like this draws as many as Z-Image draws at once", "Image_MadeWithMore", () => WaitForFs(() => VariationCount() == 4, 5));
        CheckDoes("Discard keeps none of them", "Image_VariationsDiscard", () => WaitForGone("Image_Variations", 10) && LayerCount() == layers + 1);

        Check("The layer's menu's Recall sets Generate layer up", () => LayerMenu(KeptLayer, "Image_LayersRecall") && WaitForFs(() => Exists("Image_LayersGenerateGo"), 3));
        CheckDoes("and is let go", "Image_LayersGenerateCancel", () => WaitForGone("Image_LayersGenerateGo", 3));
        Check("Its More like this draws variations of it", () => LayerMenu(KeptLayer, "Image_LayersMoreLike") && WaitForFs(() => VariationCount() == 4, 5));
        CheckDoes("which are let go", "Image_VariationsDiscard", () => WaitForGone("Image_Variations", 10) && LayerCount() == layers + 1);
    }

    /// <summary>What the variations step drew is all in the workspace's history — the variations let go as much as those kept — from
    /// which one is recalled and more like it drawn.</summary>
    private void TheHistoryDrawsAgain()
    {
        const string Asked = "A rowing boat on a calm sea";
        CheckDoes("Generate layer is set up", "Image_LayersGenerate", () => WaitForFs(() => Exists("Images_History"), 3));
        CheckDoes("History, beside How many, opens every picture the workspace drew", "Images_History", () => WaitForFs(() => Exists("Image_HistorySearch"), 10));
        Check("The variations let go are there as well as those kept", () => TypeInto("Image_HistorySearch", "rowing boat") && WaitForFs(() => HistoryCards(Asked) >= 8, 10));
        Check("One is chosen", () =>
        {
            HistoryCard(Asked)?.Click();
            return WaitForFs(() => Enabled("Image_HistoryRecall"), 5);
        });
        CheckDoes("Recall opens a canvas to draw it again, set up as it was drawn", "Image_HistoryRecall",
                  () => WaitForFs(() => Exists("Images_Start") && PromptText() == Asked, 10));
        Check("Back on the history", () => ShowTab("TabItem_Images") && WaitForFs(() => Exists("Image_HistorySearch"), 5));
        Check("The one chosen still", () =>
        {
            HistoryCard(Asked)?.Click();
            return WaitForFs(() => Enabled("Image_HistoryMore"), 5);
        });
        CheckDoes("More like this sets a canvas up to draw as many as Z-Image draws at once", "Image_HistoryMore",
                  () => WaitForFs(() => Exists("Images_Start") && PromptText() == Asked
                                        && WaitForId("Images_HowMany", 1)?.AsListBox() is { Items.Length: > 1 } many && many.SelectedItem?.Name == many.Items[^1].Name, 10));
        CheckDoes("and draws them, to choose from", "Images_StartGenerate", () => WaitForFs(() => VariationCount() == 4, 15));
        Check("They arrive", () => WaitForFs(() => Enabled("Image_VariationsKeepAll"), Affordable(300)));
        CheckDoes("History, from the strip, holds them too", "Image_VariationsHistory", () => WaitForFs(() => Exists("Image_HistorySearch"), 10));
    }

    /// <summary>The History page's first card named <paramref name="name"/>.</summary>
    private AutomationElement? HistoryCard(string name) => FindInAppWindows("Image_Album")?.FindFirstDescendant(cf => cf.ByName(name));

    /// <summary>How many of the History page's cards are named <paramref name="name"/>.</summary>
    private int HistoryCards(string name) => FindInAppWindows("Image_Album")?.FindAllDescendants(cf => cf.ByName(name)).Length ?? 0;

    /// <summary>What Gen Image's form says to draw.</summary>
    private string? PromptText() => FindInAppWindows("Images_GeneratePrompt")?.AsTextBox().Text;

    /// <summary>Brings forward the last tab whose id is <paramref name="tabId"/>.</summary>
    private bool ShowTab(string tabId)
    {
        if (MainWindow.FindAllDescendants(cf => cf.ByAutomationId(tabId)).LastOrDefault() is not { } tab) return false;
        tab.Click();
        return true;
    }

    /// <summary>The steps typed in More settings, as the box shows them.</summary>
    private string? StepsText() => WaitForId("Images_SamplerSteps", 2)?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit))?.AsTextBox().Text;

    /// <summary>Picks <paramref name="count"/> in How many.</summary>
    private bool PickHowMany(int count)
    {
        if (WaitForId("Images_HowMany", 3)?.AsListBox() is not { } choices || choices.Items.Length < count) return false;
        var picked = choices.Select(count - 1);
        return WaitForFs(() => choices.SelectedItem?.Name == picked.Name, 2);
    }

    /// <summary>The pictures the strip holds a place for.</summary>
    private int VariationCount() => FindInAppWindows("Image_VariationsList")?.FindAllDescendants(cf => cf.ByAutomationId("Image_VariationsChoose")).Length ?? 0;

    private int LayerCount() => FindInAppWindows("Image_LayersList")?.AsListBox().Items.Length ?? -1;
}
