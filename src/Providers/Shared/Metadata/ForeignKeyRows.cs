using JetQueries.Sdk;

namespace JetQueries.Providers.Metadata;

/// <summary>Builds <see cref="ForeignKeyInfo"/> from catalog rows of one key column each, ordered by key and position.</summary>
internal sealed class ForeignKeyRows
{
    private readonly List<(string Name, DatabaseObjectName Table, List<string> Columns, DatabaseObjectName Referenced, List<string> ReferencedColumns)> _keys = [];

    /// <summary>Adds a key column; a row of a new key (another name or table) starts that key.</summary>
    public void Add(string name, DatabaseObjectName table, string column, DatabaseObjectName referenced, string referencedColumn)
    {
        if (_keys.Count == 0 || _keys[^1].Name != name || _keys[^1].Table != table)
        {
            _keys.Add((name, table, [], referenced, []));
        }

        _keys[^1].Columns.Add(column);
        _keys[^1].ReferencedColumns.Add(referencedColumn);
    }

    /// <summary>The keys read.</summary>
    public IReadOnlyList<ForeignKeyInfo> Keys =>
        [.. _keys.Select(static k => new ForeignKeyInfo(k.Name, k.Table, k.Columns, k.Referenced, k.ReferencedColumns))];
}
