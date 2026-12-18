using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// More settings for a picture being set up: the steps it is drawn in, how closely it follows its prompt, and how strongly
/// its LoRA is drawn with — each offered only where the model lets it be chosen, within the range the model gives, and
/// left empty for the model's own. Gen Image and the canvas's AI edits each hold one.
/// </summary>
public sealed partial class SamplerSettings : ObservableObject
{
    /// <summary>The steps the model may be asked to draw in; null where it draws in its own alone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersSteps), nameof(OffersAny), nameof(StepsMin), nameof(StepsMax), nameof(StepsHint))]
    private PictureRange? _stepRange;

    /// <summary>The steps chosen; null for the model's own.</summary>
    [ObservableProperty] private decimal? _steps;

    /// <summary>How closely the model may be asked to follow the prompt; null where it follows it as it was made to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersGuidance), nameof(OffersAny), nameof(GuidanceMin), nameof(GuidanceMax), nameof(GuidanceHint))]
    private PictureRange? _guidanceRange;

    /// <summary>The guidance chosen; null for the model's own.</summary>
    [ObservableProperty] private decimal? _guidance;

    /// <summary>The strengths the LoRA chosen may be drawn at; null where none is chosen or it is drawn at its own alone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersStrength), nameof(OffersAny), nameof(StrengthMin), nameof(StrengthMax), nameof(StrengthHint))]
    private PictureRange? _strengthRange;

    /// <summary>How strongly the LoRA chosen is drawn with: its own until moved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StrengthHint))]
    private double _loraStrength;

    public bool OffersSteps    => StepRange is not null;
    public bool OffersGuidance => GuidanceRange is not null;
    public bool OffersStrength => StrengthRange is not null;

    /// <summary>Whether there is anything to set: the expander is shown only then.</summary>
    public bool OffersAny => OffersSteps || OffersGuidance || OffersStrength;

    public decimal StepsMin    => (decimal)(StepRange?.Min ?? 1);
    public decimal StepsMax    => (decimal)(StepRange?.Max ?? 1);
    public decimal GuidanceMin => (decimal)(GuidanceRange?.Min ?? 0);
    public decimal GuidanceMax => (decimal)(GuidanceRange?.Max ?? 0);
    public double StrengthMin  => StrengthRange?.Min ?? 0;
    public double StrengthMax  => StrengthRange?.Max ?? 1;

    /// <summary>"Model default 9 · 4 to 16".</summary>
    public string StepsHint => Hint(StepRange);

    public string GuidanceHint => Hint(GuidanceRange);

    /// <summary>"0.8 · its default 1 · 0.2 to 1.2".</summary>
    public string StrengthHint => StrengthRange is { } range
        ? Str.Format("Images.Generate.StrengthHint", Number(LoraStrength), Number(range.Default), Number(range.Min), Number(range.Max))
        : string.Empty;

    /// <summary>The steps to draw in, or null for the model's own.</summary>
    public int? StepsChosen => OffersSteps && Steps is { } steps ? (int)steps : null;

    /// <summary>The guidance to draw with, or null for the model's own.</summary>
    public double? GuidanceChosen => OffersGuidance && Guidance is { } guidance ? (double)guidance : null;

    /// <summary>The strength to draw the LoRA at, or null for its own.</summary>
    public double? StrengthChosen => StrengthRange is { } range && Math.Abs(LoraStrength - range.Default) > 1e-6 ? Math.Round(LoraStrength, 2) : null;

    /// <summary>Offers the steps and guidance the model at hand lets be chosen, keeping a value chosen where it still lies within its range.</summary>
    internal void Offer(PictureRange? steps, PictureRange? guidance)
    {
        StepRange     = steps;
        GuidanceRange = guidance;
        Steps    = Kept(Steps, steps);
        Guidance = Kept(Guidance, guidance);
    }

    /// <summary>Offers the strengths the LoRA just chosen may be drawn at, at its own; null for none, or one drawn at its own alone.</summary>
    internal void OfferStrength(PictureRange? strength)
    {
        StrengthRange = strength;
        LoraStrength  = strength?.Default ?? 0;
    }

    /// <summary>Sets what was chosen before — remembered, or recalled — where each still lies within what is offered.</summary>
    internal void Choose(int? steps, double? guidance, double? strength)
    {
        Steps    = Kept(steps, StepRange);
        Guidance = Kept((decimal?)guidance, GuidanceRange);
        if (StrengthRange is { } range && strength is { } value && value >= range.Min && value <= range.Max) LoraStrength = value;
    }

    /// <summary>Puts every setting back to the model's own.</summary>
    [RelayCommand]
    private void Reset()
    {
        Steps        = null;
        Guidance     = null;
        LoraStrength = StrengthRange?.Default ?? 0;
    }

    private static decimal? Kept(decimal? chosen, PictureRange? range)
        => chosen is { } value && range is not null && (double)value >= range.Min && (double)value <= range.Max ? value : null;

    private static string Hint(PictureRange? range)
        => range is null ? string.Empty : Str.Format("Images.Generate.RangeHint", Number(range.Default), Number(range.Min), Number(range.Max));

    private static string Number(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);
}
