// The control type, landmark and expand/collapse mappings here follow Avalonia's own Windows bridge
// (src/Windows/Avalonia.Win32.Automation/AutomationNode.cs and AutomationNode.ExpandCollapse.cs, Avalonia 12.2.1), so an
// element reads to UI Automation exactly as it did there. Avalonia is licensed under the MIT License:
//
// The MIT License (MIT)
//
// Copyright (c) AvaloniaUI OÜ
// All Rights Reserved
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>Avalonia's automation vocabulary in UI Automation's numbers, as Avalonia's own Windows bridge translates it.</summary>
internal static class UiaTranslation
{
    /// <summary>The UI Automation control type an Avalonia one reads as; a type UI Automation has no word for is a group or a pane.</summary>
    public static UiaControlType ControlType(AutomationControlType type) => type switch
    {
        AutomationControlType.None => UiaControlType.Group,
        AutomationControlType.Button => UiaControlType.Button,
        AutomationControlType.Calendar => UiaControlType.Calendar,
        AutomationControlType.CheckBox => UiaControlType.CheckBox,
        AutomationControlType.ComboBox => UiaControlType.ComboBox,
        AutomationControlType.ComboBoxItem => UiaControlType.ListItem,
        AutomationControlType.Edit => UiaControlType.Edit,
        AutomationControlType.Hyperlink => UiaControlType.Hyperlink,
        AutomationControlType.Image => UiaControlType.Image,
        AutomationControlType.ListItem => UiaControlType.ListItem,
        AutomationControlType.List => UiaControlType.List,
        AutomationControlType.Menu => UiaControlType.Menu,
        AutomationControlType.MenuBar => UiaControlType.MenuBar,
        AutomationControlType.MenuItem => UiaControlType.MenuItem,
        AutomationControlType.ProgressBar => UiaControlType.ProgressBar,
        AutomationControlType.RadioButton => UiaControlType.RadioButton,
        AutomationControlType.ScrollBar => UiaControlType.ScrollBar,
        AutomationControlType.Slider => UiaControlType.Slider,
        AutomationControlType.Spinner => UiaControlType.Spinner,
        AutomationControlType.StatusBar => UiaControlType.StatusBar,
        AutomationControlType.Tab => UiaControlType.Tab,
        AutomationControlType.TabItem => UiaControlType.TabItem,
        AutomationControlType.Text => UiaControlType.Text,
        AutomationControlType.ToolBar => UiaControlType.ToolBar,
        AutomationControlType.ToolTip => UiaControlType.ToolTip,
        AutomationControlType.Tree => UiaControlType.Tree,
        AutomationControlType.TreeItem => UiaControlType.TreeItem,
        AutomationControlType.Custom => UiaControlType.Custom,
        AutomationControlType.Group => UiaControlType.Group,
        AutomationControlType.Thumb => UiaControlType.Thumb,
        AutomationControlType.DataGrid => UiaControlType.DataGrid,
        AutomationControlType.DataItem => UiaControlType.DataItem,
        AutomationControlType.Document => UiaControlType.Document,
        AutomationControlType.SplitButton => UiaControlType.SplitButton,
        AutomationControlType.Window => UiaControlType.Window,
        AutomationControlType.Pane => UiaControlType.Pane,
        AutomationControlType.Header => UiaControlType.Header,
        AutomationControlType.HeaderItem => UiaControlType.HeaderItem,
        AutomationControlType.Table => UiaControlType.Table,
        AutomationControlType.TitleBar => UiaControlType.TitleBar,
        AutomationControlType.Separator => UiaControlType.Separator,
        AutomationControlType.Expander => UiaControlType.Group,
        AutomationControlType.ScrollViewer => UiaControlType.Pane,
        _ => UiaControlType.Custom,
    };

    /// <summary>The UI Automation landmark an Avalonia one reads as — the ones it has no word for are custom — or none.</summary>
    public static int? Landmark(AutomationLandmarkType? landmark) => landmark switch
    {
        AutomationLandmarkType.Banner or AutomationLandmarkType.Complementary or AutomationLandmarkType.ContentInfo or AutomationLandmarkType.Region => (int)UiaLandmark.Custom,
        AutomationLandmarkType.Form => (int)UiaLandmark.Form,
        AutomationLandmarkType.Main => (int)UiaLandmark.Main,
        AutomationLandmarkType.Navigation => (int)UiaLandmark.Navigation,
        AutomationLandmarkType.Search => (int)UiaLandmark.Search,
        _ => null,
    };

    /// <summary>What a custom landmark is called, for the landmarks UI Automation has no type of its own for.</summary>
    public static string? LocalizedLandmark(AutomationLandmarkType? landmark) => landmark switch
    {
        AutomationLandmarkType.Banner => "banner",
        AutomationLandmarkType.Complementary => "complementary",
        AutomationLandmarkType.ContentInfo => "content information",
        AutomationLandmarkType.Region => "region",
        _ => null,
    };

    /// <summary>A heading level, one to nine, as UI Automation numbers it; anything else is no heading.</summary>
    public static UiaHeadingLevel HeadingLevel(int level) =>
        level is >= 1 and <= 9 ? UiaHeadingLevel.Level1 + (level - 1) : UiaHeadingLevel.None;

    /// <summary>An expand/collapse state in UI Automation's order, which puts partly expanded before a leaf where Avalonia does not.</summary>
    public static int ExpandCollapseState(ExpandCollapseState state) => state switch
    {
        global::Avalonia.Automation.ExpandCollapseState.Collapsed => 0,
        global::Avalonia.Automation.ExpandCollapseState.Expanded => 1,
        global::Avalonia.Automation.ExpandCollapseState.PartiallyExpanded => 2,
        global::Avalonia.Automation.ExpandCollapseState.LeafNode => 3,
        _ => 0,
    };
}
