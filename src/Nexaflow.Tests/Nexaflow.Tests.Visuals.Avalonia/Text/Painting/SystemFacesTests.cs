using Avalonia.Media;
using Avalonia.Platform;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A face is found by the name a document gives it and by nothing else: the face a name table names, though the platform files it
/// under another family; the platform's default for a name no face answers to, whatever was asked for before it.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class SystemFacesTests
{
    private static AvaloniaFace Face(string family, int weight = 400, bool italic = false) =>
        (AvaloniaFace)AvaloniaMedium.OnThisThread.Face(family, weight, italic);

    [TestMethod]
    public void AFamilyANameTableGivesAFace_IsThatFace_ThoughThePlatformFilesItUnderAnother() => AvaloniaSession.Run(() =>
    {
        // Segoe UI Semibold is Segoe UI at 600 to the platform, and a family of its own to a document.
        Assert.IsTrue(SystemFaces.Instance.Holds("Segoe UI Semibold"));

        var semibold = Face("Segoe UI Semibold").Glyphs;
        Assert.IsNotNull(semibold);
        Assert.AreEqual(600, (int)semibold.Weight);
        Assert.AreEqual(FontSimulations.None, semibold.FontSimulations);

        var bold = Face("Segoe UI Semibold", 700).Glyphs;
        Assert.IsNotNull(bold);
        Assert.AreEqual(600, (int)bold.Weight, "the family has no bolder face to take");
        Assert.AreEqual(FontSimulations.Bold, bold.FontSimulations, "bold asked of a lighter face is drawn emboldened, as Word draws it");

        var italic = Face("Segoe UI Semibold", italic: true).Glyphs;
        Assert.IsNotNull(italic);
        Assert.AreEqual(600, (int)italic.Weight);
        Assert.AreNotEqual(FontStyle.Normal, italic.Style, "its own italic face, where it has one");
    });

    [TestMethod]
    public void AFamilyNoFaceAnswersTo_IsDrawnInTheDefault_WhateverWasAskedForBefore() => AvaloniaSession.Run(() =>
    {
        const string missing = "Consolas Nowhere Installed";

        Assert.IsFalse(SystemFaces.Instance.Holds(missing));
        Assert.IsFalse(AvaloniaMedium.OnThisThread.Holds(missing));

        Assert.IsTrue(FontManager.Current.TryGetGlyphTypeface(new Typeface(FontFamily.Default), out var usual));

        // Avalonia matches a name it has no face of to an open family that name begins with.
        _ = Face("Consolas").Glyphs;

        Assert.AreEqual(usual.FamilyName, Face(missing).Glyphs?.FamilyName);
    });

    [TestMethod]
    public void AFaceAProgramKeeps_IsFoundByItsName_WhereNoInstalledFaceAnswersToIt() => AvaloniaSession.Run(() =>
    {
        // Bravura, which the app ships for scores, stands for a font a program keeps beside the installed ones: no installed face answers to it.
        var kept = new Uri("avares://Nexaflow.Visuals.Avalonia.Icons/Fonts/Bravura.otf");
        Assert.IsFalse(SKFontManager.Default.GetFontStyles("Bravura") is { Count: > 0 }, "Bravura is installed here");

        SystemFaces.Include([() => AssetLoader.Open(kept)]);

        Assert.IsTrue(SystemFaces.Instance.Holds("Bravura"));
        Assert.AreEqual("fonts:System#Bravura", SystemFaces.Instance.Address("Bravura"));
        Assert.AreEqual("Bravura", Face("Bravura").Glyphs?.FamilyName);
        Assert.AreEqual(FontSimulations.Bold, Face("Bravura", 700).Glyphs?.FontSimulations, "a family with no bold face is emboldened");
    });
}
