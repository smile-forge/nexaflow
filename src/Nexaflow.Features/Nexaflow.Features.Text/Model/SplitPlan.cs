using System.Globalization;
using System.Text.RegularExpressions;

using Nexaflow.IO.Common;

namespace Nexaflow.Features.Text.Model;

/// <summary>
/// What a split of the file asks for, read from the split panel's mode and the value written beside it: so many lines a part, so many
/// megabytes a part, or a new part at every line a regular expression matches.
/// </summary>
public static class SplitPlan
{
    /// <summary>The key of what the value means for <paramref name="mode"/>, and the value a split by it starts with.</summary>
    public static (string HintKey, string Value) Starting(SplitMode mode) => mode switch
    {
        SplitMode.BySize  => ("Text.Viewer.Split.MegabytesPerFile", "10"),
        SplitMode.ByRegex => ("Text.Viewer.Split.RegexHint",        "^"),
        _                 => ("Text.Viewer.Split.LinesPerFile",     "1000"),
    };

    /// <summary>
    /// The split <paramref name="value"/> asks for by <paramref name="mode"/>; false, with the key of what is wrong with it, where it asks for
    /// none — a size or a count that is not positive, or a pattern that is missing or does not read.
    /// </summary>
    public static bool TryRead(SplitMode mode, string value, out SplitOptions options, out string problemKey)
    {
        (options, problemKey) = (new SplitOptions { Mode = mode }, string.Empty);

        switch (mode)
        {
            case SplitMode.BySize:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var megabytes) || megabytes <= 0)
                {
                    problemKey = "Text.Viewer.Split.PositiveSize";
                    return false;
                }
                options = new SplitOptions { Mode = mode, MaxBytesPerPart = (long)(megabytes * 1024 * 1024) };
                return true;

            case SplitMode.ByLineCount:
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out var lines) || lines <= 0)
                {
                    problemKey = "Text.Viewer.Split.PositiveLineCount";
                    return false;
                }
                options = new SplitOptions { Mode = mode, LinesPerPart = lines };
                return true;

            default:
                if (string.IsNullOrWhiteSpace(value))
                {
                    problemKey = "Text.Viewer.Split.PatternRequired";
                    return false;
                }
                try { _ = new Regex(value); }
                catch (ArgumentException)
                {
                    problemKey = "Text.Viewer.Split.PatternInvalid";
                    return false;
                }
                options = new SplitOptions { Mode = mode, BoundaryPattern = value };
                return true;
        }
    }
}
