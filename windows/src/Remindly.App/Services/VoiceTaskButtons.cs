using System.Windows.Automation;
using System.Windows.Controls;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

internal static partial class VoiceTasks
{
    internal static VoicePlan? Button(Button button, MainWindow main)
    {
        var state = AppState.Current;
        var page = main.Page.Content;
        bool Available() => button.IsVisible && button.IsEnabled && main.Page.Content == page;
        var id = AutomationProperties.GetAutomationId(button);
        if (id == "quick-buy-add" && page is BuyView buy && buy.OpenListId is long listId)
        {
            var list = state.List(listId);
            if (list == null && listId != ShopLists.UnsortedListId)
                return VoicePlan.Error("That shopping list is unavailable.");
            TextBox? Input() => main.Page.Content == buy && buy.OpenListId == listId ? buy.VoiceInputBox : null;
            var draft = Input()?.Text ?? "";
            if (string.IsNullOrWhiteSpace(draft)) return VoicePlan.Error("Enter the item first.");
            var item = BuyView.QuickItem(state, list, draft.Trim());
            Shop? UsualShop() => state.Shops.FirstOrDefault(s => s.Id == list?.UsualShopId);
            var shop = UsualShop();
            var plan = Edit(state, $"Add “{item.Title}” to {list?.Name ?? "Unsorted"}",
                new VoiceTasksChange(state.Data, [item]), guard: () =>
                    Available() && Input()?.Text == draft && state.List(listId) == list && UsualShop() == shop);
            return WithDraft(plan, draft, Input);
        }

        if (page is not ItemsView view) return null;
        var location = view.CurrentLocation;
        bool SameView() => main.Page.Content == view && location == view.CurrentLocation;
        if (id == "board-move-today" && button.Tag is Item[] items)
        {
            var now = state.Now;
            var minute = state.Phone.DueMinuteOfDay;
            return Edit(state, $"Move {items.Length} overdue items to today",
                new VoiceTasksChange(state.Data, items.Select(i => DesktopViews.MoveToTodayAt(i, now, minute))),
                guard: () => Available() && SameView() && state.Phone.TabVisible(view.VoiceTab) &&
                    state.Phone.DueMinuteOfDay == minute && Clock.LocalDate(now) == Clock.LocalDate(state.Now) &&
                    items.All(i => state.Item(i.Id) == i));
        }
        if (id == "recursive-reset-now" && location.IsInsideList)
        {
            var list = TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == location.ListId);
            if (list == null) return VoicePlan.Error("This list is no longer available.");
            var plan = ListEdit(state, list, new VoiceTaskRequest(VoiceTaskAction.Reset, list.Name), s => s);
            return plan with { Apply = () => Available() && SameView() ? plan.Apply() : null };
        }
        if (id != "quick-task-add") return null;
        var selected = view.QuickVoiceList;
        TextBox? Box() => SameView() && view.QuickVoiceList == selected ? view.VoiceInputBox : null;
        var raw = view.VoiceInputBox.Text;
        var title = raw.Trim();
        if (title.Length == 0) return VoicePlan.Error("Enter a title first.");
        bool Unchanged() => Available() && Box()?.Text == raw;
        if (view.VoiceTab == Tab.TASKS)
        {
            // The button submits existing text verbatim, even when it resembles a spoken command.
            var target = selected ?? TaskLists.Pending(state.Settings.TaskLists)?.Id ?? TaskLists.PendingId;
            var command = new VoiceCommand(VoiceKind.Add, "", title, target);
            return WithDraft(Add(state, command, VoiceMode.Add, selected, s => s, Unchanged), raw, Box);
        }
        if (view.VoiceTab != Tab.LEARN) return null;
        bool Duplicate() => ItemRules.DupActiveMatch(state.Data.Items, Tab.LEARN, title);
        bool duplicate = Duplicate();
        var learn = state.WithNewDue(state.NewItem(Tab.LEARN, title));
        return WithDraft(Edit(state, $"Add “{title}” to Learn", new VoiceTasksChange(state.Data, [learn]),
            duplicate ? $"“{title}” is already on your Learn list. Add it again?" : null,
            () => Unchanged() && state.Phone.ShowLearn && (duplicate || !Duplicate())), raw, Box);
    }

    private static VoicePlan WithDraft(VoicePlan plan, string draft, Func<TextBox?> current)
    {
        Func<bool>? Apply()
        {
            var undo = plan.Apply();
            if (undo == null) return null;
            if (current() is { } box && box.Text == draft) box.Clear();
            return () =>
            {
                // Buy rebuilds its composer on refresh, even after navigating to a different list.
                var buy = App.Current.Main.Page.Content as BuyView;
                var shoppingList = buy?.OpenListId;
                var typing = buy?.VoiceInputBox?.Text;
                bool restoreDraft = current()?.Text == "";
                if (!undo()) return false;
                if (!string.IsNullOrEmpty(typing) && buy?.OpenListId == shoppingList &&
                    buy?.VoiceInputBox is { Text.Length: 0 } input) input.Text = typing;
                if (restoreDraft && current() is { Text.Length: 0 } live) live.Text = draft;
                return true;
            };
        }
        return plan with { Apply = Apply, ReplaceText = null };
    }
}
