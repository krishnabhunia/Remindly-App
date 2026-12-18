using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

internal sealed partial class VoiceController
{
    private VoicePlan Search(string query) => TaskView($"Search for “{query}”", v => v.VoiceSearch(query));

    private VoicePlan TaskView(string label, Action<ItemsView> change, Func<bool>? available = null)
    {
        if (!AppState.Current.Phone.ShowTasks) return VoicePlan.Error("Tasks is hidden by phone settings.");
        return PagePlan(label, _main.TasksTab, change: change, available: available);
    }

    private VoicePlan PagePlan(string label, TabItem page, string? tab = null,
        Action<ItemsView>? change = null, Func<bool>? available = null)
    {
        var before = _main.SelectedTab;
        var mode = _main.IsShop;
        var settings = (_main.Page.Content as SettingsView)?.CurrentTab;
        return new VoicePlan(label, () =>
        {
            if (_main.SelectedTab != before || _main.IsShop != mode || available?.Invoke() == false ||
                (page == _main.TasksTab && !AppState.Current.Phone.ShowTasks)) return null;
            _main.Go(page);
            if (tab != null && _main.Page.Content is SettingsView view) view.ShowTab(tab);
            Func<bool>? restore = change == null ? null : _main.VoiceTasksPage.ChangeView(change);
            var after = _main.SelectedTab;
            var nextTab = (_main.Page.Content as SettingsView)?.CurrentTab;
            return () =>
            {
                if (before == null || after != _main.SelectedTab ||
                    nextTab != (_main.Page.Content as SettingsView)?.CurrentTab || restore?.Invoke() == false) return false;
                if (mode != _main.IsShop) _main.ToggleMode();
                _main.Go(before);
                if (settings != null && _main.Page.Content is SettingsView previous) previous.ShowTab(settings);
                return true;
            };
        });
    }

    private VoicePlan? Navigate(string sentence)
    {
        var words = VoicePreferences.Words(sentence);
        if (words.StartsWith("sort ") || words.StartsWith("filter ") || words.StartsWith("reverse ") ||
            words.StartsWith("show ") || words.StartsWith("clear ") || words is "back" or "go back" or "lists only" or "tasks only")
        {
            if (_main.VoiceTasksPage.ViewCommand(words) is { } change)
                return TaskView("Will " + words, change);
        }
        var verb = new[] { "open ", "go to ", "show ", "switch to " }.FirstOrDefault(v => words.StartsWith(v));
        if (verb == null) return null;
        var name = words[verb.Length..];
        if (name is "all tasks" or "lists" or "task lists")
            return TaskView("Open " + name, v => { if (name == "all tasks") v.ShowAllTasks(); else v.ShowTaskLists(); });
        var page = name switch
        {
            "tasks" => _main.TasksTab, "settings" => _main.SettingsTab, "about" or "updates" => _main.AboutTab,
            "bin" or "trash" => _main.BinTab, "shopping" or "buy" => _main.BuyTab, "shops" => _main.ShopsTab,
            "products" => _main.ProductsTab, "calls" => _main.CallsTab, "learn" => _main.LearnTab,
            "today" when _main.Design == Designs.Hub => _main.TodayTab,
            "overview" when _main.Design == Designs.Hub => _main.OverviewTab,
            _ => null
        };
        var phone = AppState.Current.Phone;
        if (page == _main.LearnTab && !phone.ShowLearn || page == _main.CallsTab && !phone.ShowCalls ||
            page == _main.TasksTab && !phone.ShowTasks) return VoicePlan.Error("That page is hidden by phone settings.");
        if (page != null) return PagePlan("Open " + name, page);
        var section = name.Replace("settings and show ", "").Replace("settings ", "").Replace(" settings", "");
        var tab = SettingsTabs.For(_main.Design).FirstOrDefault(t => VoicePreferences.Words(t.Label) == section ||
            t.Code.ToLowerInvariant() == section && section != "tasks");
        if (tab != null) return PagePlan("Open Settings → " + tab.Label, _main.SettingsTab, tab.Code);
        var lists = TaskLists.Live(Preferences.TaskLists);
        var matched = lists.Where(l => VoicePreferences.Words(l.Name) == name).ToList();
        if (matched.Count == 0)
        {
            var list = name.StartsWith("list ") ? name[5..] : name.EndsWith(" list") ? name[..^5] : name;
            matched = lists.Where(l => VoicePreferences.Words(l.Name) == list).ToList();
        }
        VoicePlan Open(TaskList l) => TaskView("Open list “" + l.Name + "”", v => v.OpenTaskList(l.Id),
            () => TaskLists.Live(Preferences.TaskLists).Any(x => x.Id == l.Id && x.Name == l.Name));
        if (matched.Count == 1) return Open(matched[0]);
        if (matched.Count > 1) return new("Which list?", () => null, Choices:
            matched.Select((l, i) => Open(l) with { Summary = $"{i + 1}. {l.Name} · {TaskLists.Members(AppState.Current.Data.Items, l.Id, lists).Count} tasks" }).ToList());
        if (name is "todays pending" or "todays pending list") return TaskView("Open Today’s Pending", v => v.OpenTaskList(ItemsView.PendingListId()));
        return null;
    }

    private static VoicePlan? Guard(VoicePlan? plan, Func<bool> valid) => plan == null ? null :
        plan with { Apply = () => valid() ? plan.Apply() : null,
            Choices = plan.Choices?.Select(p => Guard(p, valid)!).ToArray() };

    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T element) yield return element;
            else foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static IEnumerable<Button> Buttons(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Button button) { if (button.IsVisible && button.IsEnabled) yield return button; }
            else foreach (var nested in Buttons(child)) yield return nested;
        }
    }

    // Only invoke a uniquely identified live control. Never use raw speech as a command or executable path.
    private VoicePlan? ButtonPlan(string sentence)
    {
        string label = VoicePreferences.Words(sentence);
        if (label is "share this list" or "share list" && _main.SelectedTab == _main.TasksTab &&
            _main.Page.Content is ItemsView { CurrentLocation.IsInsideList: true } tasks)
        {
            var current = tasks.CurrentLocation;
            return OpenFlow("Open Share for this list", () => TaskShareWindow.OpenFor(tasks.ShareSource, TaskShareScope.All),
                () => tasks == _main.Page.Content && current == tasks.CurrentLocation);
        }
        var prefix = new[] { "press ", "click ", "open " }.FirstOrDefault(p => label.StartsWith(p));
        if (prefix != null) label = label[prefix.Length..];
        if (label.Length == 0) return null;
        if (prefix is "press " or "click ")
        {
            if (VoiceSettings.Resolve(label, _main) is { } setting) return setting;
            if (label is "empty bin" or "restore all") return VoiceTasks.Resolve(label, VoiceMode.Command, null);
        }
        if (label is "voice" or "voice command" || label.Contains("microphone")) return null;
        if (prefix is "press " or "click " && Navigate("open " + label) is { } navigation) return navigation;
        static string Clean(string? name) => VoicePreferences.Words((name ?? "").Trim(' ', '+', '…', '.', '▾', ' '));
        bool Matches(Button b) => Clean(AutomationProperties.GetName(b)) == label ||
            Clean(b.Content as string) == label || Clean(b.ToolTip as string) == label;
        var hits = Buttons(_main.ShellHost).Where(Matches).Take(2).ToList();
        if (hits.Count == 0) return null;
        if (hits.Count > 1) return VoicePlan.Error("Several actions have that name. Say the task or list name too.");
        var button = hits[0];
        var id = AutomationProperties.GetAutomationId(button);
        if (id.StartsWith("voice-")) return null;
        if (VoiceTasks.Button(button, _main) is { } bound) return bound;
        if (id == "dictionary-add" && _main.Page.Content is SettingsView settings)
        {
            var input = Descendants<TextBox>(settings).FirstOrDefault(t => AutomationProperties.GetAutomationId(t) == "dictionary-word");
            var draft = input?.Text.Trim();
            if (input == null || !PersonalDictionary.Valid(draft)) return VoicePlan.Error("Enter a word first.");
            return Guard(VoiceSettings.Resolve($"Add {draft} to my dictionary", _main),
                () => input.IsVisible && input.Text.Trim() == draft && button.IsEnabled);
        }
        if (id == "dictionary-remove")
            return VoiceSettings.Resolve(AutomationProperties.GetName(button) + " from dictionary", _main);
        if (id == "quick-task-add") return VoicePlan.Error("Open Tasks to add a task by voice.");
        var name = Clean(AutomationProperties.GetName(button)) + " " + Clean(button.Content as string) + " " + label;
        if (new[] { "delete", "empty bin", "sign out", "log out", "update to", "downgrade", "remove profile", "install" }.Any(name.Contains))
            return VoicePlan.Error("Say the full command and its target to preview this action.");
        // Unknown writes must never bypass the typed handlers (or run on a different live selection).
        if (label is not ("new task" or "new list" or "new learning item" or "more" or "sort" or "filter" or
            "share" or "info" or "about" or "release notes" or "version history" or "whats new" or "back" or
            "sign in with google" or "account / setup" or "manage profiles" or "backup" or "import" or "export")
            && !new[] { "edit ", "open ", "more options for ", "new ", "show ", "choose " }.Any(label.StartsWith))
            return VoicePlan.Error("Say the action and the task, list or setting name to preview the change.");
        return OpenFlow("Press “" + label + "”", () =>
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }, () => button.IsVisible && button.IsEnabled && Matches(button) && Buttons(_main.ShellHost).Contains(button));
    }

    private VoicePlan OpenFlow(string label, Action open, Func<bool> available) => new(label, () =>
    {
        if (!available()) return null;
        var windows = Application.Current.Windows.OfType<Window>().ToHashSet();
        var previous = _main.SelectedTab;
        open();
        var opened = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => !windows.Contains(w));
        var after = _main.SelectedTab;
        return () =>
        {
            if (opened?.IsVisible == true) { opened.Close(); return !opened.IsVisible; }
            if (previous != null && after != previous && _main.SelectedTab == after) { _main.Go(previous); return true; }
            return false;
        };
    });
}
