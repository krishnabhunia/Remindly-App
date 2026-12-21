using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// A shared action row for task cards and the open list heading. Floating and replacement bars
/// stay in the same visual tree for pointer travel and keyboard navigation, without reserving height.
/// </summary>
internal sealed class ActionRowLayout : Panel
{
    private readonly FrameworkElement _content;
    private readonly IReadOnlyList<UIElement> _labels;
    private readonly Func<Point> _labelOrigin;
    private readonly Border _actions;
    private CardActionSettings _options = new();
    private bool _always, _available;
    private bool Row => _always || _options.Style == CardActionSettings.Expanding;
    private bool Swap => !_always && _options.Style == CardActionSettings.ReplaceLabels;

    internal ActionRowLayout(FrameworkElement content, IReadOnlyList<UIElement> labels, Func<Point> labelOrigin, Border actions)
    {
        _content = content;
        _labels = labels;
        _labelOrigin = labelOrigin;
        _actions = actions;
        _actions.Visibility = Visibility.Collapsed;
        Children.Add(content);
        Children.Add(actions);
    }

    // The list heading survives navigation to Settings and back. Refresh it without subscribing
    // to the same input events again, and cancel any delayed popup when leaving an open list.
    internal void Configure(AppSettings settings, bool available, bool forceVisible = false)
    {
        var options = CardActionSettings.Normalize(settings.CardActions);
        bool always = forceVisible || ActionIconModes.Normalize(settings.ActionIcons) == ActionIconModes.Always;
        if (_available == available && _always == always && _options == options) return;
        _wait?.Stop();
        BeginAnimation(RevealProperty, null);
        if (Swap) foreach (var label in _labels) label.Opacity = 1;
        _options = options;
        _available = available;
        _always = always;
        bool floating = !Row && !Swap;
        _actions.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        _actions.Background = Row ? null : Ui.Res("CardBrush");
        _actions.CornerRadius = new CornerRadius(floating ? 10 : 0);
        _actions.Padding = floating ? new Thickness(4, 3, 4, 3) : new Thickness(0);
        _actions.BorderBrush = floating ? Ui.Res("BorderBrush") : null;
        _actions.BorderThickness = new Thickness(floating ? 1 : 0);
        _actions.Clip = null;
        Change(available && always, immediate: true);
        InvalidateMeasure();
        if (_owner != null && available && !always)
        {
            _over = _owner.IsMouseOver;
            if (_over || _owner.IsKeyboardFocusWithin) Update();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var limit = new Size(availableSize.Width, double.PositiveInfinity);
        _content.Measure(limit);
        var size = _content.DesiredSize;
        if (!_available) return size;
        _actions.Measure(Swap ? new Size(Math.Max(0, limit.Width - _labelOrigin().X), limit.Height) : limit);
        var bar = _actions.DesiredSize;
        double extra = Row && bar.Height > 0 ? (bar.Height + 3) * Reveal : 0;
        return new Size(Math.Max(size.Width, bar.Width), size.Height + extra);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double height = _content.DesiredSize.Height;
        _content.Arrange(new Rect(0, 0, finalSize.Width, height));
        if (!_available) return finalSize;
        var bar = _actions.DesiredSize;
        var origin = new Point(0, height + 3);
        if (!Row)
        {
            origin = Swap ? _labelOrigin() : new Point(0, height);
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

    private FrameworkElement? _owner;
    private DispatcherTimer? _wait;
    private bool _over;
    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(ActionRowLayout),
        new PropertyMetadata(0d, (d, e) => ((ActionRowLayout)d).ShowFraction((double)e.NewValue)));
    private double Reveal => _always ? 1 : (double)GetValue(RevealProperty);

    internal void Watch(FrameworkElement owner)
    {
        _owner = owner;
        owner.MouseEnter += (_, _) => { _over = true; Update(); };
        owner.MouseLeave += (_, _) => { _over = false; Update(); };
        owner.IsKeyboardFocusWithinChanged += (_, _) => Update();
        owner.Unloaded += (_, _) =>
        {
            _wait?.Stop();
            _over = false;
            if (!_always) Change(false, immediate: true);
        };
    }

    private void Update()
    {
        if (!_available || _always) return;
        _wait?.Stop();
        bool focused = _owner!.IsKeyboardFocusWithin;
        bool show = focused || _over;
        // A keyboard user can tab straight to the next button without waiting for the hover delay.
        int delay = focused ? 0 : show ? _options.ShowDelayMs : _options.HideDelayMs;
        if (delay == 0) { Change(show, focused); return; }
        if (_wait == null)
        {
            _wait = new DispatcherTimer();
            _wait.Tick += (_, _) => { _wait.Stop(); Change(_over || _owner.IsKeyboardFocusWithin, immediate: false); };
        }
        _wait.Interval = TimeSpan.FromMilliseconds(delay);
        _wait.Start();
    }

    private void Change(bool show, bool immediate)
    {
        double from = Reveal, to = show ? 1 : 0;
        _actions.IsHitTestVisible = show;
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
        if (_owner != null) SetZIndex(_owner, !Row && value > 0 ? 1 : 0);
    }
}
