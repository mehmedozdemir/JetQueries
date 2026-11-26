using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace JetQueries.Wpf.Views;

/// <summary>
/// The query toolbar on a narrow tab: rather than cutting off its right end (where Commit and Rollback are), it
/// gets compact step by step until it fits.
/// </summary>
public partial class QueryDocumentView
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
