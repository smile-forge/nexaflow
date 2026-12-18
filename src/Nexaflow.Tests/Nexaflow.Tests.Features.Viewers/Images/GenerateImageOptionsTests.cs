using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.FileActions;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization;
using NSubstitute;
using Nexaflow.Features.Images;

namespace Nexaflow.Tests.Features.Viewers.Images;

/// <summary>
/// Gen Image in the New picker: offered where the workspace draws pictures or will once its model downloads, its options
/// what the model at the quality chosen offers, and the picture handed to the workspace as it was set up.
/// </summary>
[TestClass]
[CoversNode("images-gen-image")]
public class GenerateImageOptionsTests
{
    private const string Folder = @"C:\pictures";

    private static readonly PictureChoices Standard = new(["1:1", "16:9", "9:16"]) { Resolutions = ["1K", "2K"], Seeds = true };

    private static readonly PictureChoices High = new(["1:1", "3:2"]) { Details = ["low", "high"], TransparentBackgrounds = true };

    private static IAIService Ai(PictureMaking? making, AiAbilityState state = AiAbilityState.Ready)
    {
        var ai = Substitute.For<IAIService>();
        ai.MakesPictures.Returns(making);
        ai.StatusOf(Arg.Any<AiAbility>()).Returns(new AiAbilityStatus(state));
        return ai;
    }

    [TestMethod]
    public void ItIsOffered_WhereAModelDraws_OrOneOfNexaflowsOwnWaitsOnItsDownload()
    {
        Assert.IsTrue(new GenerateImageCreateAction(Ai(new(Standard, null))).IsOffered);
        Assert.IsFalse(new GenerateImageCreateAction(Ai(null, AiAbilityState.Unassigned)).IsOffered, "nothing draws, nor will");

        var waiting = new GenerateImageCreateAction(Ai(null, AiAbilityState.NeedsDownload));
        Assert.IsTrue(waiting.IsOffered);
        var options = (GenerateImageOptions)waiting.OpenOptions(Folder);
        Assert.IsFalse(options.IsReady);
        Assert.IsTrue(options.IsWaiting, "its download is offered");
        Assert.IsFalse(options.CanCreate);
    }

    [TestMethod]
    public void TheOptions_AreWhatTheModelOffers_AndChange_WithTheQualityChosen()
    {
        var options = new GenerateImageOptions(Ai(new(Standard, High)), Folder);

        CollectionAssert.AreEqual(new[] { "standard", "high" }, options.Qualities.Select(q => q.Value).ToArray());
        Assert.AreEqual("standard", options.Quality!.Value);
        CollectionAssert.AreEqual(new[] { "1:1", "16:9", "9:16" }, options.Aspects.Select(a => a.Value).ToArray());
        CollectionAssert.AreEqual(new[] { null, "1K", "2K" }, options.Resolutions.Select(r => r.Value).ToArray(), "the model's own first");
        Assert.AreEqual(0, options.Details.Count);
        Assert.IsTrue(options.Seeds);
        Assert.IsFalse(options.TransparentBackgrounds);

        options.Aspect  = options.Aspects.Single(a => a.Value == "1:1");
        options.Quality = options.Qualities.Single(q => q.Value == "high");

        CollectionAssert.AreEqual(new[] { "1:1", "3:2" }, options.Aspects.Select(a => a.Value).ToArray());
        Assert.AreEqual("1:1", options.Aspect!.Value, "a choice the model still offers is kept");
        Assert.AreEqual(0, options.Resolutions.Count);
        CollectionAssert.AreEqual(new[] { null, "low", "high" }, options.Details.Select(d => d.Value).ToArray());
        Assert.IsFalse(options.Seeds);
        Assert.IsTrue(options.TransparentBackgrounds);
    }

    [TestMethod]
    public void APicture_IsMadeOnlyOnceSaidWhatToDraw_ThenHandedOverAsSet()
    {
        var ai      = Ai(new(Standard, null));
        var options = new GenerateImageOptions(ai, Folder);
        Assert.AreEqual(0, options.Qualities.Count, "one quality: nothing to choose");

        Assert.IsFalse(options.CanCreate, "nothing said of what to draw yet");
        Assert.IsNull(options.Create("fox.png"));
        options.Prompt = "  A fox asleep in the snow  ";
        options.Seed   = "seven";
        Assert.IsFalse(options.CanCreate, "a seed is a number");
        Assert.IsFalse(options.SeedIsValid);
        options.Seed       = "7";
        options.Aspect     = options.Aspects.Single(a => a.Value == "16:9");
        options.Resolution = options.Resolutions.Single(r => r.Value == "2K");
        Assert.IsTrue(options.CanCreate);

        var path = options.Create("fox.png");

        Assert.AreEqual(Path.Combine(Folder, "fox.png"), path);
        ai.Received(1).MakePicture(Arg.Is<PictureAsked>(p =>
            p.Prompt == "A fox asleep in the snow" && p.Path == path && !p.HighQuality
            && p.Aspect == "16:9" && p.Resolution == "2K" && p.Detail == null && p.Seed == 7 && !p.TransparentBackground));
    }

    [TestMethod]
    public void ALora_IsChosenAfterNone_SaysWhatItDoes_AndOneThatTakesNoNegativePrompt_HidesWhatToKeepOut()
    {
        var withLoras = new PictureChoices(["1:1"])
        {
            NegativePrompts = true,
            Loras = [new("fast", "Fast", "In eight steps.", NegativePrompts: false), new("ink", "Ink", "Ink and wash.", NegativePrompts: true)],
        };
        var ai = Ai(new(withLoras, null));
        var options = new GenerateImageOptions(ai, Folder);

        CollectionAssert.AreEqual(new[] { null, "fast", "ink" }, options.Loras.Select(l => l.Value).ToArray(), "none first");
        Assert.AreEqual(Str.Get("Images.Generate.NoLora"), options.Lora!.Label);
        Assert.AreEqual("", options.LoraNote);
        Assert.IsTrue(options.NegativePrompts);

        options.Lora = options.Loras.Single(l => l.Value == "fast");
        Assert.AreEqual("In eight steps.", options.LoraNote);
        Assert.IsFalse(options.NegativePrompts, "the distillation is told nothing to keep out");

        options.Lora = options.Loras.Single(l => l.Value == "ink");
        Assert.IsTrue(options.NegativePrompts);
        options.Prompt = "a fox";
        options.NegativePrompt = "people";
        options.Create("fox.png");

        ai.Received(1).MakePicture(Arg.Is<PictureAsked>(p => p.Lora == "ink" && p.NegativePrompt == "people"));
        Assert.AreEqual(0, new GenerateImageOptions(Ai(new(Standard, null)), Folder).Loras.Count, "a model that takes none offers none");
    }

    [TestMethod]
    public void StepsAndGuidance_AreOfferedWhereTheModelLetsThemBeSet_NotWithALoraOfItsOwnSampler_AndAskedForAsSet()
    {
        var tunable = new PictureChoices(["1:1"])
        {
            Model    = "Moss",
            Steps    = new PictureRange(20, 80, 50),
            Guidance = new PictureRange(1, 8, 3),
            Loras    = [new("fast", "Fast", "In eight steps.", NegativePrompts: false) { OwnSampler = true },
                        new("ink", "Ink", "Ink and wash.", NegativePrompts: true) { Strength = new PictureRange(0.2, 1.2, 1) }],
        };
        var ai = Ai(new(tunable, null));
        var options = new GenerateImageOptions(ai, Folder);

        Assert.IsTrue(options.Sampling.OffersSteps && options.Sampling.OffersGuidance);
        Assert.IsFalse(options.Sampling.OffersStrength, "no LoRA is chosen");

        options.Lora = options.Loras.Single(l => l.Value == "fast");
        Assert.IsFalse(options.Sampling.OffersSteps || options.Sampling.OffersGuidance, "a distillation draws in its own steps");

        options.Lora = options.Loras.Single(l => l.Value == "ink");
        Assert.IsTrue(options.Sampling.OffersSteps && options.Sampling.OffersStrength);
        Assert.AreEqual(1, options.Sampling.LoraStrength, "at its own to begin with");
        options.Sampling.Steps        = 30;
        options.Sampling.Guidance     = 4.5m;
        options.Sampling.LoraStrength = 0.6;
        options.Prompt = "a heron";
        options.Create("heron.png");

        ai.Received(1).MakePicture(Arg.Is<PictureAsked>(p => p.Steps == 30 && p.Guidance == 4.5 && p.Lora == "ink" && p.LoraStrength == 0.6));

        options.Sampling.ResetCommand.Execute(null);
        Assert.AreEqual((null, null, 1.0), (options.Sampling.StepsChosen, options.Sampling.GuidanceChosen, options.Sampling.LoraStrength), "back to the model's own");
    }

    [TestMethod]
    public void WhatWasSetUpForAModel_IsRemembered_AndGenImageOpensWithIt_ButNotThePromptOrSeed()
    {
        var tunable = new PictureChoices(["1:1", "16:9"]) { Model = "Moss", Seeds = true, Steps = new PictureRange(20, 80, 50) };
        var config  = new ImagesConfig();
        var shell   = Substitute.For<IShellServices>();
        var first   = new GenerateImageOptions(Ai(new(tunable, null)), Folder, config, shell);
        first.Prompt = "a heron";
        first.Seed   = "7";
        first.Aspect = first.Aspects.Single(a => a.Value == "16:9");
        first.Sampling.Steps = 30;
        first.Create("heron.png");
        shell.Received(1).SaveFeatureConfig(config);

        var next = new GenerateImageOptions(Ai(new(tunable, null)), Folder, config, shell);
        Assert.AreEqual("16:9", next.Aspect!.Value);
        Assert.AreEqual(30m, next.Sampling.Steps);
        Assert.AreEqual(("", ""), (next.Prompt, next.Seed), "the prompt and the seed are the picture's, not the model's");
        Assert.IsNull(new GenerateImageOptions(Ai(new(tunable with { Model = "Other" }, null)), Folder, config, shell).Sampling.Steps,
                      "another model has its own memory");
    }

    [TestMethod]
    public void EachAspect_IsLabelledWithTheShapeItMakes()
    {
        var options = new GenerateImageOptions(Ai(new(Standard, null)), Folder);

        CollectionAssert.AreEqual(new[]
        {
            Str.Format("Images.Generate.AspectFormat", Str.Get("Images.Generate.Shape.Square"), "1:1"),
            Str.Format("Images.Generate.AspectFormat", Str.Get("Images.Generate.Shape.Landscape"), "16:9"),
            Str.Format("Images.Generate.AspectFormat", Str.Get("Images.Generate.Shape.Portrait"), "9:16"),
        }, options.Aspects.Select(a => a.Label).ToArray());
    }

    [TestMethod]
    [CoversNode("images-made-with")]
    public void Recall_SetsUpWhatTheModelOffers_AsThePictureWasMade_AndNamesWhatItCouldNot()
    {
        var standard = Standard with { Model = "Z-Image Turbo", Steps = new PictureRange(4, 16, 8) };
        var options = new GenerateImageOptions(Ai(new(standard, High with { Model = "HiDream" })), Folder);
        var made = new MadeWith
        {
            Kind = MakingKind.Drawn, Prompt = "a heron at dawn", NegativePrompt = "fog",
            Model = new MadeModel("Nexaflow", "z-image-turbo", "Z-Image Turbo", HighQuality: false),
            Aspect = "16:9", Resolution = "2K", Seed = 42, Steps = 12, Lora = "ink",
        };

        options.Recall(made);

        Assert.AreEqual(("standard", "a heron at dawn", "16:9", "2K", "42", (int?)12),
                        (options.Quality?.Value, options.Prompt, options.Aspect?.Value, options.Resolution?.Value, options.Seed, options.Sampling.StepsChosen));
        Assert.AreEqual(Str.Format("Images.Made.DroppedFormat", Str.Format("Images.Made.Dropped.LoraFormat", "ink") + ", " + Str.Get("Images.Made.Dropped.KeptOut")),
                        options.RecallNote, "the same model, but no LoRA here and nothing kept out: each named");

        options.Recall(made with { Model = new MadeModel("Nexaflow", "flux", "FLUX.2 Klein", HighQuality: false), Lora = null, NegativePrompt = null });
        Assert.AreEqual(Str.Format("Images.Made.OtherModelFormat", "FLUX.2 Klein", "Z-Image Turbo"), options.RecallNote,
                        "another model: the same seed draws a different picture, and the note says so");
    }
}
