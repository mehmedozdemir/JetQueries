using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using JetQueries.Presentation.Resources;
using JetQueries.Sdk;

namespace JetQueries.Presentation.ViewModels;

/// <summary>
/// A table's or view's structure pinned from the editor's hover card into the query's side panel: its columns
/// first (key, name, type, nullability, the table a foreign key points at), narrowed by a filter.
/// </summary>
public sealed partial class PinnedStructure : ObservableObject
{
    /// <summary>Creates the pinned structure of <paramref name="target"/>.</summary>
    /// <param name="target">The table or view.</param>
    /// <param name="columns">All its columns, in order.</param>
    public PinnedStructure(DatabaseObject target, IReadOnlyList<PinnedColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(columns);
        Target = target;
        Columns = columns;
        VisibleColumns = columns;
    }

    /// <summary>The table or view.</summary>
    public DatabaseObject Target { get; }

    /// <summary>Its name as the card shows it (<c>dbo.Cards</c>).</summary>
    public string Title => Target.Name.ToString();

    /// <summary>"Table" or "View".</summary>
    public string Kind => ObjectDetailsViewModel.KindName(Target.Kind);

    /// <summary>All its columns, in order (those known when pinned, then the full list with key links once read).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    public partial IReadOnlyList<PinnedColumn> Columns { get; set; }

    /// <summary>Whether the columns and their foreign keys are still being read.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>Why the structure could not be read; null when it was.</summary>
    [ObservableProperty]
    public partial string? Error { get; set; }

    /// <summary>The columns matching <see cref="Filter"/>.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PinnedColumn> VisibleColumns { get; private set; }

    /// <summary>Part of a column's name or type to narrow the list to; empty shows all.</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    /// <summary>Whether its columns are shown (several pinned tables can be folded).</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    /// <summary>"12 columns".</summary>
    public string CountText => string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(Strings.HoverColumns), Columns.Count);

    partial void OnColumnsChanged(IReadOnlyList<PinnedColumn> value) => OnFilterChanged(Filter);

    partial void OnFilterChanged(string value)
    {
        var text = value.Trim();
        VisibleColumns = text.Length == 0
            ? Columns
            : [.. Columns.Where(c => c.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || c.DataType.Contains(text, StringComparison.OrdinalIgnoreCase))];
    }
}

/// <summary>A column of a <see cref="PinnedStructure"/>.</summary>
/// <param name="Name">The column's name.</param>
/// <param name="DataType">Its type as the database names it.</param>
/// <param name="IsNullable">Whether it allows NULL.</param>
/// <param name="IsPrimaryKey">Whether it is (part of) the primary key.</param>
/// <param name="References">The table and column a foreign key of it points at (<c>dbo.Customers.Id</c>); null when none.</param>
public sealed record PinnedColumn(string Name, string DataType, bool IsNullable, bool IsPrimaryKey, string? References = null)
{
    /// <summary>Whether a foreign key starts at this column.</summary>
    public bool IsForeignKey => References is not null;

    /// <summary>"nvarchar(20)" or "int NOT NULL".</summary>
    public string TypeText => IsNullable ? DataType : DataType + " NOT NULL";
}
