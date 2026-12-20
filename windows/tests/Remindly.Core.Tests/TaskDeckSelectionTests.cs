using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

public class TaskDeckSelectionTests
{
    private const long Now = 1797762600000;
    private static readonly AppSettings Settings = new()
    {
        Phone = new PhonePrefs { SnoozeM1 = 17, DefaultDueMinutes = 615 },
        TaskLists = new()
        {
            new() { Id = TaskLists.PendingId, Name = TaskLists.PendingName },
            new() { Id = 41, Name = "Project" },
            new() { Id = 42, Name = "Sublist", ParentId = 41 },
            new() { Id = 43, Name = "Weekend", Type = TaskListCycle.Recursive },
            new() { Id = 44, Name = "Removed", DeletedAt = Now - 1 },
        },
    };

    private static Item Active => new()
    {
        Id = 7, Tab = Tab.TASKS, Title = "Report", ListId = 41, Group = "Project", InPending = false,
        DueAt = Now, Priority = Priority.MEDIUM,
    };

    [Fact]
    public void Select_all_counts_linked_cards_once_and_drops_hidden_tasks()
    {
        var selection = new TaskDeckSelection();
        selection.Show(new long[] { 7, 8, 7, 9 });
        Assert.Equal(3, selection.Available);
        selection.All(true);
        Assert.Equal(3, selection.Count);
        selection.Show(new long[] { 7, 7, 10 });
        selection.Tick(8, true, false);
        Assert.Equal(2, selection.Available);
        Assert.Equal(1, selection.Count);
        Assert.True(selection.Contains(7));
        Assert.False(selection.Contains(8));
        Assert.False(selection.Contains(10));
        selection.All(false);
        Assert.Equal(0, selection.Count);
    }

    [Fact]
    public void Shift_uses_display_order_in_both_directions_and_resets_a_hidden_anchor()
    {
        var selection = new TaskDeckSelection();
        selection.Show(new long[] { 40, 12, 90, 12, 8, 19 });
        selection.Tick(8, true, false);
        selection.Tick(12, true, true);
        Assert.Equal(3, selection.Count);
        Assert.True(selection.Contains(90));
        selection.Tick(19, true, true);
        Assert.Equal(4, selection.Count);
        selection.Tick(90, false, true);
        Assert.Equal(2, selection.Count);
        Assert.True(selection.Contains(12));
        Assert.True(selection.Contains(19));
        selection.Show(new long[] { 12, 90, 19 });
        selection.Show(new long[] { 40, 12, 90, 8, 19 });
        selection.Tick(40, true, true);
        Assert.Equal(3, selection.Count);
        Assert.False(selection.Contains(90));
        Assert.False(selection.Contains(8));
    }

    [Fact]
    public void Mixed_selection_updates_only_tasks_eligible_for_each_status()
    {
        var active = Active;
        var done = Active with { Id = 8, Done = true, DoneAt = Now - 1 };
        Assert.Same(done, TaskBatch.Apply(DeckAction.Done, done, Settings, Now));
        Assert.Same(done, TaskBatch.Apply(DeckAction.Today, done, Settings, Now));
        Assert.Same(active, TaskBatch.Apply(DeckAction.Reopen, active, Settings, Now));
        var completed = TaskBatch.Apply(DeckAction.Done, active, Settings, Now);
        Assert.True(completed.Done);
        Assert.Equal(Now, completed.DoneAt);
        var reopened = TaskBatch.Apply(DeckAction.Reopen, done, Settings, Now);
        Assert.False(reopened.Done);
        Assert.Null(reopened.DoneAt);
    }

    [Fact]
    public void Completing_a_recurring_task_advances_once_and_honours_the_repeat_limit()
    {
        var daily = Active with { RepeatMode = "DAILY", RepeatCount = 2, SnoozedUntil = Now + 30000 };
        var first = TaskBatch.Apply(DeckAction.Done, daily, Settings, Now);
        Assert.True(first.Done);
        Assert.Equal(1, first.RepeatDone);
        Assert.True(first.DueAt > Now);
        Assert.Null(first.SnoozedUntil);
        Assert.Same(first, TaskBatch.Apply(DeckAction.Done, first, Settings, Now));
        var second = TaskBatch.Apply(DeckAction.Done, daily with { RepeatDone = 1 }, Settings, Now);
        Assert.Equal(2, second.RepeatDone);
        Assert.Equal(daily.DueAt, second.DueAt);
    }

    [Fact]
    public void Moving_preserves_pending_and_only_a_recursive_target_replaces_item_recurrence()
    {
        var task = Active with { RepeatMode = "DAILY", RepeatCount = 4, RepeatDone = 1, InPending = true };
        foreach (long? id in new long?[] { null, 41, 44, 99, TaskLists.PendingId })
            Assert.Same(task, TaskBatch.Apply(DeckAction.Move, task, Settings, Now, destination: id));

        var moved = TaskBatch.Apply(DeckAction.Move, task, Settings, Now, destination: 42);
        Assert.Equal(task with { ListId = 42, Group = "Sublist" }, moved);
        var recursive = TaskBatch.Apply(DeckAction.Move, task, Settings, Now, destination: 43);
        Assert.Equal(task with { ListId = 43, Group = "Weekend", RepeatMode = "OFF", RepeatCount = null, RepeatDone = 0 },
            recursive);
        var loose = TaskBatch.Apply(DeckAction.Move, task, Settings, Now, destination: TaskLists.UngroupedId);
        Assert.Null(loose.ListId);
        Assert.Null(loose.Group);
        Assert.True(TaskLists.InPending(loose, Settings.TaskLists));
    }

    [Fact]
    public void Snooze_and_wake_obey_settings_and_leave_the_due_date_intact()
    {
        var active = Active;
        var snoozed = TaskBatch.Apply(DeckAction.Snooze, active, Settings, Now);
        Assert.Equal(active with { SnoozedUntil = Now + 17 * 60000L }, snoozed);
        Assert.Same(snoozed, TaskBatch.Apply(DeckAction.Snooze, snoozed, Settings, Now));
        Assert.Equal(active, TaskBatch.Apply(DeckAction.Wake, snoozed, Settings, Now));
        Assert.False(TaskBatch.CanApply(DeckAction.Wake, active, Settings.TaskLists, Now));
        Assert.False(TaskBatch.CanApply(DeckAction.Snooze, active with { DueAt = null }, Settings.TaskLists, Now));
        Assert.False(TaskBatch.CanApply(DeckAction.Snooze, active with { Done = true }, Settings.TaskLists, Now));
    }

    [Fact]
    public void Today_changes_the_date_without_linking_and_linking_does_not_change_the_date()
    {
        var undated = Active with { DueAt = null };
        var today = TaskBatch.Apply(DeckAction.Today, undated, Settings, Now);
        Assert.False(today.DueHasTime);
        Assert.Equal(Clock.FromLocal(Clock.LocalDate(Now).AddMinutes(615)), today.DueAt);
        Assert.False(TaskLists.InPending(today, Settings.TaskLists));
        var linked = TaskBatch.Apply(DeckAction.Link, undated, Settings, Now);
        Assert.Equal(undated with { InPending = true, PendingAt = Now }, linked);
        Assert.Same(linked, TaskBatch.Apply(DeckAction.Link, linked, Settings, Now + 1));
        Assert.Equal(undated, TaskBatch.Apply(DeckAction.Unlink, linked, Settings, Now));
        Assert.Same(undated, TaskBatch.Apply(DeckAction.Unlink, undated, Settings, Now));
    }

    [Fact]
    public void Priority_can_be_cleared_and_deleted_or_other_tab_items_are_excluded()
    {
        var urgent = TaskBatch.Apply(DeckAction.Priority, Active, Settings, Now, priority: Priority.URGENT);
        Assert.Equal(Priority.URGENT, urgent.Priority);
        Assert.Null(TaskBatch.Apply(DeckAction.Priority, urgent, Settings, Now, priority: null).Priority);
        var deleted = TaskBatch.Apply(DeckAction.Delete, urgent, Settings, Now);
        Assert.Equal(urgent with { DeletedAt = Now }, deleted);
        foreach (var item in new[] { deleted, Active with { Tab = Tab.LEARN }, Active with { Tab = Tab.SHOP } })
        foreach (var action in Enum.GetValues<DeckAction>())
        {
            Assert.False(TaskBatch.CanApply(action, item, Settings.TaskLists, Now));
            Assert.Same(item, TaskBatch.Apply(action, item, Settings, Now, destination: 42));
        }
    }
}
