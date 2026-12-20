using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    internal Border DeckTaskCard(Item item, long now, string layout, Button? taskBadge = null, bool asToday = false)
    {
        bool compact = layout == TaskCardLayouts.Compact;
        bool gallery = layout == TaskCardLayouts.Gallery;
        bool small = compact || layout == TaskCardLayouts.Board;
        bool labels = gallery || compact || (layout == TaskCardLayouts.Split && AppState.Current.Settings.SplitGalleryCards);
        var key = DoneFlow.Key(item);
        var check = DeckSelectionCheck(item);
        check.IsEnabled = check.IsEnabled && !DoneFlow.IsBusy(key);
        check.VerticalAlignment = VerticalAlignment.Center;
        check.Margin = new Thickness(0, 0, small ? 8 : 12, 0);

        // The title is still a keyboard-accessible editor link. Its pencil belongs with the other actions.
        var title = WorkspaceUi.Link($"edit-task-{item.Id}", "Edit task " + item.Title,
            item.Title.ReplaceLineEndings(" "), () => EditLatest(item), small ? 14 : 15,
            item.Done || DoneFlow.IsBusy(key), part: TextStyleRules.TaskName, listHex: ListHex(item));
        title.Padding = new Thickness(0, 2, 0, 2);
        title.HorizontalContentAlignment = HorizontalAlignment.Left;
        title.MinWidth = layout == TaskCardLayouts.Board ? 0 : TextLook.Size(compact ? 185 : 224);
        var data = WorkspaceUi.Identify(Ui.Row(check), $"task-data-{item.Id}", "Task details");
        void Field(FrameworkElement field)
        {
            field.VerticalAlignment = VerticalAlignment.Center;
            field.Margin = new Thickness(0, 0, small ? 8 : 12, 0);
            if (field is Button { Content: TextBlock label })
            {
                label.TextWrapping = TextWrapping.NoWrap;
                label.Text = label.Text.ReplaceLineEndings(" ");
            }
            data.Children.Add(field);
        }
        Field(title);
        var parts = Parts(item);
        if (parts.Priority && AppState.Current.Phone.ShowPriority(item.Priority, item.Tab))
        {
            var priority = Ui.PriorityTag(item.Priority) ?? Ui.Tag("Medium", Ui.Res("BlueBrush"), Ui.Res("BlueSoftBrush"));
            priority.Margin = new Thickness(0);
            priority.HorizontalAlignment = HorizontalAlignment.Left;
            Field(new Border { Child = priority, MinWidth = TextLook.Size(62) });
        }

        // A Pending reference can display today's date without changing its real reminder.
        bool returns = item.Done && item.RepeatMode != "OFF";
        bool today = asToday && !returns;
        string due = today ? TaskFind.TodayLabel(now) : Ui.DueText(item.DueAt, item.DueHasTime, now);
        bool showDate = due.Length > 0 && (today || item.Done || parts.DateTime);
        if (showDate)
        {
            bool late = !today && !item.Done && item.DueAt is long at && at < now;
            string ink = late ? "DangerBrush" : item.Done ? "InkSubtleBrush" : "AccentInkBrush";
            var date = DeckItemDetail(item, (returns ? "Returns " : "") + due, "meta", ink);
            var clock = Ui.Glyph(Glyphs.Clock, 13, date.Foreground);
            clock.Margin = new Thickness(0, 0, 5, 0);
            var time = Ui.Row(clock, date);
            if (!small) time.MinWidth = TextLook.Size(118);
            Field(time);
        }
        if (item.Done) Field(Ui.Tag("Done", Ui.Res("SuccessBrush"), Ui.Res("SuccessSoftBrush")));
        foreach (var tag in TagList(item, now, asToday, includePriority: false).OfType<FrameworkElement>())
            Field(tag);
        if (taskBadge != null) Field(taskBadge);
        if (AddedText(item, now) is { Length: > 0 } added)
            Field(DeckItemDetail(item, added, "added", "SuccessBrush"));
        if (!string.IsNullOrWhiteSpace(item.Notes))
        {
            var note = DeckItemDetail(item, item.Notes.Trim().ReplaceLineEndings(" "), showDate ? "note" : "meta", "InkSubtleBrush");
            note.ToolTip = item.Notes;
            Field(new Border
            {
                Child = note, BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1, 0, 0, 0),
                Padding = new Thickness(small ? 8 : 12, 0, 0, 0),
            });
        }

        // Independent strips keep actions reachable even when reading the end of a long note.
        var actions = DoneFlow.Strip(key) ?? DeckTaskActions(item, asToday, small, labels, gallery);
        var controls = new Border
        {
            Child = DeckStrip(actions), BorderThickness = new Thickness(0, compact ? 0 : 1, 0, 0),
            BorderBrush = Ui.Res("BorderBrush"),
            Margin = new Thickness(0, compact ? 3 : 7, 0, 0),
            Padding = new Thickness(0, compact ? 0 : 5, 0, 0),
        };
        var card = WorkspaceUi.Identify(Ui.Card(Ui.Stack(DeckStrip(data), controls)), $"task-card-{item.Id}", item.Title);
        card.CornerRadius = new CornerRadius(compact ? 5 : gallery ? 15 : 11);
        card.Padding = compact ? new Thickness(10, 5, 10, 5) : gallery ? new Thickness(15, 12, 15, 8) : new Thickness(12, 9, 12, 7);
        card.Margin = new Thickness(0, 0, 0, compact ? 3 : 9);
        void Highlight()
        {
            bool selected = check.IsChecked == true;
            card.Background = Ui.Res(selected ? "AccentSoftBrush" : item.Done ? "LayerBrush" : "CardBrush");
            card.BorderBrush = Ui.Res(selected ? "AccentBrush" : item.Personal ? "AccentSoftBrush" : "BorderBrush");
        }
        Highlight();
        check.Checked += (_, _) => Highlight();
        check.Unchecked += (_, _) => Highlight();
        return DoneFlow.Track(card, key);
    }

    private StackPanel DeckTaskActions(Item item, bool asToday, bool small, bool labels, bool gallery)
    {
        var actions = RowActions(item, asToday, deckActions: true);
        actions.Margin = new Thickness(0);
        actions.HorizontalAlignment = HorizontalAlignment.Left;
        if (actions.Children.Count == 0) return actions;

        // Share the original commands with Classic, including busy-state guards, Undo and link checks.
        actions.Children.Insert(1, WorkspaceUi.RowIcon($"task-pencil-{item.Id}", "Edit task " + item.Title, Glyphs.Edit,
            () => EditLatest(item), round: true));
        actions.Children.Insert(actions.Children.Count - 1,
            WorkspaceUi.RowIcon($"task-priority-{item.Id}", "Change priority", "\uE7C1",
                () => SetDeckPriority(new[] { item }), "violet", round: true));
        foreach (var icon in actions.Children.OfType<Button>())
        {
            string id = AutomationProperties.GetAutomationId(icon);
            string? label = id switch
            {
                _ when id == $"task-done-{item.Id}" => "Done",
                _ when id == $"task-active-{item.Id}" => "Reopen",
                _ when labels && id == $"task-pencil-{item.Id}" => "Edit",
                _ when labels && id == $"task-snooze-{item.Id}" => "Snooze",
                _ when labels && id == $"task-today-{item.Id}" => "Today",
                _ when labels && id == $"task-move-{item.Id}" => "Move",
                _ when labels && id == $"task-priority-{item.Id}" => "Priority",
                _ when gallery && id == $"task-delete-{item.Id}" => "Delete",
                _ => null,
            };
            StyleDeckAction(icon, small, icon == actions.Children[0], label);
        }
        return actions;
    }

    private static void StyleDeckAction(Button icon, bool small, bool first, string? label = null)
    {
        bool separate = icon.Margin.Left > 8;
        double side = small ? 28 : 30;
        icon.Margin = new Thickness(first ? 0 : separate ? 12 : 6, 1, 0, 1);
        icon.Height = double.NaN;
        icon.MinHeight = side;
        icon.MinWidth = label is "Done" or "Reopen" ? TextLook.Size(small ? 80 : 86) : side;
        icon.Width = label == null ? side : double.NaN;
        if (icon.Content is not TextBlock glyph) return;

        // Keep the existing action hues and native focus/hover template. The primary action stays solid.
        if (SystemParameters.HighContrast)
        {
            icon.Background = SystemColors.HighlightBrush;
            glyph.Foreground = icon.Foreground = SystemColors.HighlightTextBrush;
        }
        else if (label != "Done" && icon.Background is SolidColorBrush brush)
        {
            icon.Background = DeckListMix(Ui.Res("CardBrush"), brush, Theme.P.Dark ? 0.19 : 0.09);
            glyph.Foreground = icon.Foreground = DeckListInk(brush, icon.Background);
        }
        if (label == null) return;
        icon.Content = null;
        glyph.Margin = new Thickness(0, 0, 6, 0);
        var body = Ui.Row(glyph, Ui.Text(label, 12, FontWeights.SemiBold, icon.Foreground, wrap: false));
        body.Margin = new Thickness(small ? 8 : 10, 3, small ? 8 : 10, 3);
        icon.Content = body;
    }

    private static TextBlock DeckItemDetail(Item item, string text, string part, string ink)
    {
        var block = Ui.Text(text, 12.5, color: TextLook.Meaning(Ui.Res(ink), Ui.Res("InkSubtleBrush")), wrap: false);
        TextLook.Apply(block, TextStyleRules.TaskMeta, 12.5, ListHex(item));
        return WorkspaceUi.Identify(block, $"task-{part}-{item.Id}", text);
    }
}
