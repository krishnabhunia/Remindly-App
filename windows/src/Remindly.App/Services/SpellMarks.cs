using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>
/// Marks while typing (Settings → Typing → While typing, design A): the words the check before adding would ask
/// about are underlined in the box — spelling with a wavy line, grammar with a dashed line, a word that is not in
/// the dictionary with a dotted line. Nothing in the box is changed; the marks only show what Add will ask.
/// </summary>
internal sealed class SpellMarks : Adorner
{
    private static readonly ConditionalWeakTable<TextBox, SpellMarks> Attached = new();
    private readonly TextBox _box;
    private IReadOnlyList<TextIssue> _issues = Array.Empty<TextIssue>();

    private SpellMarks(TextBox box) : base(box)
    {
        _box = box;
        IsHitTestVisible = false;
        ClipToBounds = true;
        box.TextChanged += (_, _) => Recheck();
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => InvalidateVisual()));
        box.SizeChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>How many words are marked now.</summary>
    public int Count => _issues.Count;

    /// <summary>Gives a box its marks. Safe to call before the box is shown; a second call changes nothing.</summary>
    public static void Attach(TextBox box)
    {
        if (Attached.TryGetValue(box, out _)) return;
        var marks = new SpellMarks(box);
        Attached.Add(box, marks);
        void Place()
        {
            if (VisualTreeHelper.GetParent(marks) == null) AdornerLayer.GetAdornerLayer(box)?.Add(marks);
            marks.Recheck();
        }
        if (box.IsLoaded) Place();
        box.Loaded += (_, _) => Place();
        // A page that is put away takes its marks with it, so they can be placed again when it comes back.
        box.Unloaded += (_, _) => (VisualTreeHelper.GetParent(marks) as AdornerLayer)?.Remove(marks);
    }

    public static SpellMarks? Of(TextBox box) => Attached.TryGetValue(box, out var marks) ? marks : null;

    /// <summary>Reads the box again: after typing, and after a Typing setting or the personal dictionary changed.</summary>
    public void Recheck()
    {
        _issues = TextCheckRules.Marks(_box.Text, AppState.Current.Settings, Theme.Design);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        string text = _box.Text;
        foreach (var issue in _issues)
        {
            int start = issue.Start, end = issue.Start + issue.Length;
            if (start < 0 || end > text.Length || end <= start) continue;
            while (start < end && char.IsWhiteSpace(text[start])) start++;   // "the the": only the second word is marked
            Rect first = _box.GetRectFromCharacterIndex(start), last = _box.GetRectFromCharacterIndex(end - 1, trailingEdge: true);
            if (first.IsEmpty || last.IsEmpty || double.IsInfinity(first.Bottom) || double.IsInfinity(last.Right)) continue;
            // A word wrapped over two lines (notes) is marked on its first line only.
            double right = Math.Abs(last.Bottom - first.Bottom) < 1 ? last.Right : _box.ActualWidth;
            double y = Math.Min(first.Bottom + 1, _box.ActualHeight - 2);
            if (right - first.Left < 2) continue;
            var brush = TextCheckPanel.KindBrush(issue.Kind);
            switch (issue.Kind)
            {
                case IssueKind.Spelling: drawing.DrawGeometry(null, new Pen(brush, 1.3), Wave(first.Left, right, y)); break;
                case IssueKind.Grammar: drawing.DrawLine(new Pen(brush, 1.6) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) }, new Point(first.Left, y), new Point(right, y)); break;
                default: drawing.DrawLine(new Pen(brush, 2) { DashStyle = new DashStyle(new double[] { 0.5, 1.5 }, 0) }, new Point(first.Left, y), new Point(right, y)); break;
            }
        }
    }

    private static Geometry Wave(double left, double right, double y)
    {
        var wave = new StreamGeometry();
        using (var context = wave.Open())
        {
            context.BeginFigure(new Point(left, y), isFilled: false, isClosed: false);
            bool up = true;
            for (double x = left + 2; x < right + 2; x += 2)
            {
                context.LineTo(new Point(Math.Min(x, right), y + (up ? -1.5 : 1.5)), isStroked: true, isSmoothJoin: true);
                up = !up;
            }
        }
        wave.Freeze();
        return wave;
    }
}
