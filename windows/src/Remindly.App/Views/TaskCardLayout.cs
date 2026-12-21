using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Remindly.App.Views;

/// <summary>
/// The title owns two lines at the full text width. Labels flow independently from its last word.
/// </summary>
internal sealed class TaskCardLayout : Panel
{
    private readonly Button _title;
    private readonly TextBlock _text;
    private readonly IReadOnlyList<UIElement> _labels;
    private readonly Rect[] _slots;
    private Point _anchor;
    internal Point LabelOrigin => _anchor;

    internal TaskCardLayout(Button title, IReadOnlyList<UIElement> labels)
    {
        _title = title;
        _text = (TextBlock)title.Content;
        _labels = labels;
        _slots = new Rect[labels.Count];

        _text.TextWrapping = TextWrapping.Wrap;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        _text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _text.LineHeight = Math.Ceiling(_text.FontSize * Math.Max(1.4, _text.FontFamily.LineSpacing));
        _text.MaxHeight = 2 * _text.LineHeight;
        _title.Padding = new Thickness(0);
        _title.ToolTip = _text.ToolTip = _text.Text;
        Children.Add(title);
        foreach (var label in labels) Children.Add(label);
    }

    // For a wrapped title use the final glyph's edge, never the width of the longest line. Bound
    // the formatting work to three lines even for a very long pasted task. A third line means the
    // visible second line ends in an ellipsis and the labels start on a fresh line.
    private double LastLineEnd(double width)
    {
        if (width < 1 || width > 100000 || _text.Text.Length == 0) return width;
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
        var limit = new Size(availableSize.Width, double.PositiveInfinity);
        _title.Measure(limit);
        foreach (var label in _labels) label.Measure(limit);

        var size = _title.DesiredSize;
        bool wrapped = size.Height > _text.LineHeight + 0.5;
        double width = availableSize.Width;
        double y = wrapped ? _text.LineHeight : 0;
        double x = (wrapped ? LastLineEnd(width) : size.Width) + 10;
        double line = Math.Max(_text.LineHeight, 32 - y);
        double used = size.Width;
        _anchor = new Point(x, y);
        for (int i = 0; i < _labels.Count; i++)
        {
            var label = _labels[i].DesiredSize;
            if (x > 0 && x + label.Width > width)
            {
                y += line;
                line = 0;
                x = 0;
            }
            if (i == 0) _anchor = new Point(x, y);
            _slots[i] = new Rect(x, y, label.Width, label.Height);
            line = Math.Max(line, label.Height);
            used = Math.Max(used, x + label.Width);
            x += label.Width + 6;
        }
        // If less than two buttons fit, replacement icons start below the title.
        if (width - _anchor.X < 90) _anchor = new Point(0, Math.Max(32, size.Height));
        return new Size(double.IsInfinity(width) ? used : width, y + line);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = _title.DesiredSize;
        bool wrapped = size.Height > _text.LineHeight + 0.5;
        double firstHeight = wrapped ? _text.LineHeight : Math.Max(32, _text.LineHeight);
        _title.Arrange(new Rect(0, Math.Max(0, (firstHeight - size.Height) / 2), wrapped ? finalSize.Width : size.Width, size.Height));
        for (int i = 0; i < _labels.Count;)
        {
            int bottom = i + 1;
            while (bottom < _slots.Length && _slots[bottom].Y == _slots[i].Y) bottom++;
            double next = bottom == _slots.Length ? finalSize.Height : _slots[bottom].Y;
            for (; i < bottom; i++)
            {
                var rect = _slots[i];
                rect.Y += Math.Max(0, (next - rect.Bottom) / 2);
                _labels[i].Arrange(rect);
            }
        }
        return finalSize;
    }
}
