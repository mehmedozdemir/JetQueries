using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using JetQueries.Core.Connections;
using JetQueries.Core.Jobs;
using JetQueries.Core.Metadata;
using JetQueries.Presentation.Resources;
using JetQueries.Sdk;

namespace JetQueries.Presentation.ViewModels;

/// <summary>What the nodes under an open connection need to load their children.</summary>
/// <param name="Favorites">The pinned objects; none without.</param>
/// <param name="SchemaFolders">
/// Schemas as folders under a database; false lists a database's objects of every schema in its Tables, Views…
/// folders as "schema.name" (as SSMS does).
/// </param>
public sealed record ExplorerContext(ConnectionSession Session, IMetadataService Metadata, IJobQueue Jobs, FavoriteObjects? Favorites = null, bool SchemaFolders = false);

/// <summary>A row that only says something: "Loading…", "(empty)" or why loading failed.</summary>
public sealed class MessageNodeViewModel(string text, bool isError = false) : ExplorerNodeViewModel(text)
{
    public bool IsError { get; } = isError;
}

/// <summary>A column of a table or view.</summary>
public sealed class ColumnNodeViewModel(ColumnInfo column) : ExplorerNodeViewModel(column.Name)
{
    /// <inheritdoc />
    public override bool CanQuery => true;

    public string DataType { get; } = column.DataType;

    public bool IsPrimaryKey { get; } = column.IsPrimaryKey;

    public bool IsNullable { get; } = column.IsNullable;
}

/// <summary>
/// A node whose children come from the database the first time it is expanded. Until then it holds a single
/// "Loading…" row so that the tree shows an expander. Loading runs as a background job; a failure becomes a
/// row in the tree instead of an exception.
/// </summary>
public abstract partial class LazyNodeViewModel : ExplorerNodeViewModel
{
    private bool _loaded;

    protected LazyNodeViewModel(string name, bool expandable)
        : base(name)
    {
        IsExpanded = false;
        if (expandable)
        {
            Children.Add(new MessageNodeViewModel(Strings.ExplorerLoading));
        }
    }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>How many objects were loaded underneath (shown after a group's name); null before loading.</summary>
    [ObservableProperty]
    public partial int? LoadedCount { get; set; }

    /// <summary>Raised after the children were loaded or reloaded.</summary>
    public event EventHandler? ChildrenLoaded;

    /// <summary>Whether there is anything to load right now.</summary>
    public virtual bool CanLoad => true;

    /// <summary>Whether the children were loaded (expanding it shows them without asking the database).</summary>
    public bool IsLoaded => _loaded;

    /// <summary>Loads the children, or reloads them from the database when <paramref name="refresh"/> is set.</summary>
    public async Task LoadAsync(bool refresh = false)
    {
        if (IsLoading || !CanLoad)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var children = await LoadChildrenAsync(refresh);
            Children.Clear();
            foreach (var child in children)
            {
                Children.Add(child);
            }

            if (Children.Count == 0)
            {
                Children.Add(new MessageNodeViewModel(Strings.ExplorerEmpty));
            }

            _loaded = true;
            LoadedCount = Children.Count(static c => c is not MessageNodeViewModel);
            ChildrenLoaded?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // Disconnected or shut down while loading: the next expand tries again.
        }
#pragma warning disable CA1031 // Whatever the driver throws belongs in the tree, next to what failed.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Children.Clear();
            Children.Add(new MessageNodeViewModel(ex.Message, isError: true));
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Forgets the children, so that the next expand loads again.</summary>
    protected void Reset(bool expandable)
    {
        _loaded = false;
        Children.Clear();
        if (expandable)
        {
            Children.Add(new MessageNodeViewModel(Strings.ExplorerLoading));
        }
    }

    protected abstract Task<IReadOnlyList<ExplorerNodeViewModel>> LoadChildrenAsync(bool refresh);

    protected override void OnExpanded(bool expanded)
    {
        if (expanded && !_loaded)
        {
            // Fire and forget: LoadAsync reports every failure inside the tree.
            _ = LoadAsync();
        }
    }
}

/// <summary>A database, schema, table, view, routine or other catalog object.</summary>
/// <param name="context">The connection's explorer context.</param>
/// <param name="databaseObject">The object.</param>
/// <param name="displayName">The name shown, when not the object's own ("dbo.Cards" in a database's Tables).</param>
public sealed class DatabaseObjectNodeViewModel(ExplorerContext context, DatabaseObject databaseObject, string? displayName = null)
    : LazyNodeViewModel(displayName ?? databaseObject.Name.Name, ExplorerTree.HasChildren(databaseObject.Kind))
{
    /// <summary>A database whose provider gives performance advice: its performance analysis can be opened.</summary>
    public bool CanAnalyze => IsDatabase && Session.SupportsPerformance;

    /// <summary>A database whose provider shows database details: its detail screen can be opened.</summary>
    public bool CanDetail => IsDatabase && Session.SupportsDatabaseDetails;

    /// <summary>A database, or a schema where the provider's databases are schemas (Oracle).</summary>
    private bool IsDatabase => Target.Kind == DatabaseObjectKinds.Database || (Target.Kind == DatabaseObjectKinds.Schema && Session.DatabasesAreSchemas);

    public override bool HasDbaTools => CanAnalyze || CanDetail;

    /// <inheritdoc />
    public override bool CanQuery => true;

    public DatabaseObject Target { get; } = databaseObject;

    /// <inheritdoc />
    public override bool HasData => ObjectScripts.HasData(Target.Kind);

    /// <inheritdoc />
    public override bool HasDefinition => ObjectScripts.HasDefinition(Target.Kind);

    /// <inheritdoc />
    public override bool CanAlter => ObjectScripts.CanAlter(Target.Kind);

    /// <summary>Whether the object can be pinned (anything with a definition: tables, views, routines…).</summary>
    public override bool CanBeFavorite => HasDefinition && context.Favorites is not null;

    /// <summary>Whether the object is pinned under the connection's favourites.</summary>
    public override bool IsFavorite => context.Favorites?.Contains(context.Session.Definition.Id, Target) == true;

    /// <summary>Tells the view that <see cref="IsFavorite"/> changed.</summary>
    public void RefreshFavorite() => OnPropertyChanged(nameof(IsFavorite));

    /// <summary>The open connection the object belongs to.</summary>
    public ConnectionSession Session => context.Session;

    public bool IsContainer => Target.Kind is DatabaseObjectKinds.Database or DatabaseObjectKinds.Schema;

    /// <summary>A table the provider can fill from a file (the Import data dialog).</summary>
    public bool CanImportData => ImportDataViewModel.CanImport(context.Session, Target);

    /// <summary>A procedure or function the provider can write a call for (the Execute dialog).</summary>
    public bool CanExecuteRoutine => ExecuteRoutineViewModel.CanExecute(context.Session, Target);

    protected override Task<IReadOnlyList<ExplorerNodeViewModel>> LoadChildrenAsync(bool refresh) => Target.Kind switch
    {
        DatabaseObjectKinds.Database when context.Session.Provider.Capabilities.HasFlag(ProviderCapabilities.Schemas) && context.SchemaFolders =>
            ExplorerTree.LoadObjectsAsync(context, Target, DatabaseObjectKinds.Schema, refresh),
        DatabaseObjectKinds.Database or DatabaseObjectKinds.Schema =>
            Task.FromResult(ExplorerTree.Categories(context, Target)),
        DatabaseObjectKinds.Table or DatabaseObjectKinds.View => ExplorerTree.LoadColumnsAsync(context, Target.Name, refresh, Target.Name.Database),
        _ => Task.FromResult<IReadOnlyList<ExplorerNodeViewModel>>([]),
    };
}

/// <summary>The objects pinned on a connection, at the top of it (read from the settings, not the catalog).</summary>
public sealed class FavoritesNodeViewModel(ExplorerContext context) : LazyNodeViewModel(Strings.ExplorerFavorites, expandable: true)
{
    /// <inheritdoc />
    public override bool CanQuery => true;

    /// <summary>Reads the pinned objects again (after one was added or removed).</summary>
    public Task ReloadAsync() => LoadAsync(refresh: true);

    protected override Task<IReadOnlyList<ExplorerNodeViewModel>> LoadChildrenAsync(bool refresh) =>
        Task.FromResult<IReadOnlyList<ExplorerNodeViewModel>>(
            [.. (context.Favorites?.Of(context.Session.Definition.Id) ?? []).Select(o => new DatabaseObjectNodeViewModel(context, o))]);
}

/// <summary>"Programmability" (as in SSMS): procedures, functions, packages, sequences and types, closed at first.</summary>
public sealed class ProgrammabilityNodeViewModel : ExplorerNodeViewModel
{
    /// <inheritdoc />
    public override bool CanQuery => true;

    public ProgrammabilityNodeViewModel(IEnumerable<ExplorerNodeViewModel> children)
        : base(Strings.CategoryProgrammability)
    {
        IsExpanded = false;
        foreach (var child in children)
        {
            Children.Add(child);
        }
    }
}

/// <summary>"System databases": the server's own databases, kept apart from the user's (closed at first).</summary>
public sealed class SystemGroupNodeViewModel : ExplorerNodeViewModel
{
    /// <inheritdoc />
    public override bool CanQuery => true;

    public SystemGroupNodeViewModel()
        : base(Strings.ExplorerSystemDatabases)
    {
        IsExpanded = false;
    }
}

/// <summary>A group such as "Tables" or "Views" under a schema or database.</summary>
public sealed class CategoryNodeViewModel(ExplorerContext context, string title, DatabaseObject? parent, DatabaseObjectKinds kind)
    : LazyNodeViewModel(title, expandable: true)
{
    /// <inheritdoc />
    public override bool CanQuery => true;

    public DatabaseObjectKinds Kind { get; } = kind;

    /// <summary>The database or schema the group is under; null at the top of a connection.</summary>
    public DatabaseObject? Parent => parent;

    /// <summary>The open connection the group belongs to.</summary>
    public ConnectionSession Session => context.Session;

    protected override Task<IReadOnlyList<ExplorerNodeViewModel>> LoadChildrenAsync(bool refresh) =>
        ExplorerTree.LoadObjectsAsync(context, parent, Kind, refresh);
}

/// <summary>How the object tree is shaped. Nothing here knows a database type: it follows the provider's capabilities.</summary>
internal static class ExplorerTree
{
    public static bool HasChildren(DatabaseObjectKinds kind) =>
        kind is DatabaseObjectKinds.Database or DatabaseObjectKinds.Schema or DatabaseObjectKinds.Table or DatabaseObjectKinds.View;

    /// <summary>The first level under a connection: databases, schemas, or the object groups directly.</summary>
    public static async Task<IReadOnlyList<ExplorerNodeViewModel>> LoadRootAsync(ExplorerContext context, bool refresh)
    {
        // A key-value database has logical databases and keys instead of a catalog.
        if (context.Session.IsKeyValue && await KeyValueTree.LoadRootAsync(context).ConfigureAwait(true) is { } spaces)
        {
            return spaces;
        }

        var nodes = await LoadRootObjectsAsync(context, refresh).ConfigureAwait(true);
        if (context.Favorites is { } favorites)
        {
            await favorites.LoadAsync().ConfigureAwait(true);
            if (favorites.Of(context.Session.Definition.Id).Count > 0)
            {
                return [new FavoritesNodeViewModel(context), .. nodes];
            }
        }

        return nodes;
    }

    private static Task<IReadOnlyList<ExplorerNodeViewModel>> LoadRootObjectsAsync(ExplorerContext context, bool refresh)
    {
        var capabilities = context.Session.Provider.Capabilities;
        if (capabilities.HasFlag(ProviderCapabilities.MultipleDatabases))
        {
            return GroupSystemAsync(context, ShownAsync(context, LoadObjectsAsync(context, null, DatabaseObjectKinds.Database, refresh)));
        }

        return capabilities.HasFlag(ProviderCapabilities.Schemas)
            ? ShownAsync(context, LoadObjectsAsync(context, null, DatabaseObjectKinds.Schema, refresh))
            : Task.FromResult(Categories(context, null));
    }

    // Only the databases (schemas) the connection shows, and a line saying how many are hidden.
    private static async Task<IReadOnlyList<ExplorerNodeViewModel>> ShownAsync(ExplorerContext context, Task<IReadOnlyList<ExplorerNodeViewModel>> load)
    {
        var nodes = await load.ConfigureAwait(true);
        var session = context.Session;
        if (session.VisibleDatabases is not { Count: > 0 })
        {
            return nodes;
        }

        var shown = nodes.Where(n => n is not DatabaseObjectNodeViewModel { Target.Kind: DatabaseObjectKinds.Database or DatabaseObjectKinds.Schema } node ||
            session.ShowsDatabase(node.Target.Name.Name)).ToList();
        if (shown.Count < nodes.Count)
        {
            shown.Add(new MessageNodeViewModel(string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(Strings.ExplorerHiddenDatabases), nodes.Count - shown.Count)));
        }

        return shown;
    }

    // The server's own databases (master, msdb…) go into a closed "System databases" folder after the user's.
    private static async Task<IReadOnlyList<ExplorerNodeViewModel>> GroupSystemAsync(ExplorerContext context, Task<IReadOnlyList<ExplorerNodeViewModel>> load)
    {
        var nodes = await load.ConfigureAwait(true);
        if (context.Session.Provider is not ISystemObjectClassifier classifier)
        {
            return nodes;
        }

        var system = nodes.OfType<DatabaseObjectNodeViewModel>().Where(n => classifier.IsSystemObject(n.Target)).ToList();
        if (system.Count == 0 || system.Count == nodes.Count)
        {
            return nodes;
        }

        var group = new SystemGroupNodeViewModel();
        foreach (var node in system)
        {
            group.Children.Add(node);
        }

        return [.. nodes.Except(system), group];
    }

    public static IReadOnlyList<ExplorerNodeViewModel> Categories(ExplorerContext context, DatabaseObject? parent)
    {
        var capabilities = context.Session.Provider.Capabilities;
        var categories = new List<ExplorerNodeViewModel>
        {
            new CategoryNodeViewModel(context, Strings.CategoryTables, parent, DatabaseObjectKinds.Table),
            new CategoryNodeViewModel(context, Strings.CategoryViews, parent, DatabaseObjectKinds.View),
        };

        // SSMS's layout groups the code under "Programmability"; with schema folders each kind keeps its own folder.
        var code = new List<ExplorerNodeViewModel>();
        if (capabilities.HasFlag(ProviderCapabilities.Routines))
        {
            code.Add(new CategoryNodeViewModel(context, Strings.CategoryProcedures, parent, DatabaseObjectKinds.Procedure));
            code.Add(new CategoryNodeViewModel(context, Strings.CategoryFunctions, parent, DatabaseObjectKinds.Function));
        }

        if (capabilities.HasFlag(ProviderCapabilities.Packages))
        {
            code.Add(new CategoryNodeViewModel(context, Strings.CategoryPackages, parent, DatabaseObjectKinds.Package));
        }

        if (capabilities.HasFlag(ProviderCapabilities.Sequences))
        {
            code.Add(new CategoryNodeViewModel(context, Strings.CategorySequences, parent, DatabaseObjectKinds.Sequence));
        }

        if (capabilities.HasFlag(ProviderCapabilities.Synonyms))
        {
            categories.Add(new CategoryNodeViewModel(context, Strings.CategorySynonyms, parent, DatabaseObjectKinds.Synonym));
        }

        if (capabilities.HasFlag(ProviderCapabilities.UserTypes))
        {
            code.Add(new CategoryNodeViewModel(context, Strings.CategoryTypes, parent, DatabaseObjectKinds.Type));
        }

        if (context.SchemaFolders)
        {
            // Schema folders: the order of before (synonyms after sequences).
            var synonyms = categories.Skip(2).ToList();
            categories.RemoveRange(2, synonyms.Count);
            var typesAt = code.FindIndex(static c => c is CategoryNodeViewModel { Kind: DatabaseObjectKinds.Type });
            categories.AddRange(typesAt < 0 ? code : code.Take(typesAt));
            categories.AddRange(synonyms);
            if (typesAt >= 0)
            {
                categories.Add(code[typesAt]);
            }
        }
        else if (code.Count > 0)
        {
            categories.Add(new ProgrammabilityNodeViewModel(code));
        }

        return categories;
    }

    public static async Task<IReadOnlyList<ExplorerNodeViewModel>> LoadObjectsAsync(
        ExplorerContext context, DatabaseObject? parent, DatabaseObjectKinds kinds, bool refresh)
    {
        // A provider whose metadata sees one database (PostgreSQL) reads under a database node on a connection to
        // it; what is found there carries the database, so details, scripts and query tabs go there too.
        // SSMS's layout: a database's Tables (Views…) hold the objects of every schema, named "schema.name".
        if (parent is { Kind: DatabaseObjectKinds.Database } && kinds != DatabaseObjectKinds.Schema &&
            context.Session.Provider.Capabilities.HasFlag(ProviderCapabilities.Schemas))
        {
            var all = new List<ExplorerNodeViewModel>();
            foreach (var schema in (await LoadObjectsAsync(context, parent, DatabaseObjectKinds.Schema, refresh)).OfType<DatabaseObjectNodeViewModel>())
            {
                foreach (var node in (await LoadObjectsAsync(context, schema.Target, kinds, refresh)).OfType<DatabaseObjectNodeViewModel>())
                {
                    all.Add(new DatabaseObjectNodeViewModel(context, node.Target, schema.Target.Name.Name + "." + node.Target.Name.Name));
                }
            }

            return all;
        }

        var database = parent is { Kind: DatabaseObjectKinds.Database } ? parent.Name.Name : parent?.Name.Database;
        var perDatabase = context.Session.HasMetadataPerDatabase && database is not null;
        var job = context.Jobs.Enqueue(
            "Load objects",
            job => context.Metadata.GetObjectsAsync(context.Session, parent, kinds, refresh, job.CancellationToken, perDatabase ? database : null));
        var objects = await job.Completion;
        return [.. objects.Select(o => new DatabaseObjectNodeViewModel(
            context,
            perDatabase && o.Kind != DatabaseObjectKinds.Database && o.Name.Database is null ? o with { Name = o.Name with { Database = database } } : o))];
    }

    public static async Task<IReadOnlyList<ExplorerNodeViewModel>> LoadColumnsAsync(ExplorerContext context, DatabaseObjectName table, bool refresh, string? database = null)
    {
        var perDatabase = context.Session.HasMetadataPerDatabase && database is not null;
        var asked = perDatabase ? table with { Database = null } : table;
        var job = context.Jobs.Enqueue(
            "Load columns",
            job => context.Metadata.GetColumnsAsync(context.Session, asked, refresh, job.CancellationToken, perDatabase ? database : null));
        var columns = await job.Completion;
        return [.. columns.Select(static c => new ColumnNodeViewModel(c))];
    }
}
