using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App;

public partial class MainWindow
{
    internal ItemsView VoiceTaskPage => (ItemsView)PageFor(TasksTab);

    internal PreparedVoice PrepareVoiceOpen(VoiceRequest request)
    {
        string target = request.Target.Trim();
        string key = VoiceRequests.Key(target);
        bool explicitList = target.StartsWith("list ", StringComparison.OrdinalIgnoreCase);
        string listName = explicitList ? target[5..].Trim() : target;
        TabItem? page = explicitList ? null : key switch
        {
            "tasks" => TasksTab, "today" => TodayTab, "learn" => LearnTab, "calls" => CallsTab,
            "buy" or "shopping" => BuyTab, "shops" => ShopsTab, "products" => ProductsTab,
            "overview" => OverviewTab, "bin" => BinTab, "about" or "updates" => AboutTab,
            "settings" or "voicesettings" or "typingsettings" => SettingsTab, _ => null,
        };
        long? listId = null;
        if (page == null)
        {
            var lists = TaskLists.Live(AppState.Current.Settings.TaskLists)
                .Where(l => VoiceRequests.Key(l.Name) == VoiceRequests.Key(listName)).ToList();
            if (key is "pending" or "todayspending")
            {
                var pending = TaskLists.Pending(AppState.Current.Settings.TaskLists);
                if (pending != null) lists = new() { pending };
            }
            if (lists.Count != 1) throw new InvalidOperationException(lists.Count == 0
                ? "No page or list with that exact name was found." : "Several lists have that name. No list was guessed.");
            listId = lists[0].Id; page = TasksTab;
        }
        var destination = page;
        return new PreparedVoice
        {
            Preview = VoiceRequests.Preview(request),
            Run = () => NavigateVoice(() =>
            {
                if (HiddenByPhone(destination)) throw new InvalidOperationException("That page is hidden by your phone's settings.");
                if (listId is long id && !TaskLists.Live(AppState.Current.Settings.TaskLists).Any(l => l.Id == id))
                    throw new InvalidOperationException("That list is no longer available.");
                Go(destination);
                if (listId is long list && Page.Content is ItemsView view) view.OpenTaskList(list);
                if (Page.Content is SettingsView settings)
                {
                    if (key == "voicesettings") settings.ShowTab(SettingsTabs.Voice);
                    if (key == "typingsettings") settings.ShowTab(SettingsTabs.Typing);
                }
            }),
        };
    }

    internal PreparedVoice PrepareVoiceSetting(VoiceRequest request) => VoiceSettingsBridge.Prepare(request);
    internal Action OpenVoiceUpdates() => NavigateVoice(() => Go(AboutTab));
    private string VoicePlaceStamp() => (SelectedTab?.Name ?? "") + "/" +
        (Page.Content is ItemsView items ? items.VoiceLocationStamp : Page.Content is SettingsView settings ? settings.CurrentTab : "");

    private Action NavigateVoice(Action navigate)
    {
        var oldTab = SelectedTab;
        object? oldPlace = Page.Content is ItemsView tasks ? tasks.CaptureVoiceTaskPlace() : (Page.Content as IKeepsPlace)?.Place();
        var oldSettings = (Page.Content as SettingsView)?.CurrentTab;
        string mode = _shop ? "SHOP" : "TASK";
        navigate();
        string expected = VoicePlaceStamp();
        return () =>
        {
            if (VoicePlaceStamp() != expected) throw new InvalidOperationException("The page changed again. That later navigation was kept.");
            SetMode(mode);
            if (oldTab != null) Go(oldTab);
            if (oldPlace is ItemsView.VoiceTaskPlace taskPlace && Page.Content is ItemsView restored) restored.RestoreVoiceTaskPlace(taskPlace);
            else if (oldPlace != null && Page.Content is IKeepsPlace keeper) keeper.TakePlace(oldPlace);
            if (oldSettings != null && Page.Content is SettingsView settings) settings.ShowTab(oldSettings);
            (Page.Content as IPage)?.Refresh();
        };
    }
}
