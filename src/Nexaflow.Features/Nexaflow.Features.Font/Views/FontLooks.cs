using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Nexaflow.Features.Font.Models;

namespace Nexaflow.Features.Font.Views;

/// <summary>
/// Sets text in a <see cref="FontLook"/>: <c>views:FontLooks.Look="{Binding Look}"</c> on a text block (or anything holding text)
/// gives it the look's family, weight, style and stretch. An installed family is the system's by name. A face read from a file is
/// loaded from its own bytes into a font collection of its own — one per face, so two files naming the same family never meet —
/// added to the font manager the first time it is drawn and taken out again when the look's lifetime ends (the list let the font go).
/// </summary>
public sealed class FontLooks
{
    private FontLooks() { }

    public static readonly AttachedProperty<FontLook?> LookProperty =
        AvaloniaProperty.RegisterAttached<FontLooks, AvaloniaObject, FontLook?>("Look");

    public static FontLook? GetLook(AvaloniaObject element) => element.GetValue(LookProperty);

    public static void SetLook(AvaloniaObject element, FontLook? value) => element.SetValue(LookProperty, value);

    /// <summary>Each face drawn so far, with the family that draws it from its own collection.</summary>
    private static readonly ConditionalWeakTable<FontFace, FontFamily> Loaded = new();

    private static int _collections;

    static FontLooks() => LookProperty.Changed.AddClassHandler<AvaloniaObject>((element, change) => Apply(element, change.GetNewValue<FontLook?>()));

    private static void Apply(AvaloniaObject element, FontLook? look)
    {
        if (look is null || FamilyOf(look) is not { } family)
        {
            element.ClearValue(TextElement.FontFamilyProperty);
            element.ClearValue(TextElement.FontWeightProperty);
            element.ClearValue(TextElement.FontStyleProperty);
            element.ClearValue(TextElement.FontStretchProperty);
            return;
        }

        element.SetValue(TextElement.FontFamilyProperty, family);
        element.SetValue(TextElement.FontWeightProperty, (FontWeight)look.Weight);
        element.SetValue(TextElement.FontStyleProperty, look.Slant switch
        {
            FontSlant.Italic => FontStyle.Italic,
            FontSlant.Oblique => FontStyle.Oblique,
            _ => FontStyle.Normal,
        });
        element.SetValue(TextElement.FontStretchProperty, (FontStretch)look.WidthClass);
    }

    /// <summary>The family that draws <paramref name="look"/>; null for a face that cannot be loaded, or whose font is gone.</summary>
    internal static FontFamily? FamilyOf(FontLook look) =>
        look.Face is { } face ? FamilyOf(face, look.Lifetime)
        : look.InstalledFamily is { } installed ? new FontFamily(installed)
        : null;

    private static FontFamily? FamilyOf(FontFace face, CancellationToken lifetime)
    {
        if (Loaded.TryGetValue(face, out var known)) return known;
        if (lifetime.IsCancellationRequested) return null;

        var key = new Uri($"fonts:nexaflow-font-{Interlocked.Increment(ref _collections)}", UriKind.Absolute);
        var collection = new FaceCollection(key);
        if (!collection.TryAddGlyphTypeface(new MemoryStream(face.ToSfnt(), writable: false), out var glyphs) || glyphs is null)
        {
            ((IDisposable)collection).Dispose();
            return null;
        }

        FontManager.Current.AddFontCollection(collection);
        var family = new FontFamily($"{key}#{glyphs.FamilyName}");
        Loaded.AddOrUpdate(face, family);
        lifetime.Register(() =>
        {
            Loaded.Remove(face);
            FontManager.Current.RemoveFontCollection(key);
        });
        return family;
    }

    /// <summary>A font collection holding one face, read from its bytes, under a key of its own.</summary>
    private sealed class FaceCollection(Uri key) : FontCollectionBase
    {
        public override Uri Key => key;
    }
}
