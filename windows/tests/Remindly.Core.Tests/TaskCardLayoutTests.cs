using System.Text.Json.Nodes;
using Remindly.Core;
using Remindly.Core.Sync;
using Xunit;

namespace Remindly.Core.Tests;

public class TaskCardLayoutTests
{
    [Fact]
    public void Existing_profiles_and_unknown_layouts_keep_their_original_views()
    {
        Assert.Equal(TaskCardLayouts.Classic, new AppSettings().TaskCardLayout);
        Assert.Equal(TaskCardLayouts.Classic, Json.Deserialize("""{"settings":{}}""")!.Settings.TaskCardLayout);
        foreach (string? value in new string?[] { null, "", "  ", "newer-layout" })
            Assert.Equal(TaskCardLayouts.Classic, TaskCardLayouts.Normalize(value));

        var data = Json.Deserialize("""{"settings":{"taskCardLayout":null}}""")!;
        Assert.Equal(TaskCardLayouts.Classic, DataStore.Heal(data, 200).Settings.TaskCardLayout);
    }

    [Fact]
    public void All_five_choices_survive_reopening_independently_of_the_app_design()
    {
        Assert.Equal(new[] { "classic", "split", "gallery", "compact", "board" },
            TaskCardLayouts.Choices.Select(c => c.Code));
        foreach (var design in Designs.All)
        foreach (var (code, label, hint) in TaskCardLayouts.Choices)
        {
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.False(string.IsNullOrWhiteSpace(hint));
            Assert.Equal(code, TaskCardLayouts.Normalize(" " + code.ToUpperInvariant() + " "));
            var data = new RemindlyData { Settings = new AppSettings { Design = design.Code, TaskCardLayout = code } };
            var reopened = DataStore.Heal(Json.Deserialize(Json.Serialize(data))!, 200);
            Assert.Equal(code, reopened.Settings.TaskCardLayout);
            Assert.Equal(design.Code, reopened.Settings.Design);
        }
    }

    [Fact]
    public void Layout_search_finds_the_tasks_and_lists_setting()
    {
        var entry = SettingsSearch.Entry("cardlayout")!;
        Assert.Equal(SettingsTabs.Tasks, entry.Tab);
        foreach (string query in new[] { "task card layout", "list cards", "item decks", "classic", "split view", "gallery", "compact", "board" })
            Assert.Contains(SettingsSearch.Find(query), h => h.Entry.Id == entry.Id);
    }

    [Fact]
    public void Sync_and_import_keep_the_windows_profile_layout_local()
    {
        var data = new RemindlyData { Settings = new AppSettings
        {
            TaskCardLayout = TaskCardLayouts.Gallery,
            TaskLists = new() { new TaskList { Id = 42, Name = "Work", CreatedAt = 100, UpdatedAt = 100 } },
        } };
        var remote = new CloudDocument("app", """{"settingsUpdatedAt":50,"taskLists":[],"shopLists":[]}""", 50, 71);
        var plan = CloudListSettings.Reconcile(remote, data.Settings, 200);
        Assert.False(JsonNode.Parse(plan.Upload!.Json)!.AsObject().ContainsKey("taskCardLayout"));
        DataStore.MergeInto(data, new RemindlyData { Settings = plan.Incoming }, 200);
        Assert.Equal(TaskCardLayouts.Gallery, data.Settings.TaskCardLayout);

        var other = new RemindlyData { Settings = new AppSettings { TaskCardLayout = TaskCardLayouts.Compact } };
        DataStore.MergeInto(data, other, 300);
        Assert.Equal(TaskCardLayouts.Gallery, data.Settings.TaskCardLayout);
    }
}
