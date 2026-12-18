using Remindly.Core;
using Xunit;
using static Remindly.Core.VoiceTasksGrammar;
using Op = Remindly.Core.VoiceTaskAction;

namespace Remindly.Core.Tests;

public sealed class VoiceTasksTests
{
    private static readonly TaskList Home = new() { Id = 5, Name = "Home", UpdatedAt = 100 };
    private static readonly TaskList Work = new() { Id = 6, Name = "Work" };
    private static readonly Item Rent = new() { Id = 8, Title = "Pay rent", ListId = 5, Group = "Home",
        Tab = Tab.TASKS, UpdatedAt = 100, DueAt = 100, SnoozedUntil = 300, RepeatMode = "DAILY", RepeatDays = [1, 3] };
    private static RemindlyData Profile() => new()
    {
        Items = [Rent],
        Settings = new AppSettings { TaskLists = [Home, Work], CloudSyncSetupComplete = true, CloudLinkedUid = "A" }
    };

    [Theory]
    [InlineData("Mark Pay rent in Home done.", Op.Done, "Pay rent in Home", "")]
    [InlineData("Mark Pay rent as active", Op.Active, "Pay rent", "")]
    [InlineData("Set Pay rent to tomorrow at nine AM", Op.Date, "Pay rent", "tomorrow at nine AM")]
    [InlineData("Remove the date from Pay rent", Op.ClearDate, "Pay rent", "")]
    [InlineData("Snooze Pay rent for ten minutes", Op.Snooze, "Pay rent", "ten minutes")]
    [InlineData("Rename Pay rent to Pay April rent", Op.Rename, "Pay rent", "Pay April rent")]
    [InlineData("Edit Pay rent", Op.EditTask, "Pay rent", "")]
    [InlineData("Edit list Home", Op.EditList, "Home", "")]
    [InlineData("Share Home", Op.Share, "Home", "")]
    [InlineData("Copy Home list", Op.Copy, "Home", "")]
    [InlineData("Copy this list", Op.Copy, "this list", "")]
    [InlineData("Set notes for Pay rent to call Sam", Op.Notes, "Pay rent", "call Sam")]
    [InlineData("Move Buy milk to Home", Op.Move, "Buy milk", "Home")]
    [InlineData("Move Pay rent to today", Op.Date, "Pay rent", "today")]
    [InlineData("Delete Pay rent", Op.Delete, "Pay rent", "")]
    [InlineData("Delete list Home", Op.DeleteList, "Home", "")]
    [InlineData("Delete list Home forever", Op.Forever, "list Home", "")]
    [InlineData("Delete forever Buy milk", Op.Forever, "Buy milk", "")]
    [InlineData("Restore list Home from the Bin", Op.Restore, "list Home", "")]
    [InlineData("Restore all", Op.RestoreAll, "", "")]
    [InlineData("Empty the Bin", Op.Empty, "", "")]
    [InlineData("Set colour of Home to red", Op.Colour, "Home", "red")]
    [InlineData("Create a normal list called Travel", Op.NewList, "Travel", "")]
    [InlineData("Create a recursive list called Walks every day at six AM", Op.NewRecursive, "Walks every day at six AM", "")]
    [InlineData("Reset Walks now", Op.Reset, "Walks", "")]
    [InlineData("Pin Home", Op.Pin, "Home", "")]
    [InlineData("Duplicate Home", Op.Duplicate, "Home", "")]
    [InlineData("Make Home recursive every day at midnight", Op.Cycle, "Home", "recursive every day at midnight")]
    public void Intent_and_operands_are_separate(string spoken, Op action, string target, string value) =>
        Assert.Equal(new VoiceTaskRequest(action, target, value), Parse(spoken));

    [Theory]
    [InlineData("Do not empty the bin")]
    [InlineData("Delete")]
    [InlineData("Find delete forever")]
    [InlineData("Add buy milk")]
    public void Unrecognized_commands_are_not_actions(string text) => Assert.Null(Parse(text));

    [Fact]
    public void Explicit_add_defaults_to_pending_but_bare_quick_add_respects_the_selection()
    {
        var lists = Profile().Settings.TaskLists;
        long? Find(string text, VoiceMode mode) => Destination(VoiceCommands.Parse(text, mode, lists), mode, Home.Id, lists);
        Assert.Equal(TaskLists.PendingId, Find("Add milk", VoiceMode.Command));
        Assert.Equal(TaskLists.PendingId, Find("Add milk", VoiceMode.Add));
        Assert.Equal(Home.Id, Find("milk", VoiceMode.Add));
        Assert.Equal(Work.Id, Find("Add milk to Work", VoiceMode.Add));
        Assert.True(MissingList("Buy milk to the Dairy list"));
        Assert.True(MissingList("Buy milk to Home", [Home with { DeletedAt = 5 }]));
        Assert.False(MissingList("Go to the bank"));
        Assert.Equal(TaskLists.PendingName, BareListName("the todays pending list"));
    }

    [Fact]
    public void Name_resolution_is_exact_first_and_keeps_ambiguous_matches()
    {
        var profile = Profile();
        profile.Items.Add(Rent with { Id = 9, ListId = 6 });
        profile.Items.Add(Rent with { Id = 10, Tab = Tab.SHOP });
        profile.Items.Add(Rent with { Id = 11, DeletedAt = 150 });
        var lists = profile.Settings.TaskLists;
        Assert.Equal(2, FindTasks("Pay rent", profile.Items, lists).Count);
        Assert.Equal(Rent, Assert.Single(FindTasks("Pay rent in Home", profile.Items, lists)));
        Assert.Empty(FindTasks("Pay rent in Missing", profile.Items, lists));
        profile.Items.Add(Rent with { Id = 12, Title = "Pay rent in Home" });
        Assert.Equal(12, Assert.Single(FindTasks("Pay rent in Home", profile.Items, lists)).Id);
        lists.Add(Work with { Id = 13, Name = "My Work" });
        Assert.Equal(13, Assert.Single(FindLists("My Work", lists)).Id);
    }

    [Fact]
    public void Spoken_dates_use_the_local_clock_and_reject_missing_details()
    {
        var now = Clock.FromLocal(new DateTime(2026, 12, 31, 15, 45, 0), TimeZoneInfo.Utc);
        var next = Due("tomorrow at nine AM", now, 480, TimeZoneInfo.Utc);
        Assert.True(next?.HasTime);
        Assert.Equal(new DateTime(2027, 1, 1, 9, 0, 0), Clock.ToLocal(next!.Value.At, TimeZoneInfo.Utc));
        Assert.Equal(next, Due("1 January 2027 at 09:00", now, 480, TimeZoneInfo.Utc));
        Assert.False(Due("tomorrow", now, 480, TimeZoneInfo.Utc)?.HasTime);
        Assert.Null(Due("tomorrow at nine", now, 480));
        Assert.Null(Due("this month", now, 480));
        Assert.Null(Due("tomorrow at 24:00", now, 480));
        Assert.Equal(15, SnoozeMinutes("fifteen minutes", 5));
        Assert.Null(SnoozeMinutes("27 hours", 5));
    }

    [Fact]
    public void Recurrence_parsing_feeds_the_same_cycle_rules_as_the_list_editor()
    {
        var (name, cycle) = SplitCycle("Walks every day at six AM");
        Assert.Equal("Walks", name);
        Assert.Equal(360, WithCycle(Home, cycle, 50)!.ResetMinute);
        Assert.Equal(new[] { 1, 5 }, WithCycle(Home, "weekly on Monday and Friday at 6 PM", 50)!.CycleDays);
        Assert.Equal(new[] { 1, 15 }, WithCycle(Home, "monthly on 1, 15", 50)!.CycleDays);
        Assert.Equal("W", WithCycle(Home, "every two weeks", 50)!.CycleUnit);
        Assert.Null(WithCycle(Home, "every never", 50));
        Assert.Null(WithCycle(Home, "weekly on Friday at six", 50));
    }

    [Fact]
    public void Undo_all_restores_recurring_items_with_fresh_stamps_and_keeps_unrelated_edits()
    {
        var data = Profile();
        var tick = new VoiceTasksChange(data, [ItemRules.Complete(Rent, 200).Item]);
        Assert.True(tick.TryApply(data, 200));
        // The next operation changes the repeat's next due time, so the two commands overlap.
        var next = new VoiceTasksChange(data, [data.Items[0] with { DueAt = 999 }]);
        Assert.True(next.TryApply(data, 190));
        data.Items.Add(Rent with { Id = 9, Notes = "Keep this" });
        Assert.False(tick.TryApply(data, 210, undo: true));
        Assert.True(next.TryApply(data, 210, undo: true));
        Assert.True(tick.TryApply(data, 210, undo: true));
        Assert.Equal(Rent, data.Items[0] with { UpdatedAt = Rent.UpdatedAt });
        Assert.Equal(211, data.Items[0].UpdatedAt);
        Assert.Equal("Keep this", data.Items[1].Notes);
        Assert.False(tick.TryApply(data, 220, undo: true));
    }

    [Fact]
    public void A_stale_preview_or_changed_profile_cannot_be_written()
    {
        var data = Profile();
        var move = new VoiceTasksChange(data, [Rent with { ListId = Work.Id, Group = Work.Name }]);
        data.Settings.TaskLists[1] = Work with { Name = "Updated" };
        Assert.False(move.TryApply(data, 110));
        data.Settings.TaskLists[1] = Work;
        data.Settings = data.Settings with { CloudLinkedUid = "B" };
        Assert.False(move.TryApply(data, 111));
        Assert.Equal(Rent, data.Items[0]);
    }

    [Fact]
    public void A_later_edit_blocks_the_entire_list_undo_without_partial_changes()
    {
        var data = Profile();
        var gone = TaskBin.Delete(Home, data.Items, 110);
        var edit = new VoiceTasksChange(data, gone.Tasks, [gone.List]);
        Assert.True(edit.TryApply(data, 110));
        data.Items[0] = data.Items[0] with { Notes = "Phone" };
        Assert.False(edit.TryApply(data, 120, undo: true));
        Assert.Equal(110, data.Settings.TaskLists[0].DeletedAt);
        Assert.Equal("Phone", data.Items[0].Notes);
    }

    [Fact]
    public void Undoing_an_add_on_a_synced_profile_hides_the_tombstone_without_resurrecting_it()
    {
        var data = Profile();
        var add = new VoiceTasksChange(data, [Rent with { Id = 21, Title = "Buy milk" }]);
        Assert.True(add.TryApply(data, 200));
        Assert.True(add.TryReplaceText(data, VoiceTextField.Title, "Buy mylk", 220));
        Assert.Equal("Buy mylk", data.Items[1].Title);
        Assert.True(add.TryApply(data, 225, undo: true));
        Assert.Contains(21L, data.Settings.CloudHiddenDeletedItemIds);
        Assert.Equal(225, data.Items[1].DeletedAt);
    }

    [Fact]
    public void Undoing_a_new_list_never_orphans_new_members()
    {
        var data = Profile();
        var list = new TaskList { Id = 12, Name = "Travel" };
        var edit = new VoiceTasksChange(data, lists: [list]);
        Assert.True(edit.TryApply(data, 110));
        data.Items.Add(Rent with { ListId = list.Id, Group = list.Name, Id = 50 });
        Assert.False(edit.TryApply(data, 120, undo: true));
        Assert.NotNull(TaskLists.Named(data.Settings.TaskLists, "Travel"));
    }

    [Fact]
    public void A_reset_is_reversible_including_dates_and_silenced_reminders()
    {
        var data = Profile();
        var old = Rent with { Done = true, DoneAt = 10 };
        data.Items[0] = old;
        data.FiredKeys = ["earlier"];
        var reset = new VoiceTasksChange(data, TaskListCycle.ResetNow(data.Items, 120_000_000), silence: ["older-time"]);
        Assert.True(reset.TryApply(data, 120_000_000));
        Assert.False(data.Items[0].Done);
        Assert.Contains("older-time", data.FiredKeys);
        Assert.True(reset.TryApply(data, 120_000_001, true));
        Assert.Equal(old, data.Items[0] with { UpdatedAt = old.UpdatedAt });
        Assert.Equal(new[] { "earlier" }, data.FiredKeys);
    }

    [Fact]
    public void Reversing_the_first_add_keeps_a_shared_pending_list_for_subsequent_tasks()
    {
        var data = Profile();
        var pending = TaskLists.Pending(TaskLists.EnsurePending(data.Settings, 115).TaskLists)!;
        var milk = Rent with { Id = 30, ListId = pending.Id, Group = pending.Name, Title = "Buy milk" };
        var add = new VoiceTasksChange(data, [milk], [pending]);
        Assert.True(add.TryApply(data, 116));
        data.Items.Add(milk with { Id = 31, Title = "Buy bread" });
        Assert.True(add.TryApply(data, 117, true));
        Assert.NotNull(TaskLists.Pending(data.Settings.TaskLists));
        Assert.Equal(31, Assert.Single(TaskLists.Members(data.Items, pending.Id, data.Settings.TaskLists)).Id);
    }

    [Fact]
    public void Reverting_a_correction_and_the_rename_both_preserve_new_notes_from_sync()
    {
        var data = Profile();
        var edit = new VoiceTasksChange(data, [Rent with { Title = "Pay the rent" }]);
        Assert.True(edit.TryApply(data, 130));
        data.Items[0] = data.Items[0] with { Notes = "Phone note", UpdatedAt = 150 };
        Assert.True(edit.TryReplaceText(data, VoiceTextField.Title, "Pay teh rent", 151));
        Assert.Equal("Pay teh rent", data.Items[0].Title);
        Assert.True(edit.TryApply(data, 152, true));
        Assert.Equal(Rent.Title, data.Items[0].Title);
        Assert.Equal("Phone note", data.Items[0].Notes);
    }

    [Fact]
    public void Relabelled_members_and_list_name_undo_together_without_losing_later_settings()
    {
        var data = Profile();
        var rename = new VoiceTasksChange(data, [Rent with { Group = "House" }], [Home with { Name = "House" }]);
        Assert.True(rename.TryApply(data, 200));
        data.Settings = data.Settings with { UpdateBeta = true };
        Assert.True(rename.TryReplaceText(data, VoiceTextField.ListName, "Haus", 201));
        Assert.Equal("Haus", data.Items[0].Group);
        Assert.Contains("Haus", data.Settings.TasksGroups);
        Assert.True(rename.TryApply(data, 202, true));
        Assert.True(data.Settings.UpdateBeta);
        Assert.Equal("Home", data.Items[0].Group);
        Assert.Contains("Home", data.Settings.TasksGroups);
        Assert.DoesNotContain("Haus", data.Settings.TasksGroups);
    }

    [Fact]
    public void Undo_restore_all_puts_lists_tasks_and_calls_back_at_the_original_deletion_time()
    {
        var data = Profile();
        var archived = TaskBin.Delete(Home, data.Items, 200);
        data.Items = archived.Tasks;
        data.Settings.TaskLists[0] = archived.List;
        var call = new CallReminder { Id = 3, Name = "Sam", UpdatedAt = 300, DeletedAt = 300 };
        data.Calls = [call];
        var restored = TaskBin.Restore(archived.List, data.Items, data.Settings.TaskLists, 250);
        var edit = new VoiceTasksChange(data, restored.Tasks, [restored.List], [call with { DeletedAt = null }]);
        Assert.True(edit.TryApply(data, 251));
        Assert.Null(data.Calls![0].DeletedAt);
        Assert.Equal(301, data.Calls[0].UpdatedAt);
        Assert.True(edit.TryApply(data, 252, true));
        Assert.Equal(300, data.Calls![0].DeletedAt);
        Assert.Equal(302, data.Calls[0].UpdatedAt);
        Assert.Equal(Rent.Id, Assert.Single(TaskBin.DeletedWith(data.Settings.TaskLists[0], data.Items)).Id);
        Assert.Equal(200, data.Settings.TaskLists[0].DeletedAt);
    }
}
