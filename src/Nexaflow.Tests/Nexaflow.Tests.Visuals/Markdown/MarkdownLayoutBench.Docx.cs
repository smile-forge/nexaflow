using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;

using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.Markdown.Docx;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// What writing in a Word document costs as a reader pays for it: the document opened as the Writing page opens it — its package unpacked and
/// shown as its parts — on a surface in a window with the formatting bar beside it, and a letter typed, Enter and Backspace pressed near its
/// top, its middle and its end, each timed until the window has nothing left to do: the edit made, the document read again and laid, the bar
/// asked again, and painting.
/// <para>
/// Opt-in: <c>NEXAFLOW_MARKDOWN_BENCH</c> names the folder the run is written to, and <c>NEXAFLOW_DOCX_TYPING_BENCH</c> the Word documents
/// to write in, separated by <c>;</c> — documents of the reader's own, kept beside the run and nowhere else.
/// </para>
/// </summary>
public partial class MarkdownLayoutBench
{
    /// <summary>Names the Word documents the bench writes in.</summary>
    private const string WordDocuments = "NEXAFLOW_DOCX_TYPING_BENCH";

    /// <summary>A run's words in the main part, as the package text holds it: where a caret can be put among words.</summary>
    private static readonly Regex WordRuns = new("<w:t(?:\\s[^>]*)?>([^<]{3,})</w:t>", RegexOptions.Compiled);

    [TestMethod]
    public void WhatWritingInAWordDocumentCosts() => VisualsSession.OnUi(() =>
    {
        var folder = Environment.GetEnvironmentVariable(Folder);
        if (string.IsNullOrWhiteSpace(folder)) { Assert.Inconclusive($"set {Folder} to a folder to write the run to"); return; }

        var paths = (Environment.GetEnvironmentVariable(WordDocuments) ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (paths.Length == 0) { Assert.Inconclusive($"set {WordDocuments} to the Word documents to write in, separated by ;"); return; }

        Directory.CreateDirectory(folder!);
        var file = Path.Combine(folder!, $"docx-writing-bench-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        var documents = new List<Dictionary<string, object>>();
        var pace = Pace();

        foreach (var path in paths)
        {
            documents.Add(WritingInWord(path));
            File.WriteAllText(file, JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["label"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_LABEL") ?? "",
                ["commit"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_COMMIT") ?? "",
    #if DEBUG
                ["configuration"] = "Debug",
    #else
                ["configuration"] = "Release",
    #endif
                ["pace"] = pace,
                ["when"] = DateTimeOffset.Now.ToString("o"),
                ["keysPerPlace"] = KeysPerPlace,
                ["documents"] = documents,
            }, new JsonSerializerOptions { WriteIndented = true }));
        }

        Console.WriteLine(file);
    });

    /// <summary>One Word document opened on a surface with the formatting bar beside it, and written in at three places.</summary>
    private static Dictionary<string, object> WritingInWord(string path)
    {
        var unpacked = TestTemp.CreateSubdirectory("nexaflow-docx-bench-").FullName;

        // Read off the window's thread, as the page does, so its file reading never waits on the thread it would post back to.
        var document = Task.Run(() => DocxPackage.UnpackAsync(VirtualFileSystem.Instance, path, unpacked)).GetAwaiter().GetResult().Document;

        var surface = new NexaTextSurface
        {
            IsReadOnly = false,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Palette = AvaloniaStyles.Light,
            WrittenIn = DocxParser.Language,
        };

        var page = new DockPanel();
        var toolbar = new ContentToolbar { Surface = surface };
        DockPanel.SetDock(toolbar, Dock.Top);
        page.Children.Add(toolbar);
        page.Children.Add(surface);

        var window = Hosted(page);
        window.Show();

        try
        {
            Settle();

            var clock = System.Diagnostics.Stopwatch.StartNew();
            surface.Document.Load(document);
            Settle();
            var opened = clock.Elapsed;
            var text = document.ToString();
            object readAll = PageSettled(surface) is { } grew ? Round((opened + grew).TotalMilliseconds) : $"still growing after {ReadBudget.TotalMinutes:0} min";
            Settle();

            var row = new Dictionary<string, object>
            {
                ["name"] = Path.GetFileNameWithoutExtension(path),
                ["kb"] = Math.Round(new FileInfo(path).Length / 1024.0, 1),
                ["characters"] = text.Length,
                ["opened"] = Round(opened.TotalMilliseconds),
                ["readAll"] = readAll,
            };

            // Places among the main part's words: near its top, its middle and its end — a letter into a word there, as a click puts the caret.
            var main = text.IndexOf("/word/document.xml", StringComparison.Ordinal);
            var runs = WordRuns.Matches(text, Math.Max(0, main)).Cast<Match>().ToList();
            if (runs.Count == 0) { row["keystroke"] = "no words in the main part"; return row; }

            var places = new[] { ("top", runs[runs.Count / 50]), ("middle", runs[runs.Count / 2]), ("end", runs[runs.Count - 1 - (runs.Count / 50)]) };
            // Letters typed and taken back untimed first: a step a process times before it has run it once times the compiling of its code.
            var warm = places[0].Item2.Groups[1].Index + 1;
            surface.Editor.MoveCaretTo(warm);
            Settle();
            for (var letter = 0; letter < KeysPerPlace; letter++)
            {
                MarkdownEditorHarness.RaiseTextInput(surface, "x");
                Settle();
                surface.Pressed(Key.Enter, KeyModifiers.None);
                Settle();
                surface.Pressed(Key.Back, KeyModifiers.None);
                Settle();
            }

            for (var letter = 0; letter < 3 * KeysPerPlace; letter++) surface.Undo();
            Settle();

            var timings = new Dictionary<string, object>();
            var typed = 0;

            foreach (var (place, run) in places)
            {
                var at = run.Groups[1].Index + 1 + typed;
                surface.ShowFrom(at);
                Settle();
                surface.Editor.MoveCaretTo(at);
                Settle();

                var landed = surface.Editor.Caret;
                var letter = Taken(KeysPerPlace, null, () => MarkdownEditorHarness.RaiseTextInput(surface, "x"), Source);
                letter["wanted"] = at;
                letter["caret"] = landed;

                var enter = Taken(3, null, () => surface.Pressed(Key.Enter, KeyModifiers.None), Source, () => surface.Undo());
                var back = Taken(3, null, () => surface.Pressed(Key.Back, KeyModifiers.None), Source, () => surface.Undo());

                timings[place] = new Dictionary<string, object> { ["letter"] = letter, ["enter"] = enter, ["backspace"] = back };
                typed += KeysPerPlace;
            }

            row["keystroke"] = timings;

            // A screen further down at a time, from the top: each laying again whatever pages the screen comes to.
            surface.ScrollToVerticalOffset(0);
            Settle();
            row["scroll"] = Taken(10, null, () => surface.ScrollToVerticalOffset(surface.VerticalOffset + 900));
            return row;

            object Source() => surface.Document.Current;
        }
        finally
        {
            window.Close();
            try { Directory.Delete(unpacked, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
