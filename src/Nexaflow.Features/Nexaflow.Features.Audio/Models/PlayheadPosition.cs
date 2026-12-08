using System.Globalization;

namespace Nexaflow.Features.Audio.Models;

/// <summary>Where in a track someone asks to be: whole or fractional seconds (<c>90</c>), or <c>mm:ss</c> / <c>h:mm:ss</c>
/// (<c>1:30</c>).</summary>
public static class PlayheadPosition
{
    /// <summary>The position <paramref name="text"/> names, or null when it names none.</summary>
    public static TimeSpan? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim();

        if (s.Contains(':'))
        {
            var parts = s.Split(':');
            if (parts.Length is < 2 or > 3) return null;
            double total = 0;
            foreach (var part in parts)
            {
                if (!double.TryParse(part, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) || v < 0)
                    return null;
                total = total * 60 + v;
            }
            return TimeSpan.FromSeconds(total);
        }

        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var secs) && secs >= 0
            ? TimeSpan.FromSeconds(secs)
            : null;
    }
}
