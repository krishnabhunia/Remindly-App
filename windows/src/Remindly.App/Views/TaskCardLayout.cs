using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// The title owns two lines at the full text width. Labels flow independently from its last word.
/// Only the expanding and always-visible rows participate in the card's height. The other popups
/// stay in the same visual tree so hover, tab order, scaling and scrolling all follow the task.
/// </summary>
internal sealed class TaskCardLayout : Panel
{
    private readonly Button _title;
    private readonly TextBlock _text;
    private readonly IReadOnlyList<UIElement> _labels;
    private readonly Border _actions;
    private readonly CardActionSettings _options;
    private readonly bool _always;
    private readonly Rect[] _slots;
    private Point _anchor;
    private double _height;
    private bool Row => _always || _options.Style == CardActionSettings.Expanding;
    private bool Swap => !_always && _options.Style == CardActionSettings.ReplaceLabels;

    internal TaskCardLayout(Button title, IReadOnlyList<UIElement> labels, Border actions, CardActionSettings options, bool always)
    {
        _title = title;
        _text = (TextBlock)title.Content;
        _labels = labels;
        _slots = new Rect[labels.Count];
        _actions = actions;
        _options = options;
        _always = always;

        _text.TextWrapping = TextWrapping.Wrap;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        _text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _text.LineHeight = Math.Ceiling(_text.FontSize * Math.Max(1.4, _text.FontFamily.LineSpacing));
        _text.MaxHeight = 2 * _text.LineHeight;
        _title.Padding = new Thickness(0);
        _title.ToolTip = _text.ToolTip = _text.Text;
        Children.Add(title);
        foreach (var label in labels) Children.Add(label);
        Children.Add(actions);
        if (!Row)
        {
            actions.Background = Ui.Res("CardBrush");
            if (!Swap)
            {
                actions.CornerRadius = new CornerRadius(10);
                actions.Padding = new Thickness(4, 3, 4, 3);
                actions.BorderBrush = Ui.Res("BorderBrush");
                actions.BorderThickness = new Thickness(1);
            }
        }
        actions.Opacity = always ? 1 : 0;
        actions.IsHitTestVisible = always;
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
        _height = y + line;
        // In a narrow pane let the icons wrap from the exact spot where the labels started.
        // With less than two buttons of space, use the full width just below the title instead.
        if (Swap && width - _anchor.X < 90) _anchor = new Point(0, Math.Max(32, size.Height));
        _actions.Measure(Swap ? new Size(width - _anchor.X, double.PositiveInfinity) : limit);
        double rowHeight = Row && _actions.DesiredSize.Height > 0 ? (_actions.DesiredSize.Height + 3) * Reveal : 0;
        return new Size(double.IsInfinity(width) ? Math.Max(used, _actions.DesiredSize.Width) : width, _height + rowHeight);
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
            double next = bottom == _slots.Length ? _height : _slots[bottom].Y;
            for (; i < bottom; i++)
            {
                var rect = _slots[i];
                rect.Y += Math.Max(0, (next - rect.Bottom) / 2);
                _labels[i].Arrange(rect);
            }
        }
        var bar = _actions.DesiredSize;
        var origin = new Point(0, _height + 3);
        if (!Row)
        {
            origin = Swap ? _anchor : new Point(0, _height);
            if (Reveal > 0 && PreferAbove(bar.Height, origin.Y)) origin.Y = -bar.Height;
        }
        _actions.Arrange(new Rect(origin, bar));
        if (Row && !_always)
            _actions.Clip = Reveal >= 1 ? null : new RectangleGeometry(new Rect(0, 0, bar.Width, Math.Max(0, finalSize.Height - origin.Y)));
        return finalSize;
    }

    // Keep the last card's floating toolbar reachable at the scroll viewport edge.
    private bool PreferAbove(double barHeight, double offset)
    {
        bool above = !Swap && _options.Above;
        for (DependencyObject? p = VisualTreeHelper.GetParent(this); p != null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is not ScrollContentPresenter viewport || viewport.ActualHeight <= 0) continue;
            double top = TranslatePoint(new Point(), viewport).Y;
            double below = viewport.ActualHeight - top - offset;
            if (above ? top < barHeight && below > top : below < barHeight && top > below) return !above;
            break;
        }
        return above;
    }

    private Border? _card;
    private DispatcherTimer? _wait;
    private bool _over;
    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(TaskCardLayout),
        new PropertyMetadata(0d, (d, e) => ((TaskCardLayout)d).ShowFraction((double)e.NewValue)));
    private double Reveal => _always ? 1 : (double)GetValue(RevealProperty);

    internal void Watch(Border card)
    {
        if (_always) return;
        _card = card;
        card.MouseEnter += (_, _) => { _over = true; Update(); };
        card.MouseLeave += (_, _) => { _over = false; Update(); };
        card.IsKeyboardFocusWithinChanged += (_, _) => Update();
        card.Unloaded += (_, _) =>
        {
            _wait?.Stop();
            _over = false;
            Change(false, immediate: true);
        };
    }

    private void Update()
    {
        _wait?.Stop();
        bool focused = _card!.IsKeyboardFocusWithin;
        bool show = focused || _over;
        // A keyboard user can tab straight to the next button without waiting for the hover delay.
        int delay = focused ? 0 : show ? _options.ShowDelayMs : _options.HideDelayMs;
        if (delay == 0) { Change(show, focused); return; }
        if (_wait == null)
        {
            _wait = new DispatcherTimer();
            _wait.Tick += (_, _) => { _wait.Stop(); Change(_over || _card.IsKeyboardFocusWithin, immediate: false); };
        }
        _wait.Interval = TimeSpan.FromMilliseconds(delay);
        _wait.Start();
    }

    private void Change(bool show, bool immediate)
    {
        double from = Reveal, to = show ? 1 : 0;
        _actions.IsHitTestVisible = show;
        if (show)
        {
            SetZIndex(_card!, 1);
            InvalidateArrange();
        }
        BeginAnimation(RevealProperty, null);
        SetValue(RevealProperty, to);
        if (!immediate && _options.Fade && SystemParameters.ClientAreaAnimation && from != to)
        {
            double ms = (show ? _options.FadeInMs : _options.FadeOutMs) * Math.Abs(to - from);
            BeginAnimation(RevealProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop });
        }
        else ShowFraction(to);
    }

    private void ShowFraction(double value)
    {
        _actions.Opacity = value;
        if (Swap) foreach (var label in _labels) label.Opacity = 1 - value;
        if (Row) InvalidateMeasure();
        else if (value > 0) InvalidateArrange();
        if (_card != null) SetZIndex(_card, value > 0 ? 1 : 0);
    }
}
