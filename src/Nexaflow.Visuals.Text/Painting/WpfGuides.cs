using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.TextFormatting;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Surface;
using Nexaflow.Visuals.Text.Fonts;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Icons;

namespace Nexaflow.Visuals.Text.Painting;

/// <summary>The pixel grid a piece's edges land on, as WPF's guideline set.</summary>
public sealed class WpfGuides(GuidelineSet guides) : LayoutGuides
{
    public GuidelineSet Set { get; } = Frozen(guides);

    private static GuidelineSet Frozen(GuidelineSet guides)
    {
        if (!guides.IsFrozen) guides.Freeze();
        return guides;
    }
}
