using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using Nexaflow.Localization;
using Nexaflow.Shell.ViewModels;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// Draws one reflected config property as its row: the label, the editor its kind calls for — a text box, a folder or file path with
/// a browse button, a choice of the enum's values or of a list, a switch — and, under a setting decided outside the app, why it is
/// not the user's to change here. The Options panel and the config editor each hold one, differing in how a typed value is taken
/// (as typed, or on leaving the box), whether a value can be cleared, and the prefix their buttons are known by.
/// </summary>
public sealed class PropertyEditors : IDataTemplate
{
    /// <summary>The width of the label column, which a ruled row's note lines up under.</summary>
    private const double LabelWidth = 180;

    /// <summary>What the browse buttons are known by to UI Automation: <c>{prefix}_BrowseFolder</c>, <c>{prefix}_BrowseFile</c>.</summary>
    public string AutomationPrefix { get; init; } = "Options";

    /// <summary>Whether a text row offers a button that clears its value, shown while the row is pointed at or holds the focus.</summary>
    public bool Clearable { get; init; }

    /// <summary>Whether text is taken as it is typed rather than when the box is left.</summary>
    public bool TakesTextAsTyped { get; init; }

    /// <summary>The fixed id a switch is known by; unset, each switch is known by its property's own id.</summary>
    public string? ToggleAutomationId { get; init; }

    public bool Match(object? data) => data is PropertyEditViewModel;

    public Control? Build(object? param)
    {
        if (param is not PropertyEditViewModel property) return null;

        var row = new StackPanel();
        row.Children.Add(Row(property));
        if (property.IsRuled)
            row.Children.Add(new TextBlock
            {
                Text         = property.Note,
                Margin       = new Thickness(LabelWidth, -2, 0, 6),
                FontSize     = 11,
                TextWrapping = TextWrapping.Wrap,
                Classes      = { "muted" },
            });
        return row;
    }

    private Grid Row(PropertyEditViewModel property)
    {
        var grid = new Grid
        {
            Margin            = new Thickness(0, 6),
            ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*,Auto"),
            Classes           = { "optionRow" },
        };
        grid.Children.Add(new TextBlock
        {
            [!TextBlock.TextProperty] = new ReflectionBinding(nameof(PropertyEditViewModel.Label)),
            FontSize                  = 12,
            TextWrapping              = TextWrapping.Wrap,
            Margin                    = new Thickness(0, 0, 12, 0),
            VerticalAlignment         = VerticalAlignment.Center,
            Classes                   = { "muted" },
        });

        var (editor, beside) = EditorFor(property);

        editor.Bind(InputElement.IsEnabledProperty, new ReflectionBinding(nameof(PropertyEditViewModel.IsEnabled)));
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);

        if (beside is not null)
        {
            beside.Bind(InputElement.IsEnabledProperty, new ReflectionBinding(nameof(PropertyEditViewModel.IsEnabled)));
            Grid.SetColumn(beside, 2);
            grid.Children.Add(beside);
        }
        return grid;
    }


    /// <summary>The editor <paramref name="property"/>'s kind calls for, and what stands beside it: a browse button, a clear button, or nothing.</summary>
    private (Control Editor, Control? Beside) EditorFor(PropertyEditViewModel property) => property.EditorKind switch
    {
        PropertyEditorKind.FolderPath   => (PathBox(), Browse("BrowseFolder", "Shell.Options.BrowseFolder", nameof(PropertyEditViewModel.BrowseFolderCommand))),
        PropertyEditorKind.FilePath     => (PathBox(), Browse("BrowseFile", "Shell.Options.BrowseFile", nameof(PropertyEditViewModel.BrowseFileCommand))),
        PropertyEditorKind.EnumComboBox => (Choice(nameof(PropertyEditViewModel.EnumOptions)), null),
        PropertyEditorKind.ListComboBox => (Choice(nameof(PropertyEditViewModel.ListOptions)), null),
        PropertyEditorKind.Toggle       => (Switch(), null),
        _                               => (TextEntry(), Clearable ? ClearButton() : null),
    };

    private TextBox TextEntry()
    {
        var box = new TextBox { FontSize = 12 };
        box.Bind(TextBox.TextProperty, new ReflectionBinding(nameof(PropertyEditViewModel.Value))
        {
            UpdateSourceTrigger = TakesTextAsTyped ? UpdateSourceTrigger.PropertyChanged : UpdateSourceTrigger.LostFocus,
        });
        box.Bind(AutomationProperties.AutomationIdProperty, new ReflectionBinding(nameof(PropertyEditViewModel.AutomationId)));
        return box;
    }

    /// <summary>A path's box: taken on leaving it, and marked — with why as its tooltip — while what it holds is not a usable path.</summary>
    private static TextBox PathBox()
    {
        var box = new TextBox { FontSize = 12 };
        box.Bind(TextBox.TextProperty, new ReflectionBinding(nameof(PropertyEditViewModel.Value)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
        box.Bind(AutomationProperties.AutomationIdProperty, new ReflectionBinding(nameof(PropertyEditViewModel.AutomationId)));
        box.Bind(ToolTip.TipProperty, new ReflectionBinding(nameof(PropertyEditViewModel.ValidationError)));
        box.BindClass("invalid", new ReflectionBinding(nameof(PropertyEditViewModel.ValidationError))
        {
            Converter = StringConverters.IsNotNullOrEmpty,
        }, box);
        return box;
    }

    private ComboBox Choice(string options)
    {
        var choice = new ComboBox
        {
            HorizontalAlignment   = HorizontalAlignment.Stretch,
            SelectedValueBinding  = new ReflectionBinding(nameof(Features.Common.ConfigListOption.Value)),
            DisplayMemberBinding  = new ReflectionBinding(nameof(Features.Common.ConfigListOption.Display)),
        };
        choice.Bind(ItemsControl.ItemsSourceProperty, new ReflectionBinding(options));
        choice.Bind(SelectingItemsControl.SelectedValueProperty, new ReflectionBinding(nameof(PropertyEditViewModel.Value)) { Mode = BindingMode.TwoWay });
        choice.Bind(AutomationProperties.AutomationIdProperty, new ReflectionBinding(nameof(PropertyEditViewModel.AutomationId)));
        return choice;
    }

    private ToggleSwitch Switch()
    {
        var toggle = new ToggleSwitch { OnContent = null, OffContent = null };
        toggle.Bind(ToggleSwitch.IsCheckedProperty, new ReflectionBinding(nameof(PropertyEditViewModel.Value)) { Mode = BindingMode.TwoWay });
        if (ToggleAutomationId is { } fixedId) AutomationProperties.SetAutomationId(toggle, fixedId);
        else toggle.Bind(AutomationProperties.AutomationIdProperty, new ReflectionBinding(nameof(PropertyEditViewModel.AutomationId)));
        return toggle;
    }

    private Button Browse(string action, string tipKey, string command)
    {
        var button = new Button
        {
            Margin  = new Thickness(6, 0, 0, 0),
            Classes = { "icon" },
            Content = new TextBlock { Text = "…", FontSize = 12, Classes = { "muted" } },
        };
        AutomationProperties.SetAutomationId(button, $"{AutomationPrefix}_{action}");
        ToolTip.SetTip(button, Str.Get(tipKey));
        button.Bind(Button.CommandProperty, new ReflectionBinding(command));
        return button;
    }

    private Button ClearButton()
    {
        var button = new Button
        {
            Margin  = new Thickness(4, 0, 0, 0),
            Classes = { "clearValue" },
            Content = new TextBlock { Text = "✕", FontSize = 10, Classes = { "muted" } },
        };
        AutomationProperties.SetAutomationId(button, $"{AutomationPrefix}_ClearValue");
        ToolTip.SetTip(button, Str.Get("Shell.Options.Clear"));
        button.Bind(Button.CommandProperty, new ReflectionBinding(nameof(PropertyEditViewModel.ClearValueCommand)));
        return button;
    }
}
