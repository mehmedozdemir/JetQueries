using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using JetQueries.Presentation.Resources;

namespace JetQueries.Presentation.ViewModels;

/// <summary>Dates and times as every screen shows them: in the user's culture, with "today" and "yesterday" when recent.</summary>
public static partial class DisplayTime
{
    /// <summary>"Bugün 21:28", "Dün 09:10", else the culture's short date and time ("24.11.2026 23:00").</summary>
    public static string When(DateTimeOffset at, DateTimeOffset? now = null)
    {
        var local = at.ToLocalTime();
        var today = (now ?? DateTimeOffset.Now).ToLocalTime().Date;
        var time = local.ToString("t", CultureInfo.CurrentCulture);
        return local.Date == today ? Format(Strings.TimeToday, time)
            : local.Date == today.AddDays(-1) ? Format(Strings.TimeYesterday, time)
            : local.ToString("g", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// A provider's text with its dates (written <c>yyyy-MM-dd</c> or <c>yyyy-MM-dd HH:mm</c>, culture-free, as the
    /// SDK asks) in the user's format: "Sales (2026-11-10 22:00)" → "Sales (10.11.2026 22:00)".
    /// </summary>
    public static string? LocalDates(string? text) => text is null || !text.Contains('-', StringComparison.Ordinal)
        ? text
        : IsoDate().Replace(text, static match =>
        {
            var hasTime = match.Groups["time"].Success;
            return DateTime.TryParseExact(match.Value, hasTime ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date.ToString(hasTime ? "g" : "d", CultureInfo.CurrentCulture)
                : match.Value;
        });

    private static string Format(string format, string value) => string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(format), value);

    [GeneratedRegex(@"(?<!\d)\d{4}-\d{2}-\d{2}(?<time> \d{2}:\d{2})?(?![\d:]|\s\d)", RegexOptions.CultureInvariant)]
    private static partial Regex IsoDate();
}
