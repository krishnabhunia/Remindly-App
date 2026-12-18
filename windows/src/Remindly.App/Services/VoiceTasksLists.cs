using Remindly.App.Views;
using Remindly.Core;
using static Remindly.Core.VoiceTasksGrammar;
using Op = Remindly.Core.VoiceTaskAction;

namespace Remindly.App.Services;

internal static partial class VoiceTasks
{
    private static string DescribeCycle(TaskList list) => TaskListCycle.IsRecursive(list)
        ? $"Recursive · {TaskListCycle.Label(list)} at {TaskListCycle.TimeLabel(list.ResetMinute)}"
        : "Normal";

    private static VoicePlan CreateList(AppState state, VoiceTaskRequest request, Func<string, string> correct)
    {
        bool recursive = request.Action == Op.NewRecursive;
        var (name, schedule) = recursive ? SplitCycle(request.Target) : (request.Target, "");
        name = correct(name).Trim();
        if (!TaskLists.ValidName(name) || BareListName(name) == TaskLists.PendingName)
            return VoicePlan.Error("Choose a valid, non-reserved list name.");
        if (TaskLists.Named(state.Settings.TaskLists, name) != null)
            return VoicePlan.Error("That list already exists. Choose another name.");
        var list = new TaskList { Id = Ids.Next(), CreatedAt = state.Now, Name = name };
        if (recursive)
        {
            var scheduled = WithCycle(list, schedule, state.Now);
            if (scheduled == null) return VoicePlan.Error("Say the cycle and reset time, for example “every day at six AM”.");
            list = scheduled;
        }
        return Edit(state, $"Create “{name}” · {DescribeCycle(list)}", new VoiceTasksChange(state.Data, lists: [list]),
            guard: () => state.Phone.ShowTasks, field: VoiceTextField.ListName);
    }

    private static VoicePlan ListEdit(AppState state, TaskList list, VoiceTaskRequest request, Func<string, string> correct)
    {
        var lists = state.Settings.TaskLists;
        if (TaskLists.IsPending(list, lists) && request.Action is not (Op.Share or Op.Copy))
            return VoicePlan.Error("Today’s Pending is protected.");
        var members = TaskLists.Members(state.Data.Items, list.Id, lists);
        bool Unchanged() => state.Phone.ShowTasks && state.Settings.TaskLists.Contains(list) &&
            TaskLists.Members(state.Data.Items, list.Id, state.Settings.TaskLists).SequenceEqual(members);
        var now = state.Now;

        switch (request.Action)
        {
            case Op.EditList:
                return Editor<TaskListEditor>($"Edit list “{list.Name}”", Unchanged, () => TaskListEditor.Edit(list));
            case Op.Share:
            case Op.Copy:
                if (TaskShareSource.ForList(list.Id).Items.Count == 0)
                    return VoicePlan.Error("There are no shareable tasks in this list.");
                var action = request.Action == Op.Copy ? "Copy" : "Share";
                return Editor<TaskShareWindow>($"Open {action} preview for “{list.Name}”", Unchanged,
                    () => TaskShareWindow.OpenFor(() => TaskShareSource.ForList(list.Id), TaskShareScope.All));
            case Op.Pin:
            case Op.Unpin:
                var pin = request.Action == Op.Pin;
                if (list.Pinned == pin) return VoicePlan.Error(pin ? "This list is already pinned." : "This list isn’t pinned.");
                return Edit(state, $"{(pin ? "Pin" : "Unpin")} “{list.Name}”",
                    new VoiceTasksChange(state.Data, lists: [list with { Pinned = pin }]), guard: () => state.Phone.ShowTasks);
            case Op.Colour:
                var colour = Colour(request.Value);
                if (colour == null && !SameName(request.Value, "default"))
                    return VoicePlan.Error("Say a list colour, a hex code or “default”.");
                return Edit(state, $"Set “{list.Name}” to {request.Value}",
                    new VoiceTasksChange(state.Data, lists: [list with { Color = colour }]), guard: () => state.Phone.ShowTasks);
            case Op.Duplicate:
                string name = list.Name + " copy";
                for (int suffix = 2; TaskLists.Named(lists, name) != null; suffix++) name = list.Name + " copy " + suffix;
                var copy = list with { Id = Ids.Next(), Name = name, CreatedAt = now, Pinned = false,
                    CycleFrom = TaskListCycle.IsRecursive(list) ? now : null, LastResetAt = null };
                var copies = members.Select(i => i with
                {
                    Id = Ids.Next(), ListId = copy.Id, Group = copy.Name, CreatedAt = now,
                    CalEventId = null, SnoozedUntil = null, MissedAt = []
                });
                return Edit(state, $"Create “{name}” with {members.Count} tasks",
                    new VoiceTasksChange(state.Data, copies, [copy]), guard: Unchanged);
            case Op.Reset:
                if (!TaskListCycle.IsRecursive(list)) return VoicePlan.Error("Only Recursive lists can be reset.");
                var reset = TaskListCycle.ResetNow(members, now);
                if (reset.Count == 0) return VoicePlan.Error("All tasks are already Active.");
                var silence = reset.Where(i => i.DueAt is long due && due <= now)
                    .Select(i => Reminders.ItemKey(i.Id, i.DueAt!.Value));
                return Edit(state, $"Reset “{list.Name}” · {reset.Count} tasks back to Active",
                    new VoiceTasksChange(state.Data, reset, silence: silence), guard: Unchanged);
            case Op.Cycle:
                var changed = WithCycle(list, request.Value, now);
                if (changed == null) return VoicePlan.Error("Say a valid list type, schedule and reset time.");
                var repeating = TaskListCycle.IsRecursive(changed)
                    ? members.Where(i => i.RepeatMode != "OFF").ToList() : [];
                return Edit(state, $"Make “{list.Name}” {DescribeCycle(changed)}",
                    new VoiceTasksChange(state.Data, repeating.Select(i => i with
                        { RepeatMode = "OFF", RepeatCount = null, RepeatDone = 0 }), [changed]),
                    repeating.Count == 0 ? null : $"Switch off individual repeats for {repeating.Count} tasks?", Unchanged);
            case Op.RenameList:
                var renamed = correct(request.Value).Trim();
                if (!TaskLists.ValidName(renamed) || BareListName(renamed) == TaskLists.PendingName ||
                    TaskLists.Live(lists).Any(l => l.Id != list.Id && SameName(l.Name, renamed)))
                    return VoicePlan.Error("Choose an unused, non-reserved list name.");
                return Edit(state, $"Rename list “{list.Name}” to “{renamed}”",
                    new VoiceTasksChange(state.Data, members.Select(i => i with { ListId = list.Id, Group = renamed }),
                        [list with { Name = renamed }]), guard: Unchanged, field: VoiceTextField.ListName);
            case Op.DeleteList:
                var gone = TaskBin.Delete(list, members, now);
                return Edit(state, $"Move “{list.Name}” and {members.Count} tasks to the Bin",
                    new VoiceTasksChange(state.Data, gone.Tasks, [gone.List]),
                    TaskBin.DeleteQuestion(list.Name, members.Count), Unchanged);
            default: return VoicePlan.Error("Say a list command.");
        }
    }

    private static VoicePlan Bin(AppState state, VoiceTaskRequest request)
    {
        var lists = state.BinLists;
        var items = state.BinItems;
        var calls = state.BinCalls;
        if (lists.Count + items.Count + calls.Count == 0) return VoicePlan.Error("The Bin is empty.");
        if (request.Action is Op.Empty or Op.RestoreAll)
        {
            // EmptyBin also revisits sync tombstones. Include the individual records inside
            // deleted lists and all hidden deletions in the guard, not just the visible count.
            var deleted = state.Data.Items.Where(i => i.DeletedAt != null).ToList();
            var deletedCalls = (state.Data.Calls ?? []).Where(c => c.DeletedAt != null).ToList();
            bool Unchanged() => state.BinLists.SequenceEqual(lists) && state.BinItems.SequenceEqual(items) &&
                state.BinCalls.SequenceEqual(calls) && state.Data.Items.Where(i => i.DeletedAt != null).SequenceEqual(deleted) &&
                (state.Data.Calls ?? []).Where(c => c.DeletedAt != null).SequenceEqual(deletedCalls);
            if (request.Action == Op.Empty)
                return Hold(state, $"Empty Bin · {state.BinCount} entries", Unchanged, state.EmptyBin);
            return Restore(state, lists, items, calls, $"Restore all {state.BinCount} Bin entries", Unchanged);
        }

        bool forever = request.Action == Op.Forever;
        string name = request.Target;
        var options = new List<VoicePlan>();
        foreach (var list in FindLists(name, lists))
        {
            var inside = TaskBin.DeletedWith(list, state.Data.Items);
            var label = $"list “{list.Name}” and {inside.Count} tasks";
            bool Exists() => state.BinLists.Contains(list) && TaskBin.DeletedWith(list, state.Data.Items).SequenceEqual(inside);
            options.Add(forever ? Hold(state, $"Delete {label} forever", Exists, () => state.DeleteTaskListForever(list.Id))
                : Restore(state, [list], [], [], $"Restore {label}", Exists));
        }
        foreach (var item in items.Where(i => SameName(i.Title, name) || SameName("task " + i.Title, name) && i.Tab == Tab.TASKS))
        {
            var label = $"{TaskBin.ItemKind(item.Tab)} “{item.Title}” · {item.Group ?? Clock.FormatDayTime(item.DeletedAt!.Value)}";
            bool Exists() => state.BinItems.Contains(item);
            options.Add(forever ? Hold(state, $"Delete {label} forever", Exists, () => state.DeleteForever(item))
                : Restore(state, [], [item], [], $"Restore {label}", Exists));
        }
        foreach (var call in calls.Where(c => SameName(c.Display, name) || SameName("call " + c.Display, name)))
        {
            var label = $"call for {call.Display}";
            bool Exists() => state.BinCalls.Contains(call);
            options.Add(forever ? Hold(state, $"Delete {label} forever", Exists, () => state.DeleteCallForever(call))
                : Restore(state, [], [], [call], $"Restore {label}", Exists));
        }
        return Choose(options, "Bin entry", name);
    }

    private static VoicePlan Hold(AppState state, string summary, Func<bool> exists, Action execute)
    {
        var profile = state.Data;
        var owner = Identity;
        bool Safe() => App.Current.Main.IsVisible && AppState.Current == state && state.Data == profile && Identity == owner && exists();
        return new(summary, () =>
        {
            if (!Safe() || !Ui.Confirm(summary + "? This cannot be undone.") || !Safe()) return null;
            execute();
            return () => true; // Held actions leave the queue before dispatch.
        }, Held: true);
    }

    private static VoicePlan Restore(AppState state, List<TaskList> lists, List<Item> items, List<CallReminder> calls,
        string summary, Func<bool> exists)
    {
        var catalog = state.Settings.TaskLists;
        var revived = new List<TaskList>();
        var tasks = items.Select(i => i with { DeletedAt = null }).ToList();
        foreach (var list in lists)
        {
            var result = TaskBin.Restore(list, state.Data.Items, catalog, state.Now);
            if (lists.Count == 1 && result.List.Name != list.Name) summary += $" as “{result.List.Name}”";
            revived.Add(result.List);
            tasks.AddRange(result.Tasks);
            catalog = TaskLists.Merge(catalog, [result.List]);
        }
        return Edit(state, summary, new VoiceTasksChange(state.Data, tasks, revived,
            calls.Select(c => c with { DeletedAt = null })), guard: exists);
    }
}
