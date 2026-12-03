using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using JetQueries.Presentation.ViewModels;

namespace JetQueries.Wpf.Editor;

/// <summary>
/// The change bar beside the line numbers (as in SSMS): yellow for lines changed since the last save, green for
/// lines changed and saved. The host says what changed through <see cref="ChangeSource"/>; it is asked again when
/// typing pauses and when <see cref="RefreshChanges"/> is called (after a save, or another document is shown).
/// </summary>
public partial class SqlEditor
{
    private LineChange[] _changes = [];

    /// <summary>The state of each line of a text; null shows no bar.</summary>
    public Func<string, LineChange[]?>? ChangeSource { get; set; }

    /// <summary>Raised when the underlined errors have been found again (their count may have changed).</summary>
    public event EventHandler? DiagnosticsChanged;

    /// <summary>Asks <see cref="ChangeSource"/> again and redraws the change bar.</summary>
    public void RefreshChanges()
    {
        _changes = ChangeSource?.Invoke(_editor.Document.Text) ?? [];
        _changeMargin?.InvalidateVisual();
    }

    /// <summary>The change state of a line (from 1), for tests.</summary>
    internal LineChange ChangeOf(int line) => line >= 1 && line <= _changes.Length ? _changes[line - 1] : LineChange.None;

    private ChangeMargin? _changeMargin;

    private void SetUpChanges()
    {
        _changeMargin = new ChangeMargin(this);

        // Between the line numbers and their dotted rule.
        var margins = _editor.TextArea.LeftMargins;
        margins.Insert(Math.Min(1, margins.Count), _changeMargin);
    }

    private void RaiseDiagnosticsChanged() => DiagnosticsChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Draws a 3 px bar per changed line.</summary>
    private sealed class ChangeMargin(SqlEditor owner) : AbstractMargin
    {
        protected override Size MeasureOverride(Size availableSize) => new(5, 0);

        protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
        {
            if (oldTextView is not null)
            {
                oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
            }

            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView is not null)
            {
                newTextView.VisualLinesChanged += OnVisualLinesChanged;
            }

            InvalidateVisual();
        }

        private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

        protected override void OnRender(DrawingContext drawingContext)
        {
            var view = TextView;
            if (view is null || !view.VisualLinesValid || owner._changes.Length == 0)
            {
                return;
            }

            var unsaved = owner.TryFindResource("Brush.Warning") as Brush ?? Brushes.Goldenrod;
            var saved = owner.TryFindResource("Brush.Success") as Brush ?? Brushes.SeaGreen;
            foreach (var line in view.VisualLines)
            {
                var state = owner.ChangeOf(line.FirstDocumentLine.LineNumber);
                if (state == LineChange.None)
                {
                    continue;
                }

                var top = line.VisualTop - view.VerticalOffset;
                drawingContext.DrawRectangle(state == LineChange.Unsaved ? unsaved : saved, null, new Rect(1, top, 3, line.Height));
            }
        }
    }
}
