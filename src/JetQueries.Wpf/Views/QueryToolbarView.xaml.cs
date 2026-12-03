using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JetQueries.Wpf.Views;

/// <summary>
/// The SQL editor toolbar of the main window (SSMS's second row), bound to the selected query tab. Its editing
/// buttons act on that tab's editor. On a narrow window, rather than cutting off its right end (where Commit and
/// Rollback are), it gets compact step by step until it fits.
/// </summary>
public partial class QueryToolbarView : UserControl
{
    /// <summary>The compact steps: 0 full, then each one on top of the ones before.</summary>
    internal const int FullToolbar = 0, NarrowDatabaseBox = 1, EditToolsInMenu = 2, TransactionIconsOnly = 3, NarrowConnectionBox = 4;

    // The view model properties that change what the toolbar shows.
    private static readonly HashSet<string> ToolbarProperties =
    [
        nameof(QueryDocumentViewModel.SupportsTransactions), nameof(QueryDocumentViewModel.ShowTransactionButtons),
        nameof(QueryDocumentViewModel.HasOpenTransaction), nameof(QueryDocumentViewModel.TransactionModeText),
        nameof(QueryDocumentViewModel.CanChangeDatabase), nameof(QueryDocumentViewModel.SelectedSession),
        nameof(QueryDocumentViewModel.IsRunning),
    ];

    private INotifyPropertyChanged? _toolbarSource;
    private bool _fitQueued;

    /// <summary>The compact step the toolbar is at (for tests).</summary>
    internal int ToolbarStep { get; private set; }

    public QueryToolbarView()
    {
        InitializeComponent();
        SetUpCompactToolbar();
    }

    /// <summary>The query view showing <paramref name="query"/> under <paramref name="root"/> (its editor), if one is shown.</summary>
    internal static QueryDocumentView? ViewOf(DependencyObject? root, object? query)
    {
        if (root is null || query is null)
        {
            return null;
        }

        if (root is QueryDocumentView view && ReferenceEquals(view.DataContext, query) && view.IsVisible)
        {
            return view;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (ViewOf(VisualTreeHelper.GetChild(root, i), query) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // The selected query's view in this window.
    private QueryDocumentView? ActiveView() => ViewOf(Window.GetWindow(this), DataContext);

    private void OnToolbarEdit(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            ActiveView()?.Perform(tag);
        }
    }

    private void OnMenuEdit(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag })
        {
            ActiveView()?.Perform(tag);
        }
    }

    // The database picker: opening clears the filter and puts the caret in it; Down goes to the list, Enter takes
    // the highlighted (or first) database, Esc closes.
    private void OnDatabasePickerOpened(object sender, RoutedEventArgs e)
    {
        if (DataContext is QueryDocumentViewModel viewModel)
        {
            viewModel.DatabaseFilter = string.Empty;
        }

        Dispatcher.BeginInvoke(() =>
        {
            DatabaseFilterBox.Focus();
            Keyboard.Focus(DatabaseFilterBox);
            if (DatabaseList.SelectedItem is { } current)
            {
                DatabaseList.ScrollIntoView(current);
            }
        }, DispatcherPriority.Input);
    }

    private void OnDatabaseFilterKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when DatabaseList.Items.Count > 0:
                DatabaseList.SelectedIndex = Math.Max(0, DatabaseList.SelectedIndex);
                (DatabaseList.ItemContainerGenerator.ContainerFromIndex(DatabaseList.SelectedIndex) as UIElement)?.Focus();
                e.Handled = true;
                break;
            case Key.Enter:
                ChooseDatabase(DatabaseList.SelectedItem as string ?? (DatabaseList.Items.Count > 0 ? DatabaseList.Items[0] as string : null));
                e.Handled = true;
                break;
            case Key.Escape:
                DatabaseBox.IsChecked = false;
                e.Handled = true;
                break;
            default:
                break;
        }
    }

    private void OnDatabaseListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ChooseDatabase(DatabaseList.SelectedItem as string);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            DatabaseBox.IsChecked = false;
            e.Handled = true;
        }
    }

    private void OnDatabaseListClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(DatabaseList, source) is ListBoxItem { DataContext: string name })
        {
            ChooseDatabase(name);
        }
    }

    /// <summary>Switches the selected query to <paramref name="name"/>, closes the picker and goes back to the editor.</summary>
    internal void ChooseDatabase(string? name)
    {
        if (name is not null && DataContext is QueryDocumentViewModel viewModel)
        {
            viewModel.SelectedDatabase = name;
        }

        DatabaseBox.IsChecked = false;
        ActiveView()?.FocusEditor();
    }

    private void SetUpCompactToolbar()
    {
        QueryToolbar.SizeChanged += (_, e) =>
        {
            // Not inside this layout pass: the parts are measured afresh once it is over.
            if (e.WidthChanged)
            {
                QueueFitToolbar();
            }
        };
        DataContextChanged += (_, _) =>
        {
            if (_toolbarSource is not null)
            {
                _toolbarSource.PropertyChanged -= OnToolbarSourceChanged;
            }

            _toolbarSource = DataContext as INotifyPropertyChanged;
            if (_toolbarSource is not null)
            {
                _toolbarSource.PropertyChanged += OnToolbarSourceChanged;
            }

            QueueFitToolbar();
        };
        Loaded += (_, _) => QueueFitToolbar();
    }

    private void OnToolbarSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is { } name && ToolbarProperties.Contains(name))
        {
            QueueFitToolbar();
        }
    }

    // After the bindings have shown or hidden their parts.
    private void QueueFitToolbar()
    {
        if (_fitQueued)
        {
            return;
        }

        _fitQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _fitQueued = false;
            FitToolbar();
        }, DispatcherPriority.Background);
    }

    /// <summary>Picks the least compact step whose toolbar fits the tab's width.</summary>
    private void FitToolbar()
    {
        var available = QueryToolbar.ActualWidth;
        if (available <= 0)
        {
            return;
        }

        for (var step = FullToolbar; step <= NarrowConnectionBox; step++)
        {
            ApplyToolbarStep(step);

            // The changed sizes must reach the parts' measurements (a part is not measured again otherwise).
            QueryToolbar.UpdateLayout();
            if (step == NarrowConnectionBox || ToolbarWidth() <= available)
            {
                ToolbarStep = step;
                return;
            }
        }
    }

    // What the toolbar's parts ask for, side by side (the filler at the end takes what is left).
    private double ToolbarWidth()
    {
        var width = 0.0;
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);
        for (var i = 0; i < QueryToolbar.Children.Count - 1; i++)
        {
            if (QueryToolbar.Children[i] is UIElement { Visibility: Visibility.Visible } part)
            {
                part.Measure(infinite);
                width += part.DesiredSize.Width;
            }
        }

        return width;
    }

    private void ApplyToolbarStep(int step)
    {
        // The database box: 200 wide, 140 when narrow.
        DatabaseBox.Width = step >= NarrowDatabaseBox ? 140 : 200;
        DatabaseBoxText.Width = DatabaseBox.Width - 20;

        // Format, comment, case, undo/redo: in a "more" menu (only when Settings shows them at all).
        var inMenu = step >= EditToolsInMenu;
        EditToolsHost.Visibility = inMenu ? Visibility.Collapsed : Visibility.Visible;
        EditToolsMore.Visibility = inMenu && EditTools.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;

        // The transaction controls keep their icons and tooltips; their labels go.
        var iconsOnly = step >= TransactionIconsOnly;
        var label = iconsOnly ? Visibility.Collapsed : Visibility.Visible;
        CommitLabel.Visibility = label;
        RollbackLabel.Visibility = label;
        OpenTransactionLabel.Visibility = label;
        if (iconsOnly)
        {
            TransactionMode.Content = null;
        }
        else
        {
            TransactionMode.ClearValue(ContentProperty);
        }

        ConnectionBox.MaxWidth = step >= NarrowConnectionBox ? 150 : 260;
    }

    private void OnEditToolsMore(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
