using JetQueries.Sdk;

namespace JetQueries.Providers.Language;

/// <summary>A token of a whole document.</summary>
internal readonly record struct LanguageToken(SqlTokenKind Kind, int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// What the shared completion and navigation engine needs to know about one SQL dialect. This file is compiled
/// into each provider that uses it (providers may reference nothing but the SDK, and this is not SDK material).
/// </summary>
internal abstract class SqlDialect
{
    /// <summary>All tokens of the text, comments included, white space not.</summary>
    public abstract List<LanguageToken> Tokenize(string text);

    public abstract IReadOnlyCollection<string> Keywords { get; }

    public abstract IReadOnlyCollection<string> Functions { get; }

    /// <summary>Signatures and parameter values of the built-in functions; null when the dialect has none.</summary>
    public virtual FunctionCatalog? Catalog => null;

    /// <summary>Keywords after which a procedure name is expected (T-SQL's EXEC).</summary>
    public virtual IReadOnlyCollection<string> ProcedureCallKeywords => [];

    /// <summary>The kinds of schema objects a name in the text may refer to.</summary>
    public virtual DatabaseObjectKinds ResolvableKinds =>
        DatabaseObjectKinds.Table | DatabaseObjectKinds.View | DatabaseObjectKinds.Procedure | DatabaseObjectKinds.Function;

    /// <summary>Kinds of objects that have routines as members, reached with "name." (Oracle packages).</summary>
    public virtual DatabaseObjectKinds MemberContainers => DatabaseObjectKinds.None;

    /// <summary>Whether "x." may also mean a database (SQL Server's database.schema.object).</summary>
    public virtual bool QualifierMayBeDatabase => false;

    /// <summary>The name a token stands for: quotes removed, and the dialect's case rule applied.</summary>
    public abstract string NameOf(string tokenText);

    /// <summary>The name as it must be written in SQL: quoted only when it has to be.</summary>
    public abstract string QuoteIfNeeded(string name);

    /// <summary>Whether a keyword token separates batches on the client (T-SQL's GO).</summary>
    public virtual bool IsBatchSeparator(ReadOnlySpan<char> keyword) => false;

    /// <summary>The object to list the members of a schema from; a null schema means the default one.</summary>
    public abstract DatabaseObject? SchemaParent(SqlDocument document, string? database, string? schema);

    /// <summary>The full name a dotted name of one to three parts refers to.</summary>
    public abstract DatabaseObjectName ToName(SqlDocument document, IReadOnlyList<string> parts);

    /// <summary>Names declared in the text itself that are visible at an offset (PL/SQL variables and parameters).</summary>
    public virtual IEnumerable<(string Name, string? Detail)> LocalSymbols(string text, int offset) => [];

    /// <summary>
    /// How the next value of a sequence is written where a value is expected (Oracle's <c>SEQ.NEXTVAL</c>,
    /// PostgreSQL's <c>nextval('seq')</c>), given its name as written in SQL; null when the dialect does not offer
    /// sequences among values.
    /// </summary>
    public virtual string? SequenceValue(string name) => null;

    /// <summary>What may follow a sequence's name and a dot (Oracle's NEXTVAL and CURRVAL).</summary>
    public virtual IReadOnlyList<(string Name, string Detail)> SequenceMembers => [];
}

/// <summary>
/// Completion and "go to definition" for SQL dialects. It looks at the tokens around the caret to decide what
/// is wanted — a table, a column of a table in scope, a member after "alias." — and asks the metadata it is
/// given for the names. It never parses: half-typed statements are the normal case, and tokens always exist.
/// </summary>
internal static class SqlCompletionEngine
{
    private const int MaxItems = 400;

    private static readonly string[] KeySuffixes = ["ID", "_ID"];

    private static readonly DatabaseObjectKinds TableKinds = DatabaseObjectKinds.Table | DatabaseObjectKinds.View;

    private static readonly HashSet<string> StatementOwners = new(StringComparer.OrdinalIgnoreCase) { "SELECT", "UPDATE", "DELETE", "INSERT", "MERGE" };

    // After these a table name is expected.
    private static readonly HashSet<string> TableIntroducers = new(StringComparer.OrdinalIgnoreCase) { "FROM", "JOIN", "INTO", "UPDATE", "TABLE", "APPLY" };

    // After these (or an operator, a comma, an opening parenthesis) an expression is expected.
    private static readonly HashSet<string> ExpressionIntroducers = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "WHERE", "ON", "AND", "OR", "NOT", "SET", "BY", "HAVING", "WHEN", "THEN", "ELSE", "CASE", "DISTINCT", "TOP", "IN",
        "LIKE", "BETWEEN", "IS", "RETURN", "IF", "WHILE", "VALUES", "EXISTS", "ELSIF", "LOOP", "BEGIN",
    };

    // Clause keywords that end a FROM list.
    private static readonly HashSet<string> ClauseEnds = new(StringComparer.OrdinalIgnoreCase)
    {
        "WHERE", "GROUP", "ORDER", "HAVING", "UNION", "EXCEPT", "INTERSECT", "MINUS", "SET", "VALUES", "OPTION", "ON", "WHEN", "OUTPUT",
        "CONNECT", "START", "FETCH", "OFFSET", "FOR",
    };

    public static async Task<IReadOnlyList<CompletionItem>> CompleteAsync(SqlDialect dialect, SqlDocument document, int offset, CancellationToken cancellationToken)
    {
        var text = document.Text;
        offset = Math.Clamp(offset, 0, text.Length);
        var all = dialect.Tokenize(text);

        // On a parameter that takes a fixed set of values (a datepart, a format): those values, also inside a string.
        var inComment = all.Any(t => t.Kind == SqlTokenKind.Comment && t.Start < offset && offset < t.End);
        if (!inComment && SqlCallHelp.ValueCompletions(dialect, text, all, offset) is { Count: > 0 } values)
        {
            return values;
        }

        // Nothing else is offered inside a comment or a string.
        foreach (var token in all)
        {
            if (token.Kind is not (SqlTokenKind.Comment or SqlTokenKind.StringLiteral) || token.Start >= offset || offset > token.End)
            {
                continue;
            }

            // Right after a closed string or a closed block comment the caret is outside it again.
            var closed = token.Kind == SqlTokenKind.StringLiteral
                ? token.Length > 1 && text[token.End - 1] is '\'' or '$'
                : token.Length >= 4 && text.AsSpan(token.Start, 2) is "/*" && text.AsSpan(token.End - 2, 2) is "*/";
            if (offset < token.End || !closed)
            {
                return [];
            }
        }

        var tokens = all.Where(static t => t.Kind != SqlTokenKind.Comment).ToList();

        // The word being typed, if the caret is at the end of (or inside) a name.
        var prefixStart = offset;
        var replaceStart = offset;
        var before = tokens.FindLastIndex(t => t.Start < offset);
        if (before >= 0 && tokens[before].End >= offset && IsWordKind(tokens[before].Kind))
        {
            replaceStart = tokens[before].Start;
            prefixStart = text[replaceStart] is '[' or '"' or '`' ? replaceStart + 1 : replaceStart;
            before--;
        }

        var prefix = text[prefixStart..offset];
        var replace = new TextSpan(replaceStart, offset - replaceStart);
        var context = new Context(dialect, text, tokens, document, replace, prefix, cancellationToken);

        // "qualifier." — members of an alias, a table, a schema, a package or a database.
        if (before >= 0 && context.Is(before, "."))
        {
            var parts = new List<string>();
            var i = before - 1;
            while (i >= 0 && IsWordKind(tokens[i].Kind))
            {
                parts.Insert(0, context.Name(i));
                if (i - 1 >= 0 && context.Is(i - 1, "."))
                {
                    i -= 2;
                }
                else
                {
                    break;
                }
            }

            return parts.Count == 0 ? [] : await MembersAsync(context, parts, before).ConfigureAwait(false);
        }

        var previous = before >= 0 ? context.Text(before) : string.Empty;
        var previousKind = before >= 0 ? tokens[before].Kind : SqlTokenKind.Punctuation;
        var scope = Scope.Find(context, before);

        // "SELECT … INTO" (PL/SQL, and T-SQL's SELECT INTO) is followed by variables or a new name, not by
        // an existing table; only INSERT INTO and MERGE INTO are.
        var intoOfSelect = context.IsWord(before, "INTO") && !OwnerIs(context, before, "INSERT", "MERGE");
        var expectsTable = (previousKind == SqlTokenKind.Keyword && TableIntroducers.Contains(previous) && !intoOfSelect) ||
                           (previous == "," && scope.InFromList(before)) ||
                           (context.IsWord(before, "FROM") && before > 0 && context.IsWord(before - 1, "DELETE"));
        if (expectsTable)
        {
            return await ObjectsAsync(context, null, null, TableKinds).ConfigureAwait(false);
        }

        if (previousKind == SqlTokenKind.Keyword && dialect.ProcedureCallKeywords.Contains(previous, StringComparer.OrdinalIgnoreCase))
        {
            return await ObjectsAsync(context, null, null, DatabaseObjectKinds.Procedure).ConfigureAwait(false);
        }

        var expectsExpression = before >= 0 &&
                                (intoOfSelect || previousKind == SqlTokenKind.Operator || previous is "," or "(" ||
                                 (previousKind == SqlTokenKind.Keyword && ExpressionIntroducers.Contains(previous)));

        var items = new List<CompletionItem>();

        // Right after a join's ON (or an AND of it): the conditions that link the joined table to the ones before it.
        var joins = expectsExpression ? await JoinConditionsAsync(context, scope, before).ConfigureAwait(false) : [];
        if (expectsExpression)
        {
            foreach (var (name, detail) in dialect.LocalSymbols(text, offset))
            {
                context.Add(items, name, CompletionItemKind.Variable, detail);
            }

            if (scope.Tables.Count > 0 && document.Metadata is { } metadata)
            {
                foreach (var table in scope.Tables)
                {
                    var columns = await metadata.GetColumnsAsync(dialect.ToName(document, table.Parts), cancellationToken).ConfigureAwait(false);
                    foreach (var column in columns)
                    {
                        context.Add(items, column.Name, CompletionItemKind.Column, $"{column.DataType} · {table.Alias ?? table.Parts[^1]}");
                    }
                }

                foreach (var table in scope.Tables)
                {
                    context.Add(items, table.Alias ?? table.Parts[^1], CompletionItemKind.Alias, string.Join('.', table.Parts));
                }
            }
        }

        // Sequences of the default schema, written as their next value, once something has been typed.
        if (expectsExpression && prefix.Length > 0 && dialect.SequenceValue("s") is not null)
        {
            foreach (var sequence in await ObjectsAsync(context, null, null, DatabaseObjectKinds.Sequence).ConfigureAwait(false))
            {
                items.Add(sequence with { InsertText = dialect.SequenceValue(sequence.InsertText ?? sequence.Label) });
            }
        }

        // Keywords and functions only once something has been typed: an empty list is better than 300 keywords.
        if (prefix.Length > 0)
        {
            var described = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (expectsExpression)
            {
                // Built-ins of the catalog come with their signature and what they do, and are inserted with
                // their parentheses (the caret between them, signature help open).
                var catalog = dialect.Catalog;
                foreach (var function in dialect.Functions.Concat(catalog?.Names ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!function.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var overloads = catalog?.Find(function) ?? [];
                    if (overloads.Count == 0)
                    {
                        context.Add(items, function, CompletionItemKind.Function, null, quote: false);
                        continue;
                    }

                    // A niladic built-in (SYSDATE, CURRENT_TIMESTAMP) is written without brackets.
                    var first = overloads[0];
                    var takesArguments = overloads.Any(static o => o.Parameters.Count > 0 || o.IsVariadic);
                    described.Add(first.Name);
                    items.Add(new CompletionItem(first.Name, CompletionItemKind.Function, replace)
                    {
                        InsertText = first.IsNiladic ? first.Name : first.Name + "()",
                        OpensCall = takesArguments,
                        Detail = first.ShortSignature + (overloads.Count > 1 ? $" +{overloads.Count - 1}" : string.Empty),
                        Documentation = string.Join(
                            "\n",
                            new[] { first.Documentation.Text, first.ReturnType is { } returns ? "→ " + returns : null }.Where(static t => t is not null)),
                    });
                }
            }

            foreach (var keyword in dialect.Keywords)
            {
                // CURRENT_DATE and the like are keywords too; the described function is enough.
                if (!described.Contains(keyword))
                {
                    context.Add(items, keyword, CompletionItemKind.Keyword, null, quote: false);
                }
            }
        }

        return joins.Count == 0 ? Sorted(items) : [.. joins, .. Sorted(items).Take(MaxItems - joins.Count)];
    }

    /// <summary>
    /// After "JOIN t x ON" (or an AND of that ON): "x.col = y.col" for each likely link between the joined table and
    /// each table before it, best first. Without foreign keys in the metadata, a link is a column of the same name
    /// and kind of value in both (not a plain "Id", a date or a flag), or a column named after the other table
    /// ("CardId", "Card_ID") matching that table's single-column primary key. Pairs already written are left out.
    /// </summary>
    private static async Task<List<CompletionItem>> JoinConditionsAsync(Context context, Scope scope, int before)
    {
        const int MaxJoins = 30;
        var result = new List<CompletionItem>();
        if (context.Document.Metadata is not { } metadata || before < 0 || JoinOf(context, before) is not { } join)
        {
            return result;
        }

        var joinedAt = scope.Tables.FindIndex(t => t.Alias == join.Table.Alias && t.Parts.SequenceEqual(join.Table.Parts));
        if (joinedAt <= 0)
        {
            return result;
        }

        var dialect = context.Dialect;
        var joined = scope.Tables[joinedAt];
        var joinedColumns = await metadata.GetColumnsAsync(dialect.ToName(context.Document, joined.Parts), context.CancellationToken).ConfigureAwait(false);
        if (joinedColumns.Count == 0)
        {
            return result;
        }

        // Foreign keys the database declares, when the metadata reads them; a failure leaves the guesses below.
        IReadOnlyList<ForeignKeyInfo> foreignKeys = [];
        var joinedName = dialect.ToName(context.Document, joined.Parts);
        if (metadata is IForeignKeyMetadataProvider foreign)
        {
            try
            {
                foreignKeys = await foreign.GetForeignKeysAsync(joinedName, context.CancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                foreignKeys = [];
            }
        }

        var candidates = new List<(int Rank, int Distance, int Ordinal, string Label, string Detail)>();
        for (var t = joinedAt - 1; t >= 0; t--)
        {
            var other = scope.Tables[t];
            var otherName = dialect.ToName(context.Document, other.Parts);
            foreach (var key in foreignKeys)
            {
                // The joined table holds the key and the other is referred to, or the other way round (both in a self-join).
                if (SameTable(key.Table, joinedName) && SameTable(key.ReferencedTable, otherName))
                {
                    AddKey(key.Columns, key.ReferencedColumns, key.Name);
                }

                if (SameTable(key.ReferencedTable, joinedName) && SameTable(key.Table, otherName))
                {
                    AddKey(key.ReferencedColumns, key.Columns, key.Name);
                }
            }

            void AddKey(IReadOnlyList<string> mine, IReadOnlyList<string> theirs, string name)
            {
                var lefts = mine.Select(c => Qualified(dialect, joined, c)).ToList();
                if (lefts.Count == 0 || lefts.Count != theirs.Count || lefts.TrueForAll(join.Written.Contains))
                {
                    return;
                }

                var label = string.Join(" AND ", lefts.Select((left, i) => left + " = " + Qualified(dialect, other, theirs[i])));
                candidates.Add((-1, joinedAt - t, joinedColumns.FirstOrDefault(c => c.Name.Equals(mine[0], StringComparison.OrdinalIgnoreCase))?.Ordinal ?? 0, label, "FK " + name));
            }

            var otherColumns = await metadata.GetColumnsAsync(dialect.ToName(context.Document, other.Parts), context.CancellationToken).ConfigureAwait(false);
            var detail = joined.Parts[^1] + " ↔ " + other.Parts[^1];
            foreach (var (mine, theirs, rank) in Links(joined.Parts[^1], joinedColumns, other.Parts[^1], otherColumns))
            {
                var left = Qualified(dialect, joined, mine.Name);
                var right = Qualified(dialect, other, theirs.Name);
                if (!join.Written.Contains(left) && !join.Written.Contains(right))
                {
                    candidates.Add((rank, joinedAt - t, mine.Ordinal, left + " = " + right, detail));
                }
            }
        }

        // A declared key and the same columns guessed by name: the key is kept.
        var ordered = candidates.OrderBy(static c => c.Rank).ThenBy(static c => c.Distance).ThenBy(static c => c.Ordinal)
            .DistinctBy(static c => c.Label, StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in ordered.Take(MaxJoins))
        {
            context.Add(result, candidate.Label, CompletionItemKind.Snippet, candidate.Detail, quote: false);
        }

        return result;
    }

    // Names compared without case; a schema missing on either side (the default one) is not compared.
    private static bool SameTable(DatabaseObjectName a, DatabaseObjectName b) =>
        string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) &&
        (a.Schema is null || b.Schema is null || string.Equals(a.Schema, b.Schema, StringComparison.OrdinalIgnoreCase));

    private static string Qualified(SqlDialect dialect, TableReference table, string column) =>
        (table.Alias is { } alias ? dialect.QuoteIfNeeded(alias) : dialect.QuoteIfNeeded(table.Parts[^1])) + "." + dialect.QuoteIfNeeded(column);

    /// <summary>The likely links between two tables' columns: rank 0 for keys, 1 for other columns of the same name.</summary>
    private static IEnumerable<(ColumnInfo Mine, ColumnInfo Theirs, int Rank)> Links(
        string myTable, IReadOnlyList<ColumnInfo> mine, string theirTable, IReadOnlyList<ColumnInfo> theirs)
    {
        var seen = new HashSet<(string, string)>();
        foreach (var column in mine)
        {
            var family = ValueFamily(column.DataType);
            if (family is null)
            {
                continue;
            }

            // "CardId" here, the single primary key of Card(s) there — and the other way round.
            if (SinglePrimaryKey(theirs) is { } theirKey && ValueFamily(theirKey.DataType) == family && NamedAfter(column.Name, theirTable) &&
                seen.Add((column.Name, theirKey.Name)))
            {
                yield return (column, theirKey, 0);
            }

            if (column.IsPrimaryKey && SinglePrimaryKey(mine) is not null)
            {
                foreach (var their in theirs)
                {
                    if (ValueFamily(their.DataType) == family && NamedAfter(their.Name, myTable) && seen.Add((column.Name, their.Name)))
                    {
                        yield return (column, their, 0);
                    }
                }
            }

            // The same name on both sides, the same kind of value; a bare "Id" is each table's own key.
            if (column.Name.Equals("ID", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var their in theirs)
            {
                if (their.Name.Equals(column.Name, StringComparison.OrdinalIgnoreCase) && ValueFamily(their.DataType) == family &&
                    seen.Add((column.Name, their.Name)))
                {
                    yield return (column, their, column.IsPrimaryKey || their.IsPrimaryKey ? 0 : 1);
                }
            }
        }
    }

    private static ColumnInfo? SinglePrimaryKey(IReadOnlyList<ColumnInfo> columns)
    {
        ColumnInfo? key = null;
        foreach (var column in columns)
        {
            if (column.IsPrimaryKey)
            {
                if (key is not null)
                {
                    return null;
                }

                key = column;
            }
        }

        return key;
    }

    // "CardId", "Card_ID", "CardsId" for the table Cards (or Card).
    private static bool NamedAfter(string column, string table)
    {
        string[] names = table.Length > 1 && table.EndsWith('s') ? [table, table[..^1]] : [table];
        foreach (var name in names)
        {
            foreach (var suffix in KeySuffixes)
            {
                if (column.Length == name.Length + suffix.Length &&
                    column.StartsWith(name, StringComparison.OrdinalIgnoreCase) &&
                    column.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The kind of value a type holds, for matching keys; null for types that do not link tables (dates, flags, large objects).</summary>
    private static string? ValueFamily(string dataType)
    {
        var type = dataType.Trim().ToUpperInvariant();
        var paren = type.IndexOf('(', StringComparison.Ordinal);
        var name = (paren < 0 ? type : type[..paren]).Trim();
        if (name is "TEXT" or "NTEXT" or "CLOB" or "NCLOB" or "XML" or "JSON" or "JSONB" or "IMAGE" or "BLOB" ||
            name.Contains("DATE", StringComparison.Ordinal) || name.Contains("TIME", StringComparison.Ordinal) ||
            name is "BIT" or "BOOL" or "BOOLEAN" or "INTERVAL" || name.Contains("BINARY", StringComparison.Ordinal) || name.Contains("RAW", StringComparison.Ordinal))
        {
            return null;
        }

        if (name.Contains("CHAR", StringComparison.Ordinal) || name is "STRING" or "CITEXT" or "SYSNAME" or "NAME")
        {
            return "text";
        }

        if (name.Contains("INT", StringComparison.Ordinal) || name is "NUMBER" or "NUMERIC" or "DECIMAL" or "DEC" or "MONEY" or "SMALLMONEY" or "REAL" or "FLOAT" or "DOUBLE PRECISION" ||
            name.StartsWith("SERIAL", StringComparison.Ordinal) || name.EndsWith("SERIAL", StringComparison.Ordinal))
        {
            return "number";
        }

        return name is "UNIQUEIDENTIFIER" or "UUID" ? "uuid" : name;
    }

    /// <summary>
    /// The join whose condition the caret is in, when the word before it is that join's ON or an AND of it: the
    /// joined table, and the "alias.column" names the condition already compares.
    /// </summary>
    private static (TableReference Table, HashSet<string> Written)? JoinOf(Context context, int before)
    {
        if (!(context.IsWord(before, "ON") || context.IsWord(before, "AND") || context.IsWord(before, "OR")))
        {
            return null;
        }

        // Back to ON over AND/OR and parentheses of the condition.
        var on = -1;
        var depth = 0;
        for (var i = before; i >= 0; i--)
        {
            var value = context.Text(i);
            if (value == ")")
            {
                depth++;
            }
            else if (value == "(")
            {
                if (depth == 0)
                {
                    continue;
                }

                depth--;
            }
            else if (depth == 0 && context.Tokens[i].Kind == SqlTokenKind.Keyword)
            {
                if (context.IsWord(i, "ON"))
                {
                    on = i;
                    break;
                }

                if (i != before && !(context.IsWord(i, "AND") || context.IsWord(i, "OR") || context.IsWord(i, "NOT") || context.IsWord(i, "IS") || context.IsWord(i, "NULL")))
                {
                    return null;
                }

                if (i == before && !(context.IsWord(i, "AND") || context.IsWord(i, "OR")))
                {
                    return null;
                }
            }
            else if (depth == 0 && value == ";")
            {
                return null;
            }
        }

        if (on < 0)
        {
            return null;
        }

        // The table after the nearest JOIN before ON, over table hints: "JOIN t x WITH (NOLOCK) ON".
        depth = 0;
        for (var i = on - 1; i >= 0; i--)
        {
            if (context.Is(i, ")"))
            {
                depth++;
                continue;
            }

            if (depth > 0)
            {
                if (context.Is(i, "("))
                {
                    depth--;
                }

                continue;
            }

            if (context.IsWord(i, "JOIN"))
            {
                if (Scope.ReadTable(context, i + 1, out _) is not { } table)
                {
                    return null;
                }

                var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var j = on + 1; j + 2 <= before; j++)
                {
                    if (IsWordKind(context.Tokens[j].Kind) && context.Is(j + 1, ".") && IsWordKind(context.Tokens[j + 2].Kind))
                    {
                        written.Add(context.Dialect.QuoteIfNeeded(context.Name(j)) + "." + context.Dialect.QuoteIfNeeded(context.Name(j + 2)));
                    }
                }

                return (table, written);
            }

            if (context.Text(i) is ";" or "(" || context.IsWord(i, "SELECT") || context.IsWord(i, "WHERE"))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads what completion asks first, through the document's metadata (the host's cache keeps it): the tables
    /// and views of the default schema, the objects names resolve against, and, when the metadata can read them
    /// at once, the columns of all of them under the names an unqualified table in a query is asked by.
    /// </summary>
    public static async Task<int> WarmUpAsync(SqlDialect dialect, SqlDocument document, CancellationToken cancellationToken)
    {
        if (document.Metadata is not { } metadata)
        {
            return 0;
        }

        var parent = dialect.SchemaParent(document, null, null);
        var count = 0;
        await foreach (var unused in metadata.GetObjectsAsync(parent, TableKinds, cancellationToken).ConfigureAwait(false))
        {
            count++;
        }

        if (dialect.ResolvableKinds != TableKinds)
        {
            await foreach (var unused in metadata.GetObjectsAsync(parent, dialect.ResolvableKinds, cancellationToken).ConfigureAwait(false))
            {
            }
        }

        if (count > 0 && metadata is IMetadataPreloader preloader)
        {
            await preloader.PreloadColumnsAsync(parent, name => dialect.ToName(document, [name.Name]), cancellationToken).ConfigureAwait(false);
        }

        return count;
    }

    /// <summary>
    /// What the name at <paramref name="offset"/> refers to: a table or view (by its name or through an alias,
    /// optionally with the column that was pointed at), a routine, or a member of a package.
    /// </summary>
    public static async Task<SqlDefinition?> FindDefinitionAsync(SqlDialect dialect, SqlDocument document, int offset, CancellationToken cancellationToken)
    {
        var metadata = document.Metadata;
        if (metadata is null)
        {
            return null;
        }

        var text = document.Text;
        var tokens = dialect.Tokenize(text).Where(static t => t.Kind != SqlTokenKind.Comment).ToList();
        var index = tokens.FindIndex(t => t.Kind == SqlTokenKind.Identifier && t.Start <= offset && offset <= t.End);
        if (index < 0)
        {
            return null;
        }

        var context = new Context(dialect, text, tokens, document, new TextSpan(offset, 0), string.Empty, cancellationToken);

        // The whole dotted name around the pointed-at part.
        var first = index;
        while (first - 2 >= 0 && context.Is(first - 1, ".") && tokens[first - 2].Kind == SqlTokenKind.Identifier)
        {
            first -= 2;
        }

        var last = index;
        while (last + 2 < tokens.Count && context.Is(last + 1, ".") && tokens[last + 2].Kind == SqlTokenKind.Identifier)
        {
            last += 2;
        }

        var parts = new List<string>();
        for (var i = first; i <= last; i += 2)
        {
            parts.Add(context.Name(i));
        }

        var pointed = (index - first) / 2;
        var scope = Scope.Find(context, index);

        // alias, alias.column, table.column
        var table = scope.Tables.FirstOrDefault(t => string.Equals(t.Alias, parts[0], StringComparison.OrdinalIgnoreCase)) ??
                    (parts.Count <= 2 ? scope.Tables.FirstOrDefault(t => t.Alias is null && t.Parts.Count == 1 && string.Equals(t.Parts[0], parts[0], StringComparison.OrdinalIgnoreCase)) : null);
        if (table is not null && parts.Count <= 2 && !(parts.Count == 1 && table.Alias is null))
        {
            var target = await ResolveAsync(context, dialect.ToName(document, table.Parts)).ConfigureAwait(false);
            return target is null ? null : new SqlDefinition(target, MemberName: parts.Count == 2 && pointed == 1 ? parts[1] : null);
        }

        // [database.][schema.]object — only when the object part itself was pointed at.
        if (pointed == parts.Count - 1 && parts.Count <= 3 &&
            await ResolveAsync(context, dialect.ToName(document, parts)).ConfigureAwait(false) is { } found)
        {
            return new SqlDefinition(found);
        }

        // [schema.]package.member — the package, with the member that was pointed at; or the package part itself.
        if (dialect.MemberContainers != DatabaseObjectKinds.None && parts.Count is 2 or 3)
        {
            var containerParts = pointed == parts.Count - 1 ? parts[..^1] : parts[..(pointed + 1)];
            if (await ResolveAsync(context, dialect.ToName(document, containerParts)).ConfigureAwait(false) is { } container &&
                (container.Kind & dialect.MemberContainers) != 0)
            {
                return new SqlDefinition(container, MemberName: pointed == parts.Count - 1 ? parts[^1] : null);
            }
        }

        // [schema.]sequence.NEXTVAL — the sequence, whichever part was pointed at.
        if (dialect.SequenceMembers.Count > 0 && parts.Count is 2 or 3 &&
            dialect.SequenceMembers.Any(m => string.Equals(m.Name, parts[^1], StringComparison.OrdinalIgnoreCase)) &&
            await ResolveAsync(context, dialect.ToName(document, parts[..^1])).ConfigureAwait(false) is { Kind: DatabaseObjectKinds.Sequence } sequence)
        {
            return new SqlDefinition(sequence);
        }

        // A bare column name: the table in scope that has it.
        if (parts.Count == 1)
        {
            foreach (var candidate in scope.Tables)
            {
                var name = dialect.ToName(document, candidate.Parts);
                var columns = await metadata.GetColumnsAsync(name, cancellationToken).ConfigureAwait(false);
                if (columns.Any(c => string.Equals(c.Name, parts[0], StringComparison.OrdinalIgnoreCase)) &&
                    await ResolveAsync(context, name).ConfigureAwait(false) is { } owner)
                {
                    return new SqlDefinition(owner, MemberName: parts[0]);
                }
            }
        }

        return null;
    }

    /// <summary>Whether the nearest statement keyword before a token is one of the given ones.</summary>
    private static bool OwnerIs(Context context, int index, params string[] keywords)
    {
        for (var i = index; i >= 0; i--)
        {
            if (context.Tokens[i].Kind == SqlTokenKind.Keyword && StatementOwners.Contains(context.Text(i)))
            {
                return keywords.Contains(context.Text(i), StringComparer.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private static bool IsWordKind(SqlTokenKind kind) =>
        kind is SqlTokenKind.Identifier or SqlTokenKind.Keyword or SqlTokenKind.Function or SqlTokenKind.DataType;

    /// <summary>Finds the object with this name in its schema, which also tells what kind of object it is.</summary>
    private static async Task<DatabaseObject?> ResolveAsync(Context context, DatabaseObjectName name)
    {
        if (context.Document.Metadata is not { } metadata)
        {
            return null;
        }

        var parent = context.Dialect.SchemaParent(context.Document, name.Database, name.Schema);
        await foreach (var item in metadata.GetObjectsAsync(parent, context.Dialect.ResolvableKinds, context.CancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(item.Name.Name, name.Name, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    private static async Task<IReadOnlyList<CompletionItem>> MembersAsync(Context context, List<string> parts, int dotIndex)
    {
        var metadata = context.Document.Metadata;
        var dialect = context.Dialect;
        if (metadata is null)
        {
            return [];
        }

        if (parts.Count == 1)
        {
            // An alias or a table of the statement: its columns.
            var scope = Scope.Find(context, dotIndex);
            var table = scope.Tables.FirstOrDefault(t => string.Equals(t.Alias, parts[0], StringComparison.OrdinalIgnoreCase)) ??
                        scope.Tables.FirstOrDefault(t => t.Alias is null && string.Equals(t.Parts[^1], parts[0], StringComparison.OrdinalIgnoreCase));
            if (table is not null)
            {
                var items = new List<CompletionItem>();
                foreach (var column in await metadata.GetColumnsAsync(dialect.ToName(context.Document, table.Parts), context.CancellationToken).ConfigureAwait(false))
                {
                    context.Add(items, column.Name, CompletionItemKind.Column, column.DataType + (column.IsPrimaryKey ? " · PK" : string.Empty));
                }

                // Columns keep their table order: that is how people know their tables. No columns means the
                // word was not a table after all ("FROM kart." reads "kart" as one): try the other meanings.
                if (items.Count > 0)
                {
                    return items;
                }
            }

            // A sequence: NEXTVAL, CURRVAL.
            if (await SequenceMembersAsync(context, parts).ConfigureAwait(false) is { Count: > 0 } values)
            {
                return values;
            }

            // A package of the default schema: its routines.
            if (await ContainerMembersAsync(context, [parts[0]]).ConfigureAwait(false) is { Count: > 0 } members)
            {
                return members;
            }

            // A schema: its objects.
            var inSchema = await ObjectsAsync(context, null, parts[0], dialect.ResolvableKinds).ConfigureAwait(false);
            if (inSchema.Count > 0 || !dialect.QualifierMayBeDatabase)
            {
                return inSchema;
            }

            // A database: its schemas.
            var schemas = new List<CompletionItem>();
            await foreach (var schema in metadata.GetObjectsAsync(
                               new DatabaseObject(new DatabaseObjectName(null, null, parts[0]), DatabaseObjectKinds.Database),
                               DatabaseObjectKinds.Schema,
                               context.CancellationToken).ConfigureAwait(false))
            {
                context.Add(schemas, schema.Name.Name, CompletionItemKind.Schema, null);
            }

            return Sorted(schemas);
        }

        if (parts.Count != 2)
        {
            return [];
        }

        // schema.sequence.
        if (await SequenceMembersAsync(context, parts).ConfigureAwait(false) is { Count: > 0 } sequenceValues)
        {
            return sequenceValues;
        }

        // schema.package. — or database.schema.
        if (await ContainerMembersAsync(context, parts).ConfigureAwait(false) is { Count: > 0 } routines)
        {
            return routines;
        }

        return dialect.QualifierMayBeDatabase
            ? await ObjectsAsync(context, parts[0], parts[1], dialect.ResolvableKinds).ConfigureAwait(false)
            : [];
    }

    /// <summary>NEXTVAL and CURRVAL when a dotted name refers to a sequence (Oracle); empty otherwise.</summary>
    private static async Task<IReadOnlyList<CompletionItem>> SequenceMembersAsync(Context context, IReadOnlyList<string> parts)
    {
        var dialect = context.Dialect;
        if (dialect.SequenceMembers.Count == 0 ||
            await ResolveAsync(context, dialect.ToName(context.Document, parts)).ConfigureAwait(false) is not { Kind: DatabaseObjectKinds.Sequence })
        {
            return [];
        }

        var items = new List<CompletionItem>();
        foreach (var (name, detail) in dialect.SequenceMembers)
        {
            context.Add(items, name, CompletionItemKind.Keyword, detail, quote: false);
        }

        return items;
    }

    /// <summary>The routines of the package a dotted name refers to; empty if it is not one.</summary>
    private static async Task<IReadOnlyList<CompletionItem>> ContainerMembersAsync(Context context, IReadOnlyList<string> parts)
    {
        var dialect = context.Dialect;
        if (dialect.MemberContainers == DatabaseObjectKinds.None ||
            await ResolveAsync(context, dialect.ToName(context.Document, parts)).ConfigureAwait(false) is not { } container ||
            (container.Kind & dialect.MemberContainers) == 0)
        {
            return [];
        }

        var items = new List<CompletionItem>();
        await foreach (var member in context.Document.Metadata!.GetObjectsAsync(
                           container, DatabaseObjectKinds.Procedure | DatabaseObjectKinds.Function, context.CancellationToken).ConfigureAwait(false))
        {
            context.Add(
                items,
                member.Name.Name,
                member.Kind == DatabaseObjectKinds.Function ? CompletionItemKind.Function : CompletionItemKind.Procedure,
                container.Name.Name);
        }

        return Sorted(items);
    }

    private static async Task<IReadOnlyList<CompletionItem>> ObjectsAsync(Context context, string? database, string? schema, DatabaseObjectKinds kinds)
    {
        var metadata = context.Document.Metadata;
        if (metadata is null)
        {
            return [];
        }

        var items = new List<CompletionItem>();
        var parent = context.Dialect.SchemaParent(context.Document, database, schema);
        var detail = parent?.Name.Name;
        await foreach (var item in metadata.GetObjectsAsync(parent, kinds, context.CancellationToken).ConfigureAwait(false))
        {
            var kind = item.Kind switch
            {
                DatabaseObjectKinds.View => CompletionItemKind.View,
                DatabaseObjectKinds.Procedure => CompletionItemKind.Procedure,
                DatabaseObjectKinds.Function => CompletionItemKind.Function,
                DatabaseObjectKinds.Package => CompletionItemKind.Package,
                DatabaseObjectKinds.Sequence => CompletionItemKind.Sequence,
                _ => CompletionItemKind.Table,
            };
            context.Add(items, item.Name.Name, kind, detail);
        }

        return Sorted(items);
    }

    private static IReadOnlyList<CompletionItem> Sorted(List<CompletionItem> items) =>
        [.. items
            .DistinctBy(static i => (i.Label.ToUpperInvariant(), i.Kind))
            .OrderBy(static i => i.Kind switch
            {
                CompletionItemKind.Variable => 0,
                CompletionItemKind.Column => 1,
                CompletionItemKind.Alias => 2,
                CompletionItemKind.Table or CompletionItemKind.View => 3,
                CompletionItemKind.Schema or CompletionItemKind.Database => 4,
                CompletionItemKind.Package or CompletionItemKind.Sequence => 5,
                CompletionItemKind.Procedure or CompletionItemKind.Function => 6,
                _ => 7,
            })
            .ThenBy(static i => i.Label, StringComparer.OrdinalIgnoreCase)
            .Take(MaxItems)];

    /// <summary>Everything a request carries around.</summary>
    private sealed class Context(
        SqlDialect dialect, string text, List<LanguageToken> tokens, SqlDocument document, TextSpan replace, string prefix, CancellationToken cancellationToken)
    {
        public SqlDialect Dialect { get; } = dialect;

        public List<LanguageToken> Tokens { get; } = tokens;

        public SqlDocument Document { get; } = document;

        public CancellationToken CancellationToken { get; } = cancellationToken;

        public string Text(int index) => text.Substring(Tokens[index].Start, Tokens[index].Length);

        public bool Is(int index, string value) => index >= 0 && index < Tokens.Count && text.AsSpan(Tokens[index].Start, Tokens[index].Length).SequenceEqual(value);

        public bool IsWord(int index, string keyword) =>
            index >= 0 && index < Tokens.Count && Tokens[index].Kind == SqlTokenKind.Keyword &&
            text.AsSpan(Tokens[index].Start, Tokens[index].Length).Equals(keyword, StringComparison.OrdinalIgnoreCase);

        public bool IsBatchSeparator(int index) =>
            index >= 0 && index < Tokens.Count && Tokens[index].Kind == SqlTokenKind.Keyword &&
            Dialect.IsBatchSeparator(text.AsSpan(Tokens[index].Start, Tokens[index].Length));

        /// <summary>The name a token stands for.</summary>
        public string Name(int index) => Dialect.NameOf(Text(index));

        public void Add(List<CompletionItem> items, string label, CompletionItemKind kind, string? detail, bool quote = true)
        {
            if (label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new CompletionItem(label, kind, replace) { InsertText = quote ? Dialect.QuoteIfNeeded(label) : label, Detail = detail });
            }
        }
    }

    /// <summary>A table named in the statement around the caret.</summary>
    private sealed record TableReference(IReadOnlyList<string> Parts, string? Alias);

    /// <summary>The statement (or subquery) the caret is in, and the tables it names — before and after the caret.</summary>
    private sealed class Scope
    {
        private readonly List<(int Start, int End)> _fromLists = [];

        public List<TableReference> Tables { get; } = [];

        public bool InFromList(int tokenIndex) => _fromLists.Exists(range => tokenIndex >= range.Start && tokenIndex <= range.End);

        public static Scope Find(Context context, int from)
        {
            var scope = new Scope();
            var tokens = context.Tokens;
            var index = from;

            // Innermost statement first, then the ones around it: a subquery may use the outer tables.
            for (var level = 0; level < 4 && index >= 0; level++)
            {
                var depth = 0;
                var owner = -1;
                for (var i = index; i >= 0; i--)
                {
                    var value = context.Text(i);
                    if (value == ")")
                    {
                        depth++;
                    }
                    else if (value == "(")
                    {
                        if (depth > 0)
                        {
                            depth--;
                        }
                    }
                    else if (depth == 0 && (value == ";" || context.IsBatchSeparator(i)))
                    {
                        break;
                    }
                    else if (depth == 0 && tokens[i].Kind == SqlTokenKind.Keyword && StatementOwners.Contains(value))
                    {
                        owner = i;
                        break;
                    }
                }

                if (owner < 0)
                {
                    break;
                }

                scope.Collect(context, owner);
                index = owner - 1;
            }

            return scope;
        }

        private void Collect(Context context, int owner)
        {
            var tokens = context.Tokens;
            var depth = 0;
            var fromStart = -1;
            for (var i = owner; i < tokens.Count; i++)
            {
                var value = context.Text(i);
                if (value == "(")
                {
                    depth++;
                    continue;
                }

                if (value == ")")
                {
                    if (depth == 0)
                    {
                        break;
                    }

                    depth--;
                    continue;
                }

                if (depth > 0)
                {
                    continue;
                }

                if (value == ";" || (i > owner && tokens[i].Kind == SqlTokenKind.Keyword &&
                                     (context.IsBatchSeparator(i) || (StatementOwners.Contains(value) && !context.IsWord(i - 1, "INSERT") && !IsInsertSelect(context, owner, i)))))
                {
                    break;
                }

                var isKeyword = tokens[i].Kind == SqlTokenKind.Keyword;
                if (isKeyword && ClauseEnds.Contains(value) && fromStart >= 0)
                {
                    _fromLists.Add((fromStart, i - 1));
                    fromStart = -1;
                }

                // "SELECT … INTO variable" in PL/SQL names variables, not a table; INSERT INTO does name one.
                var introduces = (isKeyword && TableIntroducers.Contains(value) &&
                                  !(value.Equals("INTO", StringComparison.OrdinalIgnoreCase) && !context.IsWord(owner, "INSERT") && !context.IsWord(owner, "MERGE"))) ||
                                 (value == "," && fromStart >= 0) ||
                                 (isKeyword && value.Equals("DELETE", StringComparison.OrdinalIgnoreCase) && !context.IsWord(i + 1, "FROM"));
                if (!introduces)
                {
                    continue;
                }

                if (isKeyword && value.Equals("FROM", StringComparison.OrdinalIgnoreCase))
                {
                    fromStart = i;
                }

                var reference = ReadTable(context, i + 1, out var next);
                if (reference is not null && !Tables.Exists(t => t.Alias == reference.Alias && t.Parts.SequenceEqual(reference.Parts)))
                {
                    Tables.Add(reference);
                }

                i = Math.Max(i, next - 1);
            }

            if (fromStart >= 0)
            {
                _fromLists.Add((fromStart, tokens.Count));
            }
        }

        // INSERT INTO t (…) SELECT … FROM s: the SELECT belongs to the INSERT.
        private static bool IsInsertSelect(Context context, int owner, int index) => context.IsWord(owner, "INSERT") && context.IsWord(index, "SELECT");

        /// <summary>Reads "name[.name…] [AS] [alias]" starting at <paramref name="index"/>.</summary>
        public static TableReference? ReadTable(Context context, int index, out int next)
        {
            var tokens = context.Tokens;
            var parts = new List<string>();
            var i = index;
            while (i < tokens.Count && tokens[i].Kind == SqlTokenKind.Identifier)
            {
                parts.Add(context.Name(i));
                i++;
                if (context.Is(i, ".") && i + 1 < tokens.Count && tokens[i + 1].Kind == SqlTokenKind.Identifier)
                {
                    i++;
                }
                else
                {
                    break;
                }
            }

            next = i;
            if (parts.Count == 0)
            {
                return null;
            }

            if (context.IsWord(i, "AS"))
            {
                i++;
            }

            string? alias = null;
            if (i < tokens.Count && tokens[i].Kind == SqlTokenKind.Identifier && !context.Is(i + 1, "."))
            {
                alias = context.Name(i);
                i++;
            }

            next = i;
            return new TableReference(parts, alias);
        }
    }
}
