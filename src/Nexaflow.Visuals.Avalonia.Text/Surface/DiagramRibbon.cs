using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ShapePath = Avalonia.Controls.Shapes.Path;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// The mini ribbon a right-click puts over content: the controls the language owning what was right-clicked offers there
/// (<see cref="MiniRibbonControl"/>), drawn and handed back the value each is used with.
///
/// <para>
/// Its own control rather than entries in the document's own menu, because that menu's actions are a closed set about text — cut, copy, a
/// heading — and none of them mean anything to a node. The host shows whichever ribbon the block under the pointer offers, so the two never
/// have to know about each other.
/// </para>
/// <para>
/// <strong>It knows how to draw, and nothing about what anything means.</strong> A button is pressed, an option of a choice is chosen, a value
/// is typed into an entry or picked from its list — and whichever it was, the control's own callback is handed to whatever made the ribbon
/// (<c>use</c>), which runs it against the content as it stands and applies what it answers.
/// </para>
/// <para>
/// <strong>Two rows, pictures first.</strong> What sets something — choices and entries — stands on the first row and what is done at once on
/// the second, each button its picture where it has one and its name only where it has none. A few options stand side by side; a choice of
/// colours, or of more options than a row holds, sits behind one button showing the one the content has now that drops them all down under it;
/// an entry's usual values drop down from beside its box. So the ribbon is never more than two rows deep, however much is offered. Every control
/// still says in words what it does, to a reader hovering over it and to one hearing the screen read.
/// </para>
/// <para>
/// Every control carries an automation id, <c>Diagram_Ribbon_</c> and its <see cref="MiniRibbonControl.Id"/> — an option, its choice's id, a dot
/// and its own; a value in an entry's list the same — the same ids the WPF ribbon's controls carry, because a control is the thing a journey
/// uses and an id is the only handle that survives a copy change.
/// </para>
/// </summary>
internal sealed class DiagramRibbon : UserControl
{
    /// <param name="controls">What is offered, in the order it is offered.</param>
    /// <param name="use">Runs a control's callback against the content as it stands, and applies the change it answers.</param>
    /// <param name="docked">
    /// Whether it stands docked beside the content as a toolbar (<see cref="ContentToolbar"/>) — one row, flat — rather than floating over it
    /// in two rows, as a right-click opens it.
    /// </param>
    public DiagramRibbon(IReadOnlyList<MiniRibbonControl> controls, Action<Func<ContentEdit, ContentChange?>> use, bool docked = false)
    {
        Controls = controls;

        if (docked)
        {
            Content = Toolbar(controls, use);
            return;
        }

        var settings = new StackPanel { Orientation = Orientation.Horizontal };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };

        foreach (var control in controls)
        {
            switch (control)
            {
                case MiniRibbonChoice choice:
                    settings.Children.Add(Choosing(choice, use));
                    break;

                case MiniRibbonEntry entry:
                    settings.Children.Add(Entering(entry, use, Dismiss));
                    break;

                case MiniRibbonButton button:
                    actions.Children.Add(Pressing(button, use, Dismiss));
                    break;
            }
        }



        var rows = new StackPanel { Orientation = Orientation.Vertical };
        if (settings.Children.Count > 0) rows.Children.Add(settings);
        if (settings.Children.Count > 0 && actions.Children.Count > 0) rows.Children.Add(Rule());
        if (actions.Children.Count > 0) rows.Children.Add(actions);

        var surface = new Border
        {
            Child = rows,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(14),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 3, Blur = 14, Color = Color.FromArgb(0x99, 0, 0, 0) }),
        };
        Themed(surface, Border.BackgroundProperty, "SurfaceBrush", Colors.White);
        Themed(surface, Border.BorderBrushProperty, "BorderBrush", Colors.Gray);

        Content = surface;
    }

    /// <summary>What it is offering, in the order it offers them.</summary>
    public IReadOnlyList<MiniRibbonControl> Controls { get; }

    /// <summary>
    /// Takes the ribbon away from over the content — what a button pressed or a value entered is done with. A choice leaves it open, so the next
    /// option can be tried against the last.
    /// </summary>
    private void Dismiss()
    {
        if (this.FindLogicalAncestorOfType<Popup>() is { } shown) shown.IsOpen = false;
    }

    // ── Docked ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A toolbar: one row of sections — each the controls the language sets in it (<see cref="MiniRibbonControl.Group"/>), in the order it offers
    /// them — a rule between each, wrapping a section at a time where the row is too narrow. It stands as tall whatever is offered where the caret
    /// is, so the content under it never moves as the caret goes from somewhere offering little to somewhere offering much.
    /// </summary>
    private Control Toolbar(IReadOnlyList<MiniRibbonControl> controls, Action<Func<ContentEdit, ContentChange?>> use)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var section in controls.GroupBy(static control => control.Group ?? string.Empty))
        {
            if (row.Children.Count > 0)
            {
                var rule = new Border { Width = 1, Height = 22, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
                Themed(rule, Border.BackgroundProperty, "BorderBrush", Colors.Gray);
                row.Children.Add(rule);
            }

            var held = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var control in section)
                held.Children.Add(control switch
                {
                    MiniRibbonChoice choice => Choosing(choice, use),
                    MiniRibbonEntry entry => Entering(entry, use, Dismiss),
                    MiniRibbonButton button => Pressing(button, use, Dismiss),
                    _ => new Control(),
                });

            row.Children.Add(held);
        }

        var bar = new Border { Child = row, Padding = new Thickness(4, 2), MinHeight = ToolbarHeight, BorderThickness = new Thickness(0, 0, 0, 1) };
        Themed(bar, Border.BackgroundProperty, "SurfaceBrush", Colors.White);
        Themed(bar, Border.BorderBrushProperty, "BorderBrush", Colors.Gray);
        return bar;
    }

    /// <summary>How tall a docked toolbar's row stands, whatever it holds: as tall as a box a value is typed in, with its padding.</summary>
    private const double ToolbarHeight = 38;

    // ── Buttons ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Something done at once: its picture where it has one, after its caption where it has one, else its name — in the theme's colour for danger
    /// where it takes something away, and faded where it can do nothing. Pressed, it is done, and so is the ribbon.
    /// </summary>
    private static Control Pressing(MiniRibbonButton offer, Action<Func<ContentEdit, ContentChange?>> use, Action done)
    {
        var button = Flat(offer.Shape is null ? new Thickness(8, 5, 8, 5) : new Thickness(6, 4, 6, 4));
        if (offer.Warns) Themed(button, TemplatedControl.ForegroundProperty, "DangerBrush", Colors.Firebrick);
        else Themed(button, TemplatedControl.ForegroundProperty, "TextBrush", Colors.Black);
        button.Content = ButtonFace(offer, button);
        Said(button, offer.Name, offer.Id);

        if (offer.Disabled)
        {
            button.IsEnabled = false;
            button.Cursor = new Cursor(StandardCursorType.Arrow);
            ToolTip.SetShowOnDisabled(button, true);
        }

        button.Click += (_, _) =>
        {
            use(offer.Pressed);
            done();
        };

        return button;
    }

    /// <summary>What a button is drawn as on <paramref name="button"/>: its picture, its caption before it where it has one — else its name.</summary>
    private static Control ButtonFace(MiniRibbonButton offer, Button button)
    {
        if (offer.Shape is not { } shape) return new TextBlock { Text = offer.Name, FontSize = 12 };
        if (offer.Caption is not { Length: > 0 } caption) return Pictured(shape, button);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = caption, FontSize = 12, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Pictured(shape, button));
        return row;
    }

    // ── Choices ─────────────────────────────────────────────────────────────

    /// <summary>
    /// One choice, drawn however its options are read best: a few side by side, and a bank of colours, or more options than a row holds, behind
    /// the one button showing the option the content has now.
    /// </summary>
    private static Control Choosing(MiniRibbonChoice choice, Action<Func<ContentEdit, ContentChange?>> use) =>
        choice.Dropped || choice.Options.Count > Abreast || choice.Options.All(option => option.Shade is not null)
            ? ChoosingFromAList(choice, use)
            : ChoosingInARow(choice, use);

    /// <summary>A choice's options side by side in one frame, each drawn as itself, the one the content says now picked out — a switch alone.</summary>
    private static Control ChoosingInARow(MiniRibbonChoice choice, Action<Func<ContentEdit, ContentChange?>> use)
    {
        // A choice of one option is a switch — bold, say — and stands as one button, lit while it is on, with no frame of its own.
        var buttons = Options(choice, use, picked: null);
        if (buttons.Count == 1)
        {
            buttons[0].Margin = new Thickness(0, 0, 2, 0);
            buttons[0].VerticalAlignment = VerticalAlignment.Center;
            return buttons[0];
        }

        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in buttons) segments.Children.Add(button);

        var row = new Border
        {
            Child = segments,
            Margin = new Thickness(0, 0, 6, 0),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Themed(row, Border.BorderBrushProperty, "BorderBrush", Colors.Gray);

        return row;
    }

    /// <summary>
    /// A choice behind the one button showing which option the content has now — or, where the choice has a picture of its own, that picture over
    /// a bar in the colour now chosen, picked out while one of its options is on: pressed, it drops every option down under it — as a bank of
    /// swatches where they are colours, and as a list of them by name, with their pictures, where they are not — and closes again on the one
    /// chosen, which it then shows instead.
    /// </summary>
    private static Control ChoosingFromAList(MiniRibbonChoice choice, Action<Func<ContentEdit, ContentChange?>> use)
    {
        var shown = Flat(new Thickness(6, 4, 6, 4));
        var face = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        var swatches = choice.Options.Any(option => option.Shade is not null);

        Themed(shown, TemplatedControl.ForegroundProperty, "TextBrush", Colors.Black);
        shown.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { face, Chevron() } };
        Said(shown, choice.Name, choice.Id);

        var list = Dropped(shown);
        Panel bank = swatches ? new WrapPanel { MaxWidth = Abreast * (Side + 10) } : new StackPanel { Orientation = Orientation.Vertical };
        list.Child = Dropping(bank);

        foreach (var button in Options(choice, use, picked: option =>
                 {
                     Showing(option);
                     list.IsOpen = false;
                 }, named: !swatches))
            bank.Children.Add(button);

        Showing(choice.Options.FirstOrDefault(option => option.Id == choice.Current));
        shown.Click += (_, _) => list.IsOpen = !list.IsOpen;

        return new Grid { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Children = { shown, list } };

        // What the button shows: the choice's own picture over the colour now chosen, or the option the content has now, or the choice's name
        // alone where it has neither.
        void Showing(MiniRibbonOption? current)
        {
            if (choice.Shape is { } own)
            {
                face.Content = Barred(own, swatches ? current?.Shade : null, shown);
                if (!swatches) Pick(shown, current is not null);
                return;
            }

            face.Content = current is { } one ? Face(one, shown) : new TextBlock { Text = choice.Name, FontSize = 12 };
        }
    }

    /// <summary>
    /// A button for each of a choice's options, the one the content says now picked out — each drawn as itself, or where <paramref name="named"/>
    /// as its picture beside its name, a row of a list. Choosing one picks it out instead, hands the choice's callback to be run with it, and tells
    /// <paramref name="picked"/>; the ribbon stays open for the next.
    /// </summary>
    private static List<Button> Options(MiniRibbonChoice choice, Action<Func<ContentEdit, ContentChange?>> use, Action<MiniRibbonOption>? picked, bool named = false)
    {
        var buttons = new List<Button>();

        foreach (var option in choice.Options)
        {
            var button = Flat(named ? new Thickness(8, 4, 12, 4) : new Thickness(5, 4, 5, 4));
            if (named)
            {
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (option.Shape is not null || option.Letters is not null) row.Children.Add(Face(option with { Name = string.Empty }, button));
                row.Children.Add(new TextBlock { Text = option.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                button.Content = row;
            }
            else button.Content = Face(option, button);

            Pick(button, option.Id == choice.Current);
            Said(button, choice.Name + ": " + option.Name, choice.Id + "." + option.Id);

            button.Click += (_, _) =>
            {
                use(edit => choice.Chosen(edit, option));
                foreach (var other in buttons) Pick(other, ReferenceEquals(other, button));
                picked?.Invoke(option);
            };

            buttons.Add(button);
        }

        return buttons;
    }

    /// <summary>How many options of one choice stand in a row before they are better dropped down from a button.</summary>
    private const int Abreast = 8;

    /// <summary>An option drawn as picked out, or not.</summary>
    private static void Pick(Button button, bool picked)
    {
        if (picked)
        {
            Themed(button, TemplatedControl.BackgroundProperty, "AccentSubtleBrush", Colors.LightBlue);
            Themed(button, TemplatedControl.ForegroundProperty, "AccentBrush", Colors.Blue);
        }
        else
        {
            button.Background = Brushes.Transparent;
            Themed(button, TemplatedControl.ForegroundProperty, "TextBrush", Colors.Black);
        }
    }

    // ── Entries ─────────────────────────────────────────────────────────────

    /// <summary>
    /// A value typed into a box or picked from the usual ones dropped down beside it, as a font's size is: the box holds the value the content has
    /// now, and Enter on a value the language takes, or a value picked from the list, hands the entry's callback to be run with it and takes the
    /// ribbon away. A value it refuses goes nowhere. Its name stands before the box.
    /// </summary>
    private static Control Entering(MiniRibbonEntry entry, Action<Func<ContentEdit, ContentChange?>> use, Action done)
    {
        var box = new TextBox
        {
            Text = entry.Current,
            MinWidth = 44,
            Padding = new Thickness(4, 2, 4, 2),
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        Themed(box, TemplatedControl.BackgroundProperty, "SurfaceBrush", Colors.White);
        Themed(box, TemplatedControl.ForegroundProperty, "TextBrush", Colors.Black);
        Themed(box, TextBox.CaretBrushProperty, "TextBrush", Colors.Black);
        Themed(box, TextBox.SelectionBrushProperty, "AccentBrush", Colors.Blue);
        AutomationProperties.SetName(box, entry.Name);
        AutomationProperties.SetAutomationId(box, Named(entry.Id));
        ToolTip.SetTip(box, entry.Name);

        var opener = Flat(new Thickness(4, 4, 4, 4));
        Themed(opener, TemplatedControl.ForegroundProperty, "TextBrush", Colors.Black);
        opener.Content = Chevron();
        Said(opener, entry.Name, entry.Id + "_List");

        var list = Dropped(opener);
        var values = new StackPanel { Orientation = Orientation.Vertical, MinWidth = 64 };
        list.Child = Dropping(values);

        foreach (var value in entry.Listed)
        {
            var listed = Flat(new Thickness(8, 3, 8, 3));
            listed.HorizontalContentAlignment = HorizontalAlignment.Left;
            listed.Content = new TextBlock { Text = value, FontSize = 12 };
            Pick(listed, value == entry.Current);
            Said(listed, entry.Name + ": " + value, entry.Id + "." + value);

            listed.Click += (_, _) =>
            {
                box.Text = value;
                list.IsOpen = false;
                Entered();
            };

            values.Children.Add(listed);
        }

        box.KeyDown += (_, key) =>
        {
            if (key.Key != Key.Enter) return;

            key.Handled = true;
            Entered();
        };
        box.GotFocus += (_, _) => box.SelectAll();
        opener.Click += (_, _) => list.IsOpen = !list.IsOpen;

        // Its picture before it where it has one — the name still said to a reader hovering over it — else its name.
        Control name;
        if (entry.Shape is { } shape)
        {
            var path = new ShapePath { Data = ((AvaloniaShape)shape).Geometry, Width = Side, Height = Side, Stretch = Stretch.None, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            Themed(path, Shape.FillProperty, "TextBrush", Colors.Black);
            ToolTip.SetTip(path, entry.Name);
            name = path;
        }
        else
        {
            var said = new TextBlock { Text = entry.Name, FontSize = 12, Margin = new Thickness(2, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            Themed(said, TextBlock.ForegroundProperty, "TextBrush", Colors.Black);
            name = said;
        }

        var framed = new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { box, opener } },
        };
        Themed(framed, Border.BorderBrushProperty, "BorderBrush", Colors.Gray);

        // Its name before it, as a box of a font's size is read: a number alone says nothing of what it is the number of.
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { name, new Grid { Children = { framed, list } } },
        };

        // A value entered is done with, and so is the ribbon.
        void Entered()
        {
            var value = (box.Text ?? string.Empty).Trim();
            if (entry.Accepts is { } accepts && !accepts(value)) return;

            use(edit => entry.Entered(edit, value));
            done();
        }
    }

    // ── What controls are drawn as ──────────────────────────────────────────

    /// <summary>What an option is drawn as on <paramref name="button"/>: its colour, its shape in the button's ink, its letters, or its name.</summary>
    private static Control Face(MiniRibbonOption option, Button button)
    {
        if (option.Shade is { } shade) return Swatched(shade);
        if (option.Shape is { } shape) return Pictured(shape, button);

        if (option.Letters is { Length: > 0 } letters)
            return new TextBlock { Text = letters, FontSize = 11, Width = Side, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        return new TextBlock { Text = option.Name, FontSize = 12 };
    }

    /// <summary>A shape the content's medium drew in the box a button gives a picture, filled in the button's own ink.</summary>
    private static Control Pictured(LayoutShape shape, Button button)
    {
        var path = new ShapePath { Data = ((AvaloniaShape)shape).Geometry, Width = Side, Height = Side, Stretch = Stretch.None };
        path.Bind(Shape.FillProperty, button.GetObservable(TemplatedControl.ForegroundProperty));
        return path;
    }

    /// <summary>A picture over a bar in <paramref name="shade"/> — the colour a thing is set in now, under the picture of setting it — or a clear bar.</summary>
    private static Control Barred(LayoutShape shape, LayoutColor? shade, Button button)
    {
        var bar = new Border
        {
            Width = Side,
            Height = 3,
            CornerRadius = new CornerRadius(1),
            Background = shade is { A: > 0 } colour ? new SolidColorBrush(Color.FromArgb(colour.A, colour.R, colour.G, colour.B)) : Brushes.Transparent,
        };

        return new StackPanel { Orientation = Orientation.Vertical, Spacing = 1, Children = { Pictured(shape, button), bar } };
    }

    /// <summary>A colour drawn as itself — and a clear one, which is a colour too, as the square crossed through that says so.</summary>
    private static Control Swatched(LayoutColor shade)
    {
        var square = new Border
        {
            Width = Side,
            Height = Side,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(shade.A, shade.R, shade.G, shade.B)),
            BorderThickness = new Thickness(1),
        };
        Themed(square, Border.BorderBrushProperty, "BorderBrush", Colors.Gray);

        if (shade.A > 0) return square;

        // In the ink words are written in, because the line round it is near the colour of whatever it is drawn on.
        var line = new Line { StartPoint = new Point(2.5, Side - 2.5), EndPoint = new Point(Side - 2.5, 2.5), StrokeThickness = 1.25 };
        Themed(line, Shape.StrokeProperty, "TextBrush", Colors.Black);

        return new Grid { Width = Side, Height = Side, Children = { square, line } };
    }

    /// <summary>The mark that says a button drops something down.</summary>
    private static TextBlock Chevron() =>
        new() { Text = "", FontFamily = MarkFont, FontSize = 10, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The face the chevron is drawn in: the one the renderer's own marks are.</summary>
    private static readonly FontFamily MarkFont = new(RibbonMarks.IconFont);

    /// <summary>What drops down under <paramref name="under"/>, closing itself when the reader presses anywhere else.</summary>
    private static Popup Dropped(Control under) => new()
    {
        IsLightDismissEnabled = true,
        Placement = PlacementMode.Bottom,
        PlacementTarget = under,
    };

    /// <summary>What is dropped down, on a surface of its own.</summary>
    private static Border Dropping(Control inside)
    {
        var dropped = new Border
        {
            Child = inside,
            Margin = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
        };
        Themed(dropped, Border.BackgroundProperty, "SurfaceBrush", Colors.White);
        Themed(dropped, Border.BorderBrushProperty, "BorderBrush", Colors.Gray);

        return dropped;
    }

    /// <summary>How wide and high a picture on a button is.</summary>
    private const double Side = 16;

    /// <summary>What a reader hovering over a button, or hearing the screen read, is told it does — and the handle a journey uses it by.</summary>
    private static void Said(Button button, string name, string id)
    {
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetAutomationId(button, Named(id));
    }

    /// <summary>The automation id of the control, option or listed value <paramref name="id"/> names.</summary>
    private static string Named(string id) => "Diagram_Ribbon_" + id;

    /// <summary>A button drawn flat: no chrome of its own, the surface under the pointer lit, pressed a shade deeper, faint where it does nothing.</summary>
    private static Button Flat(Thickness padding) => new()
    {
        Padding = padding,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Cursor = new Cursor(StandardCursorType.Hand),
        Theme = FlatTheme,
    };

    /// <summary>
    /// The flat button's look: a rounded surface in the button's own background holding its content — lit from the theme's second surface
    /// under the pointer, deeper from its border pressed, and faint disabled. Made once: a control theme holds no state of its own.
    /// </summary>
    private static readonly ControlTheme FlatTheme = MadeFlat();

    private static ControlTheme MadeFlat()
    {
        var template = new FuncControlTemplate<Button>((button, scope) =>
        {
            var content = new ContentPresenter
            {
                Name = "PART_ContentPresenter",
                VerticalAlignment = VerticalAlignment.Center,
                [!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty],
                [!ContentPresenter.HorizontalAlignmentProperty] = button[!ContentControl.HorizontalContentAlignmentProperty],
                [!ContentPresenter.ForegroundProperty] = button[!TemplatedControl.ForegroundProperty],
            };

            return new Border
            {
                Name = "Surface",
                CornerRadius = new CornerRadius(4),
                Child = content,
                [!Border.BackgroundProperty] = button[!TemplatedControl.BackgroundProperty],
                [!Border.PaddingProperty] = button[!TemplatedControl.PaddingProperty],
            }.RegisterInNameScope(scope);
        });

        return new ControlTheme(typeof(Button))
        {
            Setters = { new Setter(TemplatedControl.TemplateProperty, template) },
            Children =
            {
                Lit(":pointerover", "Surface2Brush"),
                Lit(":pressed", "BorderBrush"),
                new Style(selector => selector.Nesting().Class(":disabled").Template().Name("Surface"))
                {
                    Setters = { new Setter(Visual.OpacityProperty, 0.4) },
                },
            },
        };

        static Style Lit(string state, string key) => new(selector => selector.Nesting().Class(state).Template().Name("Surface"))
        {
            Setters = { new Setter(Border.BackgroundProperty, new DynamicResourceExtension(key)) },
        };
    }

    /// <summary>The line between what sets something and what is done at once.</summary>
    private static Control Rule()
    {
        var rule = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 6) };
        Themed(rule, Border.BackgroundProperty, "BorderBrush", Colors.Gray);
        return rule;
    }

    /// <summary>
    /// <paramref name="property"/> of <paramref name="control"/> following the theme's <paramref name="key"/> as the theme changes — in
    /// <paramref name="fallback"/> where the theme has no such brush, as in a window with no application theme.
    /// </summary>
    private static void Themed(Control control, AvaloniaProperty property, string key, Color fallback)
    {
        var plain = new SolidColorBrush(fallback);
        control.Bind(property, control.GetResourceObservable(key, value => value as IBrush ?? plain));
    }
}
