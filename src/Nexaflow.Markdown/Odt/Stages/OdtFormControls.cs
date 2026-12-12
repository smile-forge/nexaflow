using System.Globalization;

using Nexaflow.Markdown.Ast;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// The controls of a document's forms, as the shapes that show them on its pages read them: every control <c>office:forms</c> declares, by
/// the id a <c>draw:control</c> names it by; and one control as what it shows — the words in it, whether it is ticked or chosen, the choices
/// a list offers.
/// </summary>
internal static class OdtFormControls
{
    /// <summary>Every control the document's forms declare, by its <c>xml:id</c> and by its <c>form:id</c>.</summary>
    public static IReadOnlyDictionary<string, OdtElementNode> Of(ContentNode root)
    {
        var controls = new Dictionary<string, OdtElementNode>(StringComparer.Ordinal);
        Sought(root, controls);
        return controls;
    }

    /// <summary>
    /// The elements under <paramref name="node"/> that declare a document's controls — its <c>office:forms</c>, looked for as <see cref="Of"/> looks
    /// for them — into <paramref name="forms"/>, in order: what the controls are read from, and so what they are kept with.
    /// </summary>
    public static void Forms(ContentNode node, List<(object? As, ContentNode Piece)> forms)
    {
        foreach (var child in node.Children)
        {
            if (child is not OdtElementNode element) continue;

            if (element.Is(Office.Forms)) forms.Add((null, element));
            else if (element.Name.Space == OfficeSpace) Forms(element, forms);
        }
    }

    /// <summary>The forms under <paramref name="node"/>, looked for only through the office elements that hold a document's text.</summary>
    private static void Sought(ContentNode node, Dictionary<string, OdtElementNode> controls)
    {
        foreach (var child in node.Children)
        {
            if (child is not OdtElementNode element) continue;

            if (element.Is(Office.Forms)) Declared(element, controls);
            else if (element.Name.Space == OfficeSpace) Sought(element, controls);
        }
    }

    private static void Declared(OdtElementNode forms, Dictionary<string, OdtElementNode> controls)
    {
        foreach (var element in forms.Elements)
        {
            if (element.Name.Space != FormSpace) continue;

            if (element[Xml.Id] is { } id) controls.TryAdd(id, element);
            if (element[Form.Id] is { } formId) controls.TryAdd(formId, element);

            Declared(element, controls);
        }
    }

    /// <summary>What <paramref name="control"/> shows, its words set as <paramref name="words"/>.</summary>
    public static OdtControl Read(OdtElementNode control, OdtRunLook words, OdtElementNode? dataStyle = null)
    {
        var label = control[Form.Label] ?? string.Empty;
        var value = control[Form.CurrentValue] ?? control[Form.Value];

        return control.Name.Local switch
        {
            "button" => new OdtControl(OdtControlKind.Button, label, false, [], words),
            "checkbox" => new OdtControl(OdtControlKind.Check, label, (control[Form.CurrentState] ?? control[Form.State]) == "checked", [], words),
            "radio" => new OdtControl(OdtControlKind.Choice, label, (control[Form.CurrentSelected] ?? control[Form.Selected]) == "true", [], words),
            "fixed-text" => new OdtControl(OdtControlKind.Label, label, false, [], words),
            "frame" => new OdtControl(OdtControlKind.Group, label, false, [], words),
            "image" or "image-frame" => new OdtControl(OdtControlKind.Picture, string.Empty, false, [], words),
            "textarea" => new OdtControl(OdtControlKind.Area, value ?? Property(control, "Text") ?? string.Empty, false, [], words),
            "listbox" or "combobox" => Listed(control, value, words),
            "date" => new OdtControl(OdtControlKind.Field, Written(Dated(value), dataStyle) ?? Property(control, "Text") ?? value ?? string.Empty, false, [], words),
            "time" => new OdtControl(OdtControlKind.Field, Written(Timed(value), dataStyle) ?? Property(control, "Text") ?? value ?? string.Empty, false, [], words),
            _ => new OdtControl(OdtControlKind.Field, value ?? Property(control, "Text") ?? string.Empty, false, [], words),
        };
    }

    /// <summary>A list: its choices, each as it is labelled and whether it is chosen; dropped down, the one chosen — or a combo box's own words.</summary>
    private static OdtControl Listed(OdtElementNode control, string? value, OdtRunLook words)
    {
        var options = control.Elements.Where(option => option.Is(Form.Option))
            .Select(option => (option[Form.Label] ?? option[Form.Value] ?? string.Empty, (option[Form.CurrentSelected] ?? option[Form.Selected]) == "true"))
            .ToList();

        var combo = control.Name.Local == "combobox";
        var dropped = combo || control[Form.Dropdown] == "true";
        var shown = combo ? value ?? Property(control, "Text") ?? string.Empty : options.FirstOrDefault(option => option.Item2).Item1 ?? string.Empty;

        return new OdtControl(dropped ? OdtControlKind.Drop : OdtControlKind.List, shown, false, options, words);
    }

    /// <summary>A property of the control its writer keeps among <c>form:properties</c>, as a string, or null.</summary>
    private static string? Property(OdtElementNode control, string name) =>
        control.Element(Form.Properties)?.Elements.FirstOrDefault(property => property.Is(Form.Property) && property[Form.PropertyName] == name)?[Office.StringValue];

    /// <summary>A date as a form writes it, <c>yyyymmdd</c>.</summary>
    private static OdtValue? Dated(string? value) =>
        value is { Length: 8 } && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? new OdtValue(Date: date) : null;

    /// <summary>A time as a form writes it, <c>hhmmsscc</c>.</summary>
    private static OdtValue? Timed(string? value) =>
        value is { Length: >= 4 } && int.TryParse(value.PadLeft(8, '0'), NumberStyles.None, CultureInfo.InvariantCulture, out var said)
            ? new OdtValue(Time: new TimeSpan(0, said / 1000000 % 100, said / 10000 % 100, said / 100 % 100, said % 100 * 10))
            : null;

    /// <summary>A control's value as its data style writes it — or, with no style, as it says it shows; null where it holds none.</summary>
    private static string? Written(OdtValue? value, OdtElementNode? style) =>
        value is { } held && style is not null ? OdtDataStyles.Written(held, style) : null;
}
