using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    // Keep the real task editor, countdown, reminder actions and card-detail preferences in every deck.
    internal static Border DeckTaskCard(Item item, long now, string layout, Button? taskBadge = null, bool asToday = false)
    {
        bool compact = layout == TaskCardLayouts.Compact;
        bool gallery = layout == TaskCardLayouts.Gallery;
        bool board = layout == TaskCardLayouts.Board;
        bool split = layout == TaskCardLayouts.Split;
        var key = DoneFlow.Key(item);
        var check = CompletionCheck(item);
        if (!compact && !SystemParameters.HighContrast)
        {
            check.Template = DeckItemCircle.Value;
            check.LayoutTransform = Transform.Identity;
            check.Width = check.Height = 20;
            check.VerticalAlignment = VerticalAlignment.Top;
            check.Margin = new Thickness(0, 3, 10, 0);
        }

        var name = TitleButton(item, compact || item.Done ? 14 : gallery ? 17 : 15);
        var heading = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(name);
        var title = Ui.Stack(heading);
        title.VerticalAlignment = VerticalAlignment.Center;
        var details = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var tags = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        // Pending is a reference. Its display date must never change the underlying reminder or its time.
        bool returns = item.Done && item.RepeatMode != "OFF";
        bool today = asToday && !returns;
        string due = today ? TaskFind.TodayLabel(now) : Ui.DueText(item.DueAt, item.DueHasTime, now);
        bool showDate = due.Length > 0 && (today || item.Done || Parts(item).DateTime);
        if (showDate)
        {
            bool late = !today && !item.Done && item.DueAt is long at && at < now;
            var ink = late ? "DangerBrush" : item.Done ? "InkSubtleBrush" : "AccentInkBrush";
            var date = DeckItemDetail(item, (returns ? "Returns " : "") + due, "meta", ink);
            var clock = Ui.Glyph(Glyphs.Clock, 13, date.Foreground);
            clock.Margin = new Thickness(1, 0, 5, 0);
            var when = Ui.Columns("Auto,*", clock, date);
            when.Margin = new Thickness(0, 2, 10, 2);
            details.Children.Add(when);
        }
        if (taskBadge != null) details.Children.Add(taskBadge);
        if (AddedText(item, now) is { Length: > 0 } added)
        {
            var stamp = DeckItemDetail(item, added, "added", "SuccessBrush");
            stamp.Margin = new Thickness(1, 2, 8, 2);
            details.Children.Add(stamp);
        }
        if (!string.IsNullOrWhiteSpace(item.Notes))
        {
            // The full note is available via the editor and tooltip even on a dense row.
            var note = DeckItemDetail(item, item.Notes.Trim().ReplaceLineEndings(" "), showDate ? "note" : "meta", "InkSubtleBrush");
            note.ToolTip = item.Notes;
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            note.LineHeight = note.FontSize * 1.45;
            note.MaxHeight = note.LineHeight * (gallery ? 3 : 1);
            note.Margin = new Thickness(2, gallery ? 4 : 0, 6, 0);
            title.Children.Add(note);
        }

        // The same icon commands are used on all four shells. Keep their IDs, order and keyboard focus
        // behaviour, but allow the final icons to flow onto a second line on narrow cards.
        var actions = RowActions(item, asToday, deckActions: true);
        actions.Margin = new Thickness(0);
        actions.HorizontalAlignment = WorkspaceUi.Side;
        var icons = new WrapPanel();
        var buttons = actions.Children.OfType<Button>().ToArray();
        actions.Children.Clear();
        actions.Orientation = Orientation.Vertical;
        foreach (var icon in buttons)
        {
            icon.Width = icon.Height = icon.MinWidth = compact || board ? 28 : 30;
            icon.Margin = new Thickness(icon.Margin.Left > 8 ? 10 : 2, 2, 2, 2);
            icons.Children.Add(icon);
        }
        actions.Children.Add(icons);
        FrameworkElement controls = actions;
        if (DoneFlow.Strip(key) is { } undo)
        {
            // At large text scales the Undo button must remain reachable even in a narrow Board column.
            controls = new ScrollViewer
            {
                Content = undo, Focusable = false, HorizontalAlignment = WorkspaceUi.Side,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
        }

        var labelHost = split ? heading : compact ? tags : details;
        foreach (var tag in TagList(item, now, asToday))
        {
            if (tag is Border { Child: TextBlock label }) label.TextWrapping = TextWrapping.Wrap;
            labelHost.Children.Add(tag);
        }

        var first = Ui.Columns("Auto,*", check, title);
        var info = new Border { Child = details, VerticalAlignment = VerticalAlignment.Center };
        if (gallery && details.Children.Count > 0)
        {
            info.BorderThickness = new Thickness(0, 1, 0, 0);
            info.BorderBrush = Ui.Res("BorderBrush");
            info.Margin = new Thickness(0, 10, 0, 0);
            info.Padding = new Thickness(0, 7, 0, 0);
        }
        if (tags.Children.Count > 0) tags.Margin = new Thickness(0, 3, 0, 2);
        if (!compact && !gallery) info.Margin = new Thickness(check.Visibility == Visibility.Visible ? 32 : 2, 2, 0, 0);

        // Compact uses aligned columns on wide screens. The same controls stack when the window shrinks.
        // Split reserves the right edge only when that side was chosen, keeping the title readable.
        var grid = Ui.Columns("*,0,0,0", first, info, tags, controls);
        for (int i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (split && !WorkspaceUi.ButtonsRight)
        {
            // Let the icons and Undo follow the title on the left, wrapping only as needed.
            grid.Children.Remove(controls);
            heading.Children.Insert(1, controls);
        }
        void ArrangeParts(bool wide)
        {
            bool columns = compact && wide;
            grid.ColumnDefinitions[1].Width = columns ? new GridLength(0.8, GridUnitType.Star) : new GridLength(0);
            grid.ColumnDefinitions[2].Width = columns ? new GridLength(0.8, GridUnitType.Star) : new GridLength(0);
            grid.ColumnDefinitions[3].Width = columns ? new GridLength(240) : wide ? GridLength.Auto : new GridLength(0);
            Grid.SetColumn(info, columns ? 1 : 0);
            Grid.SetRow(info, columns ? 0 : 1);
            Grid.SetColumn(tags, columns ? 2 : 0);
            Grid.SetRow(tags, columns ? 0 : 2);
            Grid.SetColumn(controls, wide ? 3 : 0);
            Grid.SetRow(controls, wide ? 0 : 3);
            Grid.SetRowSpan(controls, wide ? 3 : 1);
        }
        ArrangeParts(false);
        if (compact || (split && WorkspaceUi.ButtonsRight))
        {
            double threshold = (compact ? 820 : 610) * Math.Max(1, TextLook.Size(14) / 14);
            grid.SizeChanged += (_, e) =>
            {
                if (e.WidthChanged && (e.NewSize.Width >= threshold) != (e.PreviousSize.Width >= threshold))
                    ArrangeParts(e.NewSize.Width >= threshold);
            };
        }
        var card = WorkspaceUi.Identify(Ui.Card(grid), $"task-card-{item.Id}", item.Title);
        card.CornerRadius = new CornerRadius(compact ? 5 : gallery ? 15 : 11);
        card.Padding = compact ? new Thickness(10, 5, 8, 5) : gallery ? new Thickness(17, 14, 17, 12) : new Thickness(13, 11, 13, 9);
        card.Margin = new Thickness(0, 0, 0, compact ? 3 : 9);
        if (item.Done) card.Background = Ui.Res("LayerBrush");
        if (item.Personal) card.BorderBrush = Ui.Res("AccentSoftBrush");
        if (ReferenceEquals(controls, actions)) WorkspaceUi.WatchActionVisibility(card, actions);
        return DoneFlow.Track(card, key);
    }

    private static TextBlock DeckItemDetail(Item item, string text, string part, string ink)
    {
        var block = Ui.Text(text, 12.5, color: TextLook.Meaning(Ui.Res(ink), Ui.Res("InkSubtleBrush")));
        TextLook.Apply(block, TextStyleRules.TaskMeta, 12.5, ListHex(item));
        return WorkspaceUi.Identify(block, $"task-{part}-{item.Id}", text);
    }

    // Keep the native CheckBox semantics (Space, automation, focus and countdown cancellation).
    private static readonly Lazy<ControlTemplate> DeckItemCircle = new(() =>
    {
        var ring = new FrameworkElementFactory(typeof(Border), "Ring");
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        ring.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        ring.SetResourceReference(Border.BorderBrushProperty, "InkHintBrush");
        var tick = new FrameworkElementFactory(typeof(TextBlock), "Tick");
        tick.SetValue(TextBlock.TextProperty, Glyphs.Check);
        tick.SetValue(TextBlock.FontFamilyProperty, Ui.IconFont);
        tick.SetValue(TextBlock.FontSizeProperty, 12d);
        tick.SetResourceReference(TextBlock.ForegroundProperty, "CardBrush");
        tick.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        tick.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        tick.SetValue(UIElement.VisibilityProperty, Visibility.Hidden);
        ring.AppendChild(tick);
        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = ring };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "Ring"));
        var done = new Trigger { Property = CheckBox.IsCheckedProperty, Value = true };
        done.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SuccessBrush"), "Ring"));
        done.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("SuccessBrush"), "Ring"));
        done.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Tick"));
        template.Triggers.Add(hover);
        template.Triggers.Add(done);
        return template;
    });
}
