using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Nexaflow.Features.Tabular.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Features.Tabular.Views;

/// <summary>
/// A column of the table's grid, standing for one <see cref="TabularColumnViewModel"/>: headed by the page's header template over it —
/// glyph, name, filter funnel — ordered the way it says, and drawing each cell's words over a wash that shows while the column is picked
/// out for filtering. Its words are the row's cell in its place (<c>Cells[i]</c>), which is also what a copy, a typed search and a screen
/// reader read.
/// </summary>
internal sealed class TabularGridColumn : NexaGridTextColumn
{
    public TabularGridColumn(TabularColumnViewModel model, IDataTemplate header, ContextMenu actions, bool sortable)
    {
        Model     = model;
        Header    = header.Build(model) is { } built ? WithContext(built, model) : model.Header;
        Text      = new ReflectionBinding($"Cells[{model.Index}]");
        Width     = new GridLength(140);
        MinWidth  = 40;
        NamesRow  = model.Index == 0;
        SortKey   = model.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CanSort   = sortable;
        CanReorder = false;
        HeaderContextMenu = actions;
        AutomationProperties.SetAutomationId(this, "Tabular_ColumnHeader");
        Bind(SortDirectionProperty, new ReflectionBinding(nameof(TabularColumnViewModel.SortDirection)) { Source = model });
    }

    public TabularColumnViewModel Model { get; }

    protected override Control BuildContent(NexaGridCell cell)
    {
        var wash = new Border { Child = base.BuildContent(cell) };
        wash.Classes.Add("tabularCell");
        wash.BindClass("picked", new ReflectionBinding(nameof(TabularColumnViewModel.IsSelected)) { Source = Model }, null!);
        return wash;
    }

    private static Control WithContext(Control built, object context)
    {
        built.DataContext = context;
        return built;
    }
}

/// <summary>
/// The table's "#" column: each row's place in the file, counted from one, muted and right-aligned — headed by "#", or by ⓘ where the file
/// began with comment lines, which its tooltip shows.
/// </summary>
internal sealed class TabularRowNumberColumn : NexaGridColumn
{
    public TabularRowNumberColumn(Control header)
    {
        Header     = header;
        Text       = new ReflectionBinding(nameof(TabularRowViewModel.Number));
        Width      = new GridLength(56);
        MinWidth   = 32;
        CanSort    = false;
        CanReorder = false;
    }

    protected override Control BuildContent(NexaGridCell cell)
    {
        var number = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Stretch };
        number.Classes.Add("rowNumber");
        if (Text is { } binding) number.Bind(TextBlock.TextProperty, binding);
        return number;
    }
}
