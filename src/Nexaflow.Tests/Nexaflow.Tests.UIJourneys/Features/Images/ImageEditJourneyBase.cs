using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Point = System.Drawing.Point;

namespace Nexaflow.Tests.Features.Images.UI;

/// <summary>
/// What the image editor's journeys do with their hands: click, drag and fit on the edit canvas, move a slider, turn a
/// check box over — in the main window or a popup over it.
/// </summary>
public abstract class ImageEditJourneyBase : UiJourneyTestBase
{
    /// <summary>The middle of the edit canvas — where the picture is fitted.</summary>
    protected Point? CanvasCentre()
    {
        var canvas = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Image_EditCanvas"));
        if (canvas is null) return null;
        var r = canvas.BoundingRectangle;
        return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    /// <summary>Picture editing drives the AI host: a journey that fails keeps the host's log.</summary>
    protected override bool KeepsAppLog => true;

    protected bool ClickCanvas()
    {
        if (CanvasCentre() is not { } centre) return false;
        Mouse.MoveTo(centre);
        Mouse.Click(MouseButton.Left);
        Wait.UntilInputIsProcessed();
        Thread.Sleep(200);
        return true;
    }

    /// <summary>Presses the canvas's own Fit, which centres the photo in it.</summary>
    protected bool FitCanvas()
    {
        var canvas = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Image_EditCanvas"));
        if (canvas?.FindFirstDescendant(cf => cf.ByName("Fit").And(cf.ByControlType(ControlType.Button)))?.AsButton() is not { } fit) return false;
        fit.Invoke();
        Wait.UntilInputIsProcessed();
        Thread.Sleep(200);
        return true;
    }

    protected bool DragOnCanvas(int fromX, int fromY, int toX, int toY)
    {
        if (CanvasCentre() is not { } centre) return false;
        Mouse.Drag(new Point(centre.X + fromX, centre.Y + fromY), new Point(centre.X + toX, centre.Y + toY), MouseButton.Left);
        Wait.UntilInputIsProcessed();
        Thread.Sleep(200);
        return true;
    }

    /// <summary>
    /// Drags a rectangle, five wide to three high, centred on the canvas and reaching <paramref name="fraction"/> of its shorter
    /// side either way. A number of pixels is a different amount of the picture on every screen: the sample photo is thirty-two
    /// pixels across, fitted to a canvas a thousand pixels tall, and a marquee of forty screen pixels is three of its own.
    /// </summary>
    protected bool DragOnCanvasAcross(double fraction)
    {
        var canvas = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Image_EditCanvas"));
        if (canvas is null) return false;
        var reach = (int)(Math.Min(canvas.BoundingRectangle.Width, canvas.BoundingRectangle.Height) * fraction);
        return DragOnCanvas(-reach, -reach * 3 / 5, reach, reach * 3 / 5);
    }

    /// <summary>Traces through <paramref name="points"/>, offsets from the canvas's centre, with the left button held — an
    /// outline drawn as a person draws one.</summary>
    protected bool TraceOnCanvas(params (int X, int Y)[] points)
    {
        if (CanvasCentre() is not { } centre || points.Length == 0) return false;
        Mouse.MoveTo(new Point(centre.X + points[0].X, centre.Y + points[0].Y));
        Mouse.Down(MouseButton.Left);
        foreach (var (x, y) in points.Skip(1))
        {
            Mouse.MoveTo(new Point(centre.X + x, centre.Y + y));
            Wait.UntilInputIsProcessed();
        }
        Mouse.Up(MouseButton.Left);
        Wait.UntilInputIsProcessed();
        Thread.Sleep(200);
        return true;
    }

    /// <summary>Moves a slider to whichever end it is not at — in the main window or a popup over it.</summary>
    protected bool MoveSlider(string automationId)
    {
        var element = FindInAppWindows(automationId);
        try { element?.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView(); } catch { /* not in a scroller */ }
        if (element?.Patterns.RangeValue.PatternOrDefault is not { } range) return false;
        var target = range.Value.Value >= range.Maximum.Value ? range.Minimum.Value : range.Maximum.Value;
        range.SetValue(target);
        return WaitForFs(() => Math.Abs(range.Value.Value - target) < 0.01, 2);
    }

    /// <summary>The slider <paramref name="automationId"/> set to <paramref name="value"/> — for one whose ends are held by another,
    /// as a span's are, where its far end will not do.</summary>
    protected bool MoveSliderTo(string automationId, double value)
    {
        var element = FindInAppWindows(automationId);
        try { element?.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView(); } catch { /* not in a scroller */ }
        if (element?.Patterns.RangeValue.PatternOrDefault is not { } range) return false;
        range.SetValue(value);
        return WaitForFs(() => Math.Abs(range.Value.Value - value) < 0.01, 2);
    }

    /// <summary>Turns a check box over and back — in the main window or a popup over it.</summary>
    protected bool ToggleAndBack(string automationId)
    {
        if (FindInAppWindows(automationId)?.Patterns.Toggle.PatternOrDefault is not { } toggle) return false;
        var before = toggle.ToggleState.Value;
        toggle.Toggle();
        if (!WaitForFs(() => toggle.ToggleState.Value != before, 2)) return false;
        toggle.Toggle();
        return WaitForFs(() => toggle.ToggleState.Value == before, 2);
    }

    /// <summary>Whether a control takes input — in the main window or a popup over it; one not there is not.</summary>
    protected bool Enabled(string automationId) => FindInAppWindows(automationId)?.IsEnabled == true;

    /// <summary>Opens the panel group <paramref name="automationId"/>, if it is folded — Adjust's Light, Colour and Depth begin
    /// folded — so its controls are there to be driven.</summary>
    protected bool OpenGroup(string automationId)
    {
        if (FindInAppWindows(automationId)?.Patterns.ExpandCollapse.PatternOrDefault is not { } fold) return false;
        if (fold.ExpandCollapseState.Value != FlaUI.Core.Definitions.ExpandCollapseState.Expanded) fold.Expand();
        return WaitForFs(() => fold.ExpandCollapseState.Value == FlaUI.Core.Definitions.ExpandCollapseState.Expanded, 2);
    }

    /// <summary>
    /// A new Artist tab from the ribbon, which shows the start screen while it holds no picture — the app opens into the draft's tab,
    /// so a scenario that begins on the start screen opens its own.
    /// </summary>
    protected void OpenArtistStartScreen()
    {
        if (WaitForId("Ribbon_Artist", 10) is not { } artist) return;
        if (artist.Patterns.Invoke.PatternOrDefault is { } invoke) invoke.Invoke();
        else artist.Click();
        Wait.UntilInputIsProcessed();
    }

    /// <summary>A flat grey picture of <paramref name="shade"/>, saved as a PNG named <paramref name="name"/> in <paramref name="folder"/>.</summary>
    protected static string Picture(string folder, string name, byte shade)
    {
        var pixels = new byte[320 * 240 * 4];
        Array.Fill(pixels, shade);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(
            320, 240, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 320 * 4)));

        var path = Path.Combine(folder, name);
        using var file = File.Create(path);
        encoder.Save(file);
        return path;
    }

    /// <summary>
    /// The PNG at <paramref name="path"/> given the record a picture an image model drew carries — <paramref name="prompt"/>, by
    /// Z-Image Turbo from seed 42 — as the XMP <c>iTXt</c> chunk the app writes, ahead of its image data; <paramref name="path"/> back.
    /// </summary>
    protected static string Recorded(string path, string prompt)
    {
        var packet = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                   + "<rdf:Description rdf:about=\"\" xmlns:nfm=\"https://smile-forge.github.io/nexaflow/ns/made/1.0/\">"
                   + $"<nfm:Kind>Drawn</nfm:Kind><nfm:Prompt>{System.Security.SecurityElement.Escape(prompt)}</nfm:Prompt>"
                   + "<nfm:ModelProvider>Nexaflow</nfm:ModelProvider><nfm:ModelId>z-image-turbo</nfm:ModelId><nfm:ModelName>Z-Image Turbo</nfm:ModelName>"
                   + "<nfm:Seed>42</nfm:Seed></rdf:Description></rdf:RDF></x:xmpmeta>";
        // iTXt: the keyword, then no compression, no language and no translated keyword, then the text.
        byte[] data = [.. Encoding.Latin1.GetBytes("XML:com.adobe.xmp"), 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(packet)];
        byte[] typed = [.. Encoding.ASCII.GetBytes("iTXt"), .. data];
        byte[] chunk = [.. BigEndian((uint)data.Length), .. typed, .. BigEndian(Crc32(typed))];

        var png = File.ReadAllBytes(path);
        int at = 8;
        while (at < png.Length && Encoding.ASCII.GetString(png, at + 4, 4) != "IDAT")
            at += 12 + (int)((uint)png[at] << 24 | (uint)png[at + 1] << 16 | (uint)png[at + 2] << 8 | png[at + 3]);
        File.WriteAllBytes(path, [.. png[..at], .. chunk, .. png[at..]]);
        return path;

        static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

        static uint Crc32(byte[] bytes)
        {
            uint crc = 0xFFFFFFFF;
            foreach (var b in bytes)
            {
                crc ^= b;
                for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
            }
            return ~crc;
        }
    }

    /// <summary>Picks <paramref name="itemId"/> from the menu of the layer named <paramref name="layer"/>.</summary>
    protected bool LayerMenu(string layer, string itemId) => OpenLayerMenu(layer) && PickMenuItemById(itemId);

    /// <summary>Opens the menu of the layer named <paramref name="layer"/>, with a right-click on its row.</summary>
    protected bool OpenLayerMenu(string layer)
    {
        var row = WaitForId("Image_LayersList", 3)?.FindFirstDescendant(cf => cf.ByControlType(ControlType.ListItem).And(cf.ByName(layer)));
        if (row is null) return false;
        RightClickAt(CentreOf(row));
        return WaitForFs(() => FindInAppWindows("Image_LayersMadeWith") is not null, 3);
    }

    /// <summary>The text on the clipboard, read as the app wrote it.</summary>
    protected static string? ClipboardText()
    {
        string? text = null;
        var thread = new Thread(() => text = Clipboard.ContainsText() ? Clipboard.GetText() : null);
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return text;
    }
}
