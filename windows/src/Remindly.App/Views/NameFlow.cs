using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Remindly.App.Views;

/// <summary>
/// Design 12.2 B (approved 21 Dec 2026, "match the task cards"): a name that fills the card's width, up to two lines
/// and then "…", and its labels right after the last word. The labels never count towards the two lines: when they
/// do not fit after the name they go on to the next line, each on its own, so a narrow window never cuts one off.
/// The full name is said when it is pointed at.
/// </summary>
internal sealed class NameFlow : Panel
{
    /// <summary>The room between the name and its first label, and between two labels.</summary>
    public const double NameGap = 10, LabelGap = 6;

    private readonly FrameworkElement _name;
    private readonly TextBlock _text;
    private readonly List<FrameworkElement> _labels;
    private Rect[] _slots = Array.Empty<Rect>();
    private readonly double _line;
    private double _height;

    /// <param name="name">What is drawn for the name: the text itself, or a button around it (click to edit).</param>
    /// <param name="text">The words of the name inside <paramref name="name"/>.</param>
    /// <param name="labels">The tags, counts and progress that follow the name, in order.</param>
    public NameFlow(FrameworkElement name, TextBlock text, IEnumerable<FrameworkElement> labels)
    {
        _name = name;
        _text = text;
        _labels = labels.ToList();
        // One line of the name, and the least height of a line of labels: the same as the task cards.
        double lineHeight = _line = Math.Ceiling(text.FontSize * Math.Max(1.4, text.FontFamily.LineSpacing));
        if (name is Control control) control.Padding = new Thickness(0);
        name.Margin = new Thickness(0);
        name.HorizontalAlignment = HorizontalAlignment.Left;
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.LineHeight = lineHeight;
        text.MaxHeight = 2 * lineHeight;
        text.ToolTip ??= text.Text;
        Children.Add(name);
        foreach (var label in _labels)
        {
            label.Margin = new Thickness(0);
            label.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(label);
        }
    }

    /// <summary>
    /// Where the name's last line ends. A wrapped name is as wide as its longest line, so the end of the last glyph is
    /// measured instead. A third line means the second ends in "…": the labels then start on a line of their own.
    /// </summary>
    private double LastLineEnd(double width)
    {
        if (!(width >= 1) || width > 100000 || _text.Text.Length == 0) return width;
        var formatted = new FormattedText(_text.Text, CultureInfo.CurrentCulture, _text.FlowDirection,
            new Typeface(_text.FontFamily, _text.FontStyle, _text.FontWeight, _text.FontStretch),
            _text.FontSize, _text.Foreground, null, TextOptions.GetTextFormattingMode(_text), VisualTreeHelper.GetDpi(_text).PixelsPerDip)
        {
            MaxTextWidth = width,
            LineHeight = _text.LineHeight,
            MaxLineCount = 3,
            Trimming = TextTrimming.None,
        };
        if (formatted.Height > 2 * _text.LineHeight + 0.5) return width;
        var end = formatted.BuildHighlightGeometry(new Point(), _text.Text.Length - 1, 1);
        return end == null || end.Bounds.IsEmpty ? width : Math.Ceiling(end.Bounds.Right);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width;
        var limit = new Size(width, double.PositiveInfinity);
        _name.Measure(limit);
        foreach (var label in _labels) label.Measure(limit);

        var name = _name.DesiredSize;
        bool wrapped = name.Height > _line + 0.5;
        // The labels start after the last word: on the name's second line when it wrapped, else on its first.
        double y = wrapped ? name.Height - _line : 0;
        double x = (wrapped ? LastLineEnd(width) : name.Width) + NameGap;
        if (wrapped && x >= width) { y = name.Height; x = 0; }
        double line = _line, used = name.Width;
        _slots = new Rect[_labels.Count];
        for (int i = 0; i < _labels.Count; i++)
        {
            var label = _labels[i];
            var size = label.Visibility == Visibility.Collapsed ? new Size() : label.DesiredSize;
            if (size.Width <= 0) { _slots[i] = new Rect(x, y, 0, 0); continue; }
            if (x > 0 && x + size.Width > width)
            {
                y += line;
                line = _line;
                x = 0;
            }
            _slots[i] = new Rect(x, y, Math.Min(size.Width, double.IsInfinity(width) ? size.Width : width), size.Height);
            line = Math.Max(line, size.Height);
            used = Math.Max(used, x + size.Width);
            x += size.Width + LabelGap;
        }
        _height = Math.Max(name.Height, y + line);
        return new Size(double.IsInfinity(width) ? used : width, _height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var name = _name.DesiredSize;
        bool wrapped = name.Height > _line + 0.5;
        _name.Arrange(new Rect(0, 0, wrapped ? finalSize.Width : name.Width, name.Height));
        // A wrapped name is as wide as the card, so its labels sit over the name's own box. Only the words are the
        // name: clicks on the labels after the last word go through to the card, which opens the list.
        _name.Clip = wrapped && _labels.Count > 0 && _slots.Length > 0 && _slots[0].Y > 0 && _slots[0].Y < name.Height
            ? new GeometryGroup
            {
                Children =
                {
                    new RectangleGeometry(new Rect(0, 0, finalSize.Width, _slots[0].Y)),
                    new RectangleGeometry(new Rect(0, _slots[0].Y, Math.Max(0, _slots[0].X - LabelGap), name.Height - _slots[0].Y)),
                },
            }
            : null;
        // Every label sits in the middle of its line, so a tag and the progress bar beside it are level.
        for (int i = 0; i < _labels.Count; i++)
        {
            var slot = _slots[i];
            double lineTop = slot.Y, lineHeight = _line;
            for (int j = 0; j < _labels.Count; j++)
                if (_slots[j].Y == slot.Y) lineHeight = Math.Max(lineHeight, _slots[j].Height);
            slot.Y = lineTop + Math.Max(0, (lineHeight - slot.Height) / 2);
            _labels[i].Arrange(slot);
        }
        return finalSize;
    }
}
