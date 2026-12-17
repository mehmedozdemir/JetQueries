using System.Globalization;

namespace JetQueries.Providers.Metadata;

/// <summary>Values as SQL literals, with the parts that differ between dialects given by the provider.</summary>
internal static class SqlLiterals
{
    /// <summary>The literal of <paramref name="value"/>.</summary>
    /// <param name="value">A value as a reader returns it.</param>
    /// <param name="text">Quoted text, quotes doubled: <c>'…'</c> or <c>N'…'</c>.</param>
    /// <param name="moment">A date and time, a date with its offset, a date alone (as invariant text) as a literal.</param>
    /// <param name="flag">true / false.</param>
    /// <param name="bytes">Binary.</param>
    public static string Write(object? value, Func<string, string> text, Func<string, string> moment, Func<bool, string> flag, Func<byte[], string> bytes) => value switch
    {
        null or DBNull => "NULL",
        string s => text(s),
        bool b => flag(b),
        byte[] b => bytes(b),
        sbyte or byte or short or ushort or int or uint or long or ulong or decimal => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        double d when double.IsFinite(d) => d.ToString("R", CultureInfo.InvariantCulture),
        float f when float.IsFinite(f) => f.ToString("R", CultureInfo.InvariantCulture),
        DateTime d => moment(Moment(d)),
        DateTimeOffset d => moment(Moment(d.DateTime) + d.ToString("zzz", CultureInfo.InvariantCulture)),
        DateOnly d => moment(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        TimeSpan t => text(t.ToString(t.Ticks % TimeSpan.TicksPerSecond == 0 ? @"hh\:mm\:ss" : @"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture)),
        TimeOnly t => text(t.ToString(t.Ticks % TimeSpan.TicksPerSecond == 0 ? "HH:mm:ss" : "HH:mm:ss.fffffff", CultureInfo.InvariantCulture)),
        Guid g => text(g.ToString()),
        IFormattable f => text(f.ToString(null, CultureInfo.InvariantCulture)),
        _ => text(value.ToString() ?? string.Empty),
    };

    /// <summary><c>'…'</c> with the quotes doubled.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>Binary as <c>0x…</c>.</summary>
    public static string Hex(byte[] value) => "0x" + Convert.ToHexString(value);

    // ISO 8601 with a T, read the same whatever the session's date format; milliseconds only when there are some, and
    // all seven digits only when the value needs them.
    private static string Moment(DateTime value)
    {
        var fraction = value.Ticks % TimeSpan.TicksPerSecond;
        var format = fraction == 0 ? "yyyy-MM-ddTHH:mm:ss"
            : fraction % TimeSpan.TicksPerMillisecond == 0 ? "yyyy-MM-ddTHH:mm:ss.fff"
            : "yyyy-MM-ddTHH:mm:ss.fffffff";
        return value.ToString(format, CultureInfo.InvariantCulture);
    }
}
