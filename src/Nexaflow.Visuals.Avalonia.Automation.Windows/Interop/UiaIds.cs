namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

// UI Automation's numbered vocabulary, as UIAutomationClient.h numbers it — only the ids the bridge answers or raises.

/// <summary>The element properties the bridge answers or raises changes of.</summary>
internal enum UiaProperty
{
    RuntimeId = 30000,
    BoundingRectangle = 30001,
    ProcessId = 30002,
    ControlType = 30003,
    LocalizedControlType = 30004,
    Name = 30005,
    AcceleratorKey = 30006,
    AccessKey = 30007,
    HasKeyboardFocus = 30008,
    IsKeyboardFocusable = 30009,
    IsEnabled = 30010,
    AutomationId = 30011,
    ClassName = 30012,
    HelpText = 30013,
    ClickablePoint = 30014,
    Culture = 30015,
    IsControlElement = 30016,
    IsContentElement = 30017,
    LabeledBy = 30018,
    ItemType = 30021,
    IsOffscreen = 30022,
    FrameworkId = 30024,
    ItemStatus = 30026,
    ValueValue = 30045,
    ValueIsReadOnly = 30046,
    RangeValueValue = 30047,
    RangeValueIsReadOnly = 30048,
    RangeValueMinimum = 30049,
    RangeValueMaximum = 30050,
    ScrollHorizontalScrollPercent = 30053,
    ScrollHorizontalViewSize = 30054,
    ScrollVerticalScrollPercent = 30055,
    ScrollVerticalViewSize = 30056,
    ScrollHorizontallyScrollable = 30057,
    ScrollVerticallyScrollable = 30058,
    SelectionSelection = 30059,
    SelectionCanSelectMultiple = 30060,
    SelectionIsSelectionRequired = 30061,
    ExpandCollapseExpandCollapseState = 30070,
    SelectionItemIsSelected = 30079,
    SelectionItemSelectionContainer = 30080,
    ToggleToggleState = 30086,
    LiveSetting = 30135,
    LandmarkType = 30157,
    LocalizedLandmarkType = 30158,
    HeadingLevel = 30173,
}

/// <summary>The control patterns the bridge can hand out.</summary>
internal enum UiaPattern
{
    Invoke = 10000,
    Selection = 10001,
    Value = 10002,
    RangeValue = 10003,
    Scroll = 10004,
    ExpandCollapse = 10005,
    SelectionItem = 10010,
    Text = 10014,
    Toggle = 10015,
    ScrollItem = 10017,
}

/// <summary>The events the bridge raises.</summary>
internal enum UiaEvent
{
    StructureChanged = 20002,
    AutomationPropertyChanged = 20004,
    AutomationFocusChanged = 20005,
    TextSelectionChanged = 20014,
    TextChanged = 20015,
    LiveRegionChanged = 20024,
}

/// <summary>The control types an element can be.</summary>
internal enum UiaControlType
{
    Button = 50000,
    Calendar = 50001,
    CheckBox = 50002,
    ComboBox = 50003,
    Edit = 50004,
    Hyperlink = 50005,
    Image = 50006,
    ListItem = 50007,
    List = 50008,
    Menu = 50009,
    MenuBar = 50010,
    MenuItem = 50011,
    ProgressBar = 50012,
    RadioButton = 50013,
    ScrollBar = 50014,
    Slider = 50015,
    Spinner = 50016,
    StatusBar = 50017,
    Tab = 50018,
    TabItem = 50019,
    Text = 50020,
    ToolBar = 50021,
    ToolTip = 50022,
    Tree = 50023,
    TreeItem = 50024,
    Custom = 50025,
    Group = 50026,
    Thumb = 50027,
    DataGrid = 50028,
    DataItem = 50029,
    Document = 50030,
    SplitButton = 50031,
    Window = 50032,
    Pane = 50033,
    Header = 50034,
    HeaderItem = 50035,
    Table = 50036,
    TitleBar = 50037,
    Separator = 50038,
}

/// <summary>The landmarks a region of a window can be.</summary>
internal enum UiaLandmark
{
    Custom = 80000,
    Form = 80001,
    Main = 80002,
    Navigation = 80003,
    Search = 80004,
}

/// <summary>The heading levels, none and one to nine.</summary>
internal enum UiaHeadingLevel
{
    None = 80050,
    Level1 = 80051,
}

/// <summary>How a structure-changed event says the tree changed beneath an element.</summary>
internal enum StructureChangeType
{
    ChildAdded = 0,
    ChildRemoved = 1,
    ChildrenInvalidated = 2,
    ChildrenBulkAdded = 3,
    ChildrenBulkRemoved = 4,
    ChildrenReordered = 5,
}
