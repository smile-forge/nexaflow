using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The status chip an <c>ISearchable</c> page leaves behind after a <c>?</c> search: how many matches,
/// what was searched for, previous/next stepping and dismiss.
/// <para>
/// It binds by <b>convention</b> to whatever page ViewModel is its DataContext — <c>IsSearchActive</c>,
/// <c>SearchMatchCount</c>, <c>CurrentSearchTerm</c>, <c>HasSearchMatches</c>,
/// <c>FindPreviousMatchCommand</c>, <c>FindNextMatchCommand</c>, <c>ClearSearchCommand</c> — rather than
/// through an interface, because those names are already the shared shape of every implementor and a
/// shared control cannot bind to an interface it does not reference. Adding a member to that shape is the
/// page's job; this control only reads it. With no page behind it, it is not shown.
/// </para>
/// <para>
/// Set <see cref="PagePrefix"/> to the page's automation prefix ("Editor", "Log", …) and the chip's five
/// AutomationIds compose from it, so each page keeps ids of its own without a per-page copy of the markup.
/// </para>
/// </summary>
public partial class SearchStatusChip : UserControl
{
    /// <summary>Automation prefix for this page — "Editor", "Markdown", "Email", "Log", "Tabular", "Json".
    /// Yields <c>{PagePrefix}_SearchStatus</c>, <c>_SearchMatchCount</c>, <c>_SearchPrevious</c>,
    /// <c>_SearchNext</c>, <c>_SearchClear</c>.</summary>
    public static readonly StyledProperty<string> PagePrefixProperty =
        AvaloniaProperty.Register<SearchStatusChip, string>(nameof(PagePrefix), string.Empty);

    /// <summary>Optional marker appended to the count — "+" when the page stopped scanning at a cap, so a
    /// floor is never shown as an exact total.</summary>
    public static readonly StyledProperty<string> SuffixTextProperty =
        AvaloniaProperty.Register<SearchStatusChip, string>(nameof(SuffixText), string.Empty);

    // Composed ids, exposed as read-only properties so the markup can bind them and a UI test can still find
    // each element by the exact id its page used before this control existed.
    public static readonly DirectProperty<SearchStatusChip, string> AutomationIdStatusProperty =
        AvaloniaProperty.RegisterDirect<SearchStatusChip, string>(nameof(AutomationIdStatus), chip => chip.AutomationIdStatus);

    public static readonly DirectProperty<SearchStatusChip, string> AutomationIdMatchCountProperty =
        AvaloniaProperty.RegisterDirect<SearchStatusChip, string>(nameof(AutomationIdMatchCount), chip => chip.AutomationIdMatchCount);

    public static readonly DirectProperty<SearchStatusChip, string> AutomationIdPreviousProperty =
        AvaloniaProperty.RegisterDirect<SearchStatusChip, string>(nameof(AutomationIdPrevious), chip => chip.AutomationIdPrevious);

    public static readonly DirectProperty<SearchStatusChip, string> AutomationIdNextProperty =
        AvaloniaProperty.RegisterDirect<SearchStatusChip, string>(nameof(AutomationIdNext), chip => chip.AutomationIdNext);

    public static readonly DirectProperty<SearchStatusChip, string> AutomationIdClearProperty =
        AvaloniaProperty.RegisterDirect<SearchStatusChip, string>(nameof(AutomationIdClear), chip => chip.AutomationIdClear);

    private string _automationIdStatus = string.Empty;
    private string _automationIdMatchCount = string.Empty;
    private string _automationIdPrevious = string.Empty;
    private string _automationIdNext = string.Empty;
    private string _automationIdClear = string.Empty;

    public SearchStatusChip() => InitializeComponent();

    public string PagePrefix
    {
        get => GetValue(PagePrefixProperty);
        set => SetValue(PagePrefixProperty, value);
    }

    public string SuffixText
    {
        get => GetValue(SuffixTextProperty);
        set => SetValue(SuffixTextProperty, value);
    }

    public string AutomationIdStatus
    {
        get => _automationIdStatus;
        private set => SetAndRaise(AutomationIdStatusProperty, ref _automationIdStatus, value);
    }

    public string AutomationIdMatchCount
    {
        get => _automationIdMatchCount;
        private set => SetAndRaise(AutomationIdMatchCountProperty, ref _automationIdMatchCount, value);
    }

    public string AutomationIdPrevious
    {
        get => _automationIdPrevious;
        private set => SetAndRaise(AutomationIdPreviousProperty, ref _automationIdPrevious, value);
    }

    public string AutomationIdNext
    {
        get => _automationIdNext;
        private set => SetAndRaise(AutomationIdNextProperty, ref _automationIdNext, value);
    }

    public string AutomationIdClear
    {
        get => _automationIdClear;
        private set => SetAndRaise(AutomationIdClearProperty, ref _automationIdClear, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PagePrefixProperty) return;

        var prefix = change.GetNewValue<string?>() ?? string.Empty;
        AutomationIdStatus     = prefix + "_SearchStatus";
        AutomationIdMatchCount = prefix + "_SearchMatchCount";
        AutomationIdPrevious   = prefix + "_SearchPrevious";
        AutomationIdNext       = prefix + "_SearchNext";
        AutomationIdClear      = prefix + "_SearchClear";
    }
}
