using System.Text;
using JetQueries.Sdk;

namespace JetQueries.Presentation.ViewModels;

/// <summary>
/// After a table or view is chosen from the completion list in a FROM or JOIN, the editor adds an alias made of
/// the name's word initials (<c>SalesOrderHeader soh</c>, <c>order_items oi</c>), unique in the statement, and,
/// in a query, the provider's no-lock hint (<c>WITH (NOLOCK)</c> on SQL Server). Targets of INSERT, UPDATE and
/// DELETE get neither: there an alias is a syntax error and the hint is refused.
/// </summary>
public static class TableSnippet
{
    // Words that cannot be an alias: they would read as the next clause or an operator.
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "AS", "AT", "BY", "DO", "GO", "IF", "IN", "IS", "OF", "ON", "OR", "TO", "ADD", "ALL", "AND", "ANY", "ASC", "END",
        "FOR", "KEY", "NOT", "SET", "TOP", "USE", "DESC", "FROM", "FULL", "INTO", "JOIN", "LEFT", "NULL", "OPEN",
        "OVER", "PLAN", "ROWS", "THEN", "WHEN", "WITH", "CASE", "CROSS", "INNER", "OUTER", "RIGHT", "WHERE", "GROUP",
        "ORDER", "UNION", "APPLY", "LIMIT", "TABLE", "USER", "VIEW", "LEVEL", "ROWID", "ROWNUM", "PIVOT", "SELECT",
    };

    // Statement keywords: the nearest one before the table says whether the table is read by a query.
    private static readonly HashSet<string> StatementWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE",
    };

    // Clause keywords that end a FROM list when looking back from a comma.
    private static readonly HashSet<string> ClauseWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "SET", "VALUES", "INTO", "GROUP", "ORDER", "HAVING", "JOIN", "ON", "USING", "UPDATE", "DELETE",
    };

    /// <summary>
    /// What to insert after a table or view just put in at <paramref name="start"/>..<paramref name="end"/>, and
    /// where the caret goes (at its end); null when nothing is added.
    /// </summary>
    /// <param name="text">The editor's text, the table already in it.</param>
    /// <param name="start">Where the table's name (or its schema) starts.</param>
    /// <param name="end">Where it ends (the caret).</param>
    /// <param name="item">The completion that was chosen.</param>
    /// <param name="alias">Whether to add an alias.</param>
    /// <param name="noLockHint">The hint to add in a query (<c>WITH (NOLOCK)</c>); null for none.</param>
    public static (string Text, int Caret)? After(string text, int start, int end, CompletionItem item, bool alias, string? noLockHint)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(item);
        if (item.Kind is not (CompletionItemKind.Table or CompletionItemKind.View) || (!alias && noLockHint is null))
        {
            return null;
        }

        // Only at the end of what is written: "Orders o" or "Orders WITH (…)" already have theirs.
        var rest = end;
        while (rest < text.Length && text[rest] is ' ' or '\t')
        {
            rest++;
        }

        if (rest < text.Length && text[rest] is not ('\r' or '\n' or ')' or ';'))
        {
            return null;
        }

        if (Source(text, start) is not { } inQuery)
        {
            return null;
        }

        var suffix = new StringBuilder();
        if (alias)
        {
            suffix.Append(' ').Append(AliasFor(item.Label, NamesInStatement(text, start, end)));
        }

        if (inQuery && !string.IsNullOrWhiteSpace(noLockHint))
        {
            suffix.Append(' ').Append(noLockHint);
        }

        return suffix.Length == 0 ? null : (suffix.ToString(), suffix.Length);
    }

    /// <summary>
    /// An alias of <paramref name="name"/>'s word initials, in lower case: <c>SalesOrderHeader</c> → <c>soh</c>,
    /// <c>ORDER_ITEMS</c> → <c>oi</c>, <c>Customers</c> → <c>c</c>; a number is added when it is taken
    /// (<c>c1</c>), and a reserved word gets the next letter of the name (<c>Order_Number</c> → <c>orn</c>, not
    /// <c>on</c>).
    /// </summary>
    /// <param name="name">The table's name, without schema or quotes.</param>
    /// <param name="taken">Names already used in the statement (compared without case).</param>
    public static string AliasFor(string name, IReadOnlySet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(taken);
        var clean = name.Trim('[', ']', '"', '`');
        var words = Words(clean);
        var alias = string.Concat(words.Select(static w => char.ToLowerInvariant(w[0])));
        if (alias.Length == 0)
        {
            alias = "t";
        }

        // A reserved word: lengthen with the first word's next letters ("on" → "orn").
        if (Reserved.Contains(alias) && words.Count > 0)
        {
            var first = words[0].ToLowerInvariant();
            for (var n = 2; n <= first.Length && Reserved.Contains(alias); n++)
            {
                alias = first[..n] + string.Concat(words.Skip(1).Select(static w => char.ToLowerInvariant(w[0])));
            }

            if (Reserved.Contains(alias))
            {
                alias += "1";
            }
        }

        if (!taken.Contains(alias))
        {
            return alias;
        }

        for (var i = 1; ; i++)
        {
            var numbered = alias + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!taken.Contains(numbered))
            {
                return numbered;
            }
        }
    }

    // The words of a name: split at _, -, spaces, digits and case changes (OrderItems, XMLData → XML, Data).
    private static List<string> Words(string name)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (!char.IsLetter(c))
            {
                Flush();
                continue;
            }

            var previous = i > 0 ? name[i - 1] : '\0';
            var next = i + 1 < name.Length ? name[i + 1] : '\0';
            var startsWord = char.IsUpper(c) && current.Length > 0 &&
                             (char.IsLower(previous) || (char.IsUpper(previous) && char.IsLower(next)));
            if (startsWord)
            {
                Flush();
            }

            current.Append(c);
        }

        Flush();
        return words;

        void Flush()
        {
            if (current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
        }
    }

    // Whether the table at start is a source of FROM or JOIN: null when not; true when the statement is a query
    // (SELECT, or the SELECT of an INSERT … SELECT), false in UPDATE … FROM or DELETE … FROM.
    private static bool? Source(string text, int start)
    {
        var words = ValueSnippet.Words(text[..start]);
        var i = words.Count - 1;

        // dbo.Orders, Sales.dbo.Orders: the qualifier is part of the table.
        while (i >= 1 && words[i].Text == "." && words[i - 1].IsName)
        {
            i -= 2;
        }

        if (i < 0)
        {
            return null;
        }

        var previous = words[i];
        bool isSource;
        if (previous.IsWord && previous.Text.Equals("JOIN", StringComparison.OrdinalIgnoreCase))
        {
            isSource = true;
        }
        else if (previous.IsWord && previous.Text.Equals("FROM", StringComparison.OrdinalIgnoreCase))
        {
            // DELETE FROM t: the target, not a source.
            isSource = !(i > 0 && words[i - 1].IsWord && words[i - 1].Text.Equals("DELETE", StringComparison.OrdinalIgnoreCase));
        }
        else if (previous.Text == ",")
        {
            // "FROM a, b": the nearest clause keyword at the same depth is FROM.
            isSource = false;
            for (var j = i - 1; j >= 0; j--)
            {
                if (words[j].IsWord && words[j].Depth == previous.Depth && ClauseWords.Contains(words[j].Text))
                {
                    isSource = words[j].Text.Equals("FROM", StringComparison.OrdinalIgnoreCase) || words[j].Text.Equals("JOIN", StringComparison.OrdinalIgnoreCase);
                    break;
                }

                if (words[j].Depth < previous.Depth || words[j].Text == ";")
                {
                    break;
                }
            }
        }
        else
        {
            return null;
        }

        if (!isSource)
        {
            return null;
        }

        // The statement the table belongs to: the nearest statement keyword at this depth or above.
        var depth = previous.Depth;
        for (var j = i; j >= 0; j--)
        {
            if (words[j].Text == ";")
            {
                break;
            }

            if (words[j].IsWord && words[j].Depth <= depth && StatementWords.Contains(words[j].Text))
            {
                return words[j].Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase);
            }

            depth = Math.Min(depth, words[j].Depth);
        }

        return false;
    }

    // Every name in the statement around the table (to ";" or a blank line on each side), so that the alias is
    // new in it.
    private static HashSet<string> NamesInStatement(string text, int start, int end)
    {
        var from = Math.Max(text.LastIndexOf(';', Math.Max(0, start - 1)) + 1, BlankLineBefore(text, start));
        var to = text.IndexOf(';', end);
        var blank = BlankLineAfter(text, end);
        to = to < 0 ? blank : Math.Min(to, blank);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var word in ValueSnippet.Words(text[from..start] + " " + text[end..to]))
        {
            if (word.IsName)
            {
                names.Add(word.Text.Trim('[', ']', '"', '`'));
            }
        }

        return names;
    }

    private static int BlankLineBefore(string text, int index)
    {
        for (var i = Math.Min(index, text.Length) - 1; i > 0; i--)
        {
            if (text[i] == '\n' && IsBlankLineEnd(text, i))
            {
                return i + 1;
            }
        }

        return 0;
    }

    private static int BlankLineAfter(string text, int index)
    {
        for (var i = index; i < text.Length; i++)
        {
            if (text[i] == '\n' && IsBlankLineEnd(text, i))
            {
                return i;
            }
        }

        return text.Length;
    }

    // A '\n' that ends a line with nothing but white space on it, following another line.
    private static bool IsBlankLineEnd(string text, int newLine)
    {
        var i = newLine - 1;
        while (i >= 0 && text[i] is ' ' or '\t' or '\r')
        {
            i--;
        }

        return i >= 0 && text[i] == '\n';
    }
}
