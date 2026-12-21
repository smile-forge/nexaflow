using System;

using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Surface;

/// <summary>
/// The language a surface is told its content is written in, as a list's row template tells it — the row first, then the language its binding
/// reads from it, set here in that order: a row that has gone names nothing, and a row that names no language is refused.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class SurfaceLanguageTests
{
    private sealed record Row(string? Language);

    /// <summary>The surface given <paramref name="row"/>, and the language its binding reads from it.</summary>
    private static void Given(NexaTextSurface surface, Row? row)
    {
        surface.DataContext = row;
        surface.WrittenIn   = row?.Language;
    }

    [TestMethod]
    public void ASurfaceRecycledForAnotherRow_NamesNothingWhileItHasNoRow_AndTakesTheNextRowsLanguage() => AvaloniaSession.Run(() =>
    {
        var surface = new NexaTextSurface();
        Given(surface, new Row("python"));

        Given(surface, null);
        Given(surface, new Row("markdown"));

        Assert.AreEqual("markdown", surface.WrittenIn);
    });

    [TestMethod]
    public void ARowNamingNoLanguage_IsRefused() => AvaloniaSession.Run(() =>
    {
        var surface = new NexaTextSurface();
        Given(surface, new Row("python"));

        Assert.ThrowsExactly<ArgumentException>(() => Given(surface, new Row(" ")));
        Assert.ThrowsExactly<ArgumentNullException>(() => Given(surface, new Row(null)));
    });
}
