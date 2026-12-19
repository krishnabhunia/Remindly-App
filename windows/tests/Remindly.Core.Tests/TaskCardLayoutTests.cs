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
            var data = new RemindlyData { Settings = new AppSettings { Design = design.Code, TaskCardLayout = code, SplitGalleryCards = true } };
            var reopened = DataStore.Heal(Json.Deserialize(Json.Serialize(data))!, 200);
            Assert.Equal(code, reopened.Settings.TaskCardLayout);
            Assert.True(reopened.Settings.SplitGalleryCards);
            Assert.Equal(design.Code, reopened.Settings.Design);
        }
    }

    [Theory]
    [InlineData(TaskLists.LeaveNextDay)]
    [InlineData(TaskLists.LeaveNow)]
    public void Multi_list_snapshot_matches_single_lists_for_legacy_and_linked_tasks(string leave)
    {
        const long now = 1797762600000;
        var lists = new List<TaskList>
        {
            new() { Id = TaskLists.PendingId, Name = TaskLists.PendingName },
            new() { Id = 41, Name = "Project" },
            new() { Id = 42, Name = "Sublist", ParentId = 41 },
            new() { Id = 43, Name = "Empty" },
            new() { Id = 44, Name = "Removed", DeletedAt = now },
        };
        var items = new List<Item>
        {
            new() { Id = 1, Tab = Tab.TASKS, ListId = 42, InPending = true },
            new() { Id = 2, Tab = Tab.TASKS, ListId = 41, Done = true, DoneAt = now, InPending = true },
            new() { Id = 3, Tab = Tab.TASKS, ListId = TaskLists.PendingId },
            new() { Id = 4, Tab = Tab.TASKS, Group = "Project" },
            new() { Id = 5, Tab = Tab.TASKS, ListId = 44 },
            new() { Id = 6, Tab = Tab.TASKS, ListId = 41, DeletedAt = now },
            new() { Id = 7, Tab = Tab.LEARN, ListId = 42, InPending = true },
            new() { Id = 8, Tab = Tab.TASKS, InPending = false },
        };
        var index = TaskLists.IndexMembers(items, lists, now, leave);
        Assert.Equal(5, index.Count);
        Assert.Empty(index[43]);
        Assert.Same(index[42].Single(), index[TaskLists.PendingId].First());
        foreach (var (id, actual) in index)
            Assert.Equal(TaskLists.Members(items, id, lists, now, leave), actual);
    }

    [Fact]
    public void Layout_search_finds_the_tasks_and_lists_setting()
    {
        var entry = SettingsSearch.Entry("cardlayout")!;
        Assert.Equal(SettingsTabs.Tasks, entry.Tab);
        foreach (string query in new[] { "task card layout", "list cards", "item decks", "classic", "split view", "gallery", "compact", "board",
            "colourful split", "combined gallery", "hybrid" })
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
