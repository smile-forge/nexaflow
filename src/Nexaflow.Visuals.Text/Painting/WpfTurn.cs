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

/// <summary>A turn, as the frozen transform WPF pushes.</summary>
public sealed class WpfTurn : LayoutTurn
{
    public WpfTurn(LayoutMatrix matrix)
    {
        var transform = new MatrixTransform(matrix.ToWpf());
        transform.Freeze();
        Transform = transform;
        Matrix = matrix;
    }

    public WpfTurn(Transform transform)
    {
        Transform = transform.IsFrozen ? transform : (Transform)transform.GetAsFrozen();
        Matrix = Transform.Value.ToLayout();
    }

    public Transform Transform { get; }

    public override LayoutMatrix Matrix { get; }
}
