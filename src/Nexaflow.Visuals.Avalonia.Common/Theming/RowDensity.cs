namespace Nexaflow.Visuals.Avalonia.Common.Theming;

/// <summary>
/// How close together the rows of the file lists and their folder trees sit — the shell's "Compact view" setting. Compact, the
/// rows sit as they were drawn; otherwise each is <see cref="SpaciousGrowth"/> taller, easier to aim at.
/// <para>
/// Static for the reason <see cref="TextTypography"/> is: the shell owns the setting and pushes it in, and what reads it is a
/// view made from XAML. A view follows <see cref="Changed"/> only while it is shown, so the static never holds one let go.
/// </para>
/// </summary>
public static class RowDensity
{
    /// <summary>How much taller a row is when the view is not compact.</summary>
    public const double SpaciousGrowth = 0.10;

    private static bool _isCompact = true;

    /// <summary>Raised when <see cref="IsCompact"/> changes, on the thread that changed it — the shell's, as it applies its settings.</summary>
    public static event EventHandler? Changed;

    /// <summary>Whether rows sit as close as they were drawn. They do until the shell says otherwise.</summary>
    public static bool IsCompact
    {
        get => _isCompact;
        set
        {
            if (_isCompact == value) return;
            _isCompact = value;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>The height, in whole pixels, of a row drawn <paramref name="compactHeight"/> tall in a compact view.</summary>
    public static double RowHeight(double compactHeight)
        => IsCompact ? compactHeight : Math.Round(compactHeight * (1 + SpaciousGrowth));
}
