using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Visuals.Avalonia.Text.Printing;

/// <summary>
/// What a print asks before it prints, asked in the window itself rather than in one of the system's dialogs: which printer, on which of its
/// papers, which way up and how many copies — on the app's own modal card (<see cref="ModalCard"/>), over the window it was asked from, laid on
/// that window's overlay so it covers whatever page asked. Each printer's papers are read from it when it is chosen, off the window's thread,
/// and the ticket the choices come to is checked by its driver before the panel closes, so what it hands back is a ticket the printer takes.
/// </summary>
internal sealed class PrintPanel : UserControl
{
    private readonly TaskCompletionSource<PrintChoice?> _chosen = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ComboBox _printer;
    private readonly ComboBox _paper;
    private readonly RadioButton _portrait;
    private readonly RadioButton _landscape;
    private readonly NumericUpDown _copies;
    private readonly Button _print;
    private readonly TextBlock _note;

    /// <summary>The printer chosen now, with its Print Ticket service open — let go of when another is chosen or the panel closes.</summary>
    private IPrinterTickets? _tickets;

    /// <summary>Where a printer's papers and tickets are asked.</summary>
    private readonly IPrintSpooler _spooler;

    /// <summary>Counts the printers asked about, so papers read for one chosen and left are not shown for the one chosen since.</summary>
    private int _asked;

    private PrintPanel(IPrintSpooler spooler, IReadOnlyList<string> printers, bool? landscape)
    {
    _spooler = spooler;
        _printer = new ComboBox { ItemsSource = printers, HorizontalAlignment = HorizontalAlignment.Stretch };
        _paper = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = false };
        _portrait = new RadioButton { Content = Str.Get("Text.Print.Portrait"), GroupName = "Orientation", IsChecked = landscape != true };
        _landscape = new RadioButton { Content = Str.Get("Text.Print.Landscape"), GroupName = "Orientation", IsChecked = landscape == true, Margin = new Thickness(12, 0, 0, 0) };
        _copies = new NumericUpDown { Minimum = 1, Maximum = 999, Value = 1, Increment = 1, FormatString = "0", HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 96 };
        _note = new TextBlock { TextWrapping = global::Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
        _note.Bind(TextBlock.ForegroundProperty, _note.GetResourceObservable("TextMutedBrush"));

        _print = new Button { Content = Str.Get("Text.Print.Print"), IsDefault = true, IsEnabled = false, MinWidth = 88 };
        var cancel = new Button { Content = Str.Get("Text.Print.Cancel"), IsCancel = true, MinWidth = 88, Margin = new Thickness(8, 0, 0, 0) };

        Named(_printer, "Print_Printer", "Text.Print.Printer");
        Named(_paper, "Print_Paper", "Text.Print.Paper");
        AutomationProperties.SetAutomationId(_portrait, "Print_Portrait");
        AutomationProperties.SetAutomationId(_landscape, "Print_Landscape");
        Named(_copies, "Print_Copies", "Text.Print.Copies");
        AutomationProperties.SetAutomationId(_print, "Print_Go");
        AutomationProperties.SetAutomationId(cancel, "Print_Cancel");

        _printer.SelectionChanged += (_, _) => Chosen(_printer.SelectedItem as string);
        _print.Click += async (_, _) => await PrintAsync();
        cancel.Click += (_, _) => Answer(null);

        var form = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)],
            RowSpacing = 10,
            ColumnSpacing = 12,
        };

        Row(form, 0, "Text.Print.Printer", _printer);
        Row(form, 1, "Text.Print.Paper", _paper);
        Row(form, 2, "Text.Print.Orientation", new StackPanel { Orientation = Orientation.Horizontal, Children = { _portrait, _landscape } });
        Row(form, 3, "Text.Print.Copies", _copies);

        Grid.SetRow(_note, 4);
        Grid.SetColumnSpan(_note, 2);
        form.Children.Add(_note);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { _print, cancel } };
        Grid.SetRow(buttons, 5);
        Grid.SetColumnSpan(buttons, 2);
        form.Children.Add(buttons);

        Content = form;
        Cancelling = new RelayCommand(() => Answer(null));

        if (printers.Count > 0) _printer.SelectedIndex = 0;
    }

    /// <summary>What Escape on the card runs: the print put away.</summary>
    private IRelayCommand Cancelling { get; }

    /// <summary>
    /// Asks, over <paramref name="window"/>, how <paramref name="title"/> is to be printed on <paramref name="printers"/>, turned as
    /// <paramref name="landscape"/> says where it says — and answers the choice, or null where the reader put the print away.
    /// </summary>
    public static async Task<PrintChoice?> AskAsync(TopLevel window, IPrintSpooler spooler, string title, IReadOnlyList<string> printers, bool? landscape, CancellationToken ct)
    {
        if (OverlayLayer.GetOverlayLayer(window) is not { } overlay) throw new InvalidOperationException("the window has no overlay to ask on");

        var panel = new PrintPanel(spooler, printers, landscape);
        var card = new ModalCard
        {
            Header = string.IsNullOrWhiteSpace(title) ? Str.Get("Text.Print.Title") : Str.Format("Text.Print.TitleOf", title),
            Content = panel,
            CardWidth = 420,
            CancelCommand = panel.Cancelling,
            Width = overlay.Bounds.Width,
            Height = overlay.Bounds.Height,
        };

        void Sized(object? sender, SizeChangedEventArgs args) => (card.Width, card.Height) = (args.NewSize.Width, args.NewSize.Height);

        overlay.SizeChanged += Sized;
        overlay.Children.Add(card);
        card.IsOpen = true;

        await using var abandoned = ct.Register(() => Dispatcher.UIThread.Post(() => panel.Answer(null)));
        try
        {
            return await panel._chosen.Task;
        }
        finally
        {
            overlay.SizeChanged -= Sized;
            card.IsOpen = false;
            overlay.Children.Remove(card);
            panel.Release();
        }
    }

    /// <summary>A printer chosen: its papers read from it, off the window's thread, and offered — the one it is set to chosen.</summary>
    private async void Chosen(string? printer)
    {
        var asked = ++_asked;
        (_paper.ItemsSource, _paper.IsEnabled, _print.IsEnabled) = (null, false, false);
        Say(printer is null ? null : Str.Get("Text.Print.Reading"));
        Release();

        if (printer is null) return;

        try
        {
            var (tickets, papers) = await Task.Run(() =>
            {
                var opened = _spooler.Open(printer);
                return (opened, opened.Papers());
            });

            if (asked != _asked)
            {
                tickets.Dispose();
                return;
            }

            _tickets = tickets;
            _paper.ItemsSource = papers;
            _paper.SelectedIndex = papers.Count > 0 ? 0 : -1;
            (_paper.IsEnabled, _print.IsEnabled) = (papers.Count > 0, papers.Count > 0);
            Say(papers.Count > 0 ? null : Str.Get("Text.Print.NoPaper"));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (asked == _asked) Say(Str.Format("Text.Print.Unreadable", printer, ex.Message));
        }
    }

    /// <summary>The choices made a ticket the printer's driver has checked, and handed back — or what went wrong said, and the panel left open.</summary>
    private async Task PrintAsync()
    {
        if (_tickets is not { } tickets || _paper.SelectedItem is not PrintPaper paper) return;

        var (landscape, copies) = (_landscape.IsChecked == true, (int)(_copies.Value ?? 1));
        _print.IsEnabled = false;

        try
        {
            var ticket = await Task.Run(() => tickets.Ticket(paper, landscape, copies));
            Answer(new PrintChoice(tickets.Printer, ticket));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Say(Str.Format("Text.Print.Unreadable", tickets.Printer, ex.Message));
            _print.IsEnabled = true;
        }
    }

    private void Answer(PrintChoice? choice) => _chosen.TrySetResult(choice);

    private void Release()
    {
        _tickets?.Dispose();
        _tickets = null;
    }

    private void Say(string? note) => (_note.Text, _note.IsVisible) = (note, note is not null);

    private static void Row(Grid form, int row, string label, Control control)
    {
        var name = new TextBlock { Text = Str.Get(label), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(name, row);
        Grid.SetRow(control, row);
        Grid.SetColumn(control, 1);
        form.Children.Add(name);
        form.Children.Add(control);
    }

    private static void Named(Control control, string id, string name)
    {
        AutomationProperties.SetAutomationId(control, id);
        AutomationProperties.SetName(control, Str.Get(name));
    }
}

/// <summary>What the reader chose to print on: the printer, and the ticket its driver checked for the paper, the way up and the copies.</summary>
internal sealed record PrintChoice(string Printer, PrintTicketed Ticket);
