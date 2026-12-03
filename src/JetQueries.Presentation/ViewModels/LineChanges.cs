namespace JetQueries.Presentation.ViewModels;

/// <summary>How a line of the editor stands against the saved and the opened text (the change bar in the gutter).</summary>
public enum LineChange : byte
{
    /// <summary>As opened.</summary>
    None,

    /// <summary>Changed since opened, and saved (green in SSMS).</summary>
    Saved,

    /// <summary>Changed since the last save (yellow in SSMS).</summary>
    Unsaved,
}

/// <summary>
/// Which lines of a text changed since it was saved and since it was opened, by comparing lines (as SSMS's change
/// bar shows them). Lines alike at the start and the end are skipped; the rest is matched by its longest common
/// run of lines, unless it is too large to compare quickly, when all of it counts as changed.
/// </summary>
public static class LineChanges
{
    /// <summary>The most cells (lines × lines) of the middle part compared line by line.</summary>
    public const int MaxCells = 1_000_000;

    /// <summary>The state of each line of <paramref name="current"/>.</summary>
    /// <param name="original">The text as opened; null or empty for a new query.</param>
    /// <param name="saved">The text as last saved.</param>
    /// <param name="current">The text now.</param>
    public static LineChange[] Compute(string? original, string saved, string current)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(current);
        var now = Lines(current);
        var result = new LineChange[now.Length];
        var unsaved = Unmatched(Lines(saved), now);
        var changed = ReferenceEquals(original, saved) || original == saved ? unsaved : Unmatched(Lines(original ?? string.Empty), now);
        for (var i = 0; i < now.Length; i++)
        {
            result[i] = unsaved[i] ? LineChange.Unsaved : changed[i] ? LineChange.Saved : LineChange.None;
        }

        return result;
    }

    private static string[] Lines(string text) => text.Length == 0 ? [] : text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    // For each line of "after": true when it is not part of the longest common run of lines with "before".
    private static bool[] Unmatched(string[] before, string[] after)
    {
        var unmatched = new bool[after.Length];
        var start = 0;
        while (start < before.Length && start < after.Length && before[start] == after[start])
        {
            start++;
        }

        var endBefore = before.Length;
        var endAfter = after.Length;
        while (endBefore > start && endAfter > start && before[endBefore - 1] == after[endAfter - 1])
        {
            endBefore--;
            endAfter--;
        }

        var n = endBefore - start;
        var m = endAfter - start;
        if (m == 0)
        {
            return unmatched;
        }

        if (n == 0 || (long)n * m > MaxCells)
        {
            Array.Fill(unmatched, true, start, m);
            return unmatched;
        }

        // Longest common subsequence of the middle lines, then walk it to find the lines of "after" outside it.
        var lengths = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                lengths[i, j] = before[start + i] == after[start + j]
                    ? lengths[i + 1, j + 1] + 1
                    : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            }
        }

        int x = 0, y = 0;
        while (y < m)
        {
            if (x < n && before[start + x] == after[start + y])
            {
                x++;
                y++;
            }
            else if (x < n && lengths[x + 1, y] >= lengths[x, y + 1])
            {
                x++;
            }
            else
            {
                unmatched[start + y] = true;
                y++;
            }
        }

        return unmatched;
    }
}
