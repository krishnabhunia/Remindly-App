using Remindly.App.Views;
using Remindly.Core;
using static Remindly.Core.VoiceTasksGrammar;
using Op = Remindly.Core.VoiceTaskAction;

namespace Remindly.App.Services;

/// <summary>Bind heard names to exact IDs and preview a change without mutating the profile.</summary>
internal static partial class VoiceTasks
{
    private static (string Profile, string? Account, string? DataOwner) Identity =>
        (ProfileHub.Id, App.Cloud?.Auth?.Uid, AppState.Current.Settings.CloudLinkedUid);

    public static VoicePlan? Resolve(string text, VoiceMode mode, long? quickListId, Func<string, string>? correct = null)
    {
        if (mode == VoiceMode.Search) return null;
        var state = AppState.Current;
        var request = mode == VoiceMode.Command ? Parse(text) : null;
        correct ??= s => s;
        if (request == null)
        {
            var parsed = VoiceCommands.Parse(text, mode, state.Settings.TaskLists);
            return parsed.Kind == VoiceKind.Add ? Add(state, parsed, mode, quickListId, correct) : null;
        }

        if (request.Action is Op.Restore or Op.RestoreAll or Op.Forever or Op.Empty)
            return Bin(state, request);
        if (!state.Phone.ShowTasks) return VoicePlan.Error("Tasks is hidden in your phone settings.");
        if (request.Action is Op.NewList or Op.NewRecursive)
            return CreateList(state, request, correct);

        var lists = TaskLists.Live(state.Settings.TaskLists);
        if (request.Action is Op.Pin or Op.Unpin or Op.Duplicate or Op.RenameList or Op.DeleteList
            or Op.Reset or Op.Cycle or Op.Colour or Op.EditList or Op.Share or Op.Copy)
        {
            var found = SameName(request.Target, "this list") && quickListId is > 0
                ? lists.Where(l => l.Id == quickListId).ToList() : FindLists(request.Target, lists);
            return Choose(found.Select(list => ListEdit(state, list, request, correct)), "list", request.Target);
        }
        var hits = FindTasks(request.Target, state.Data.Items, lists);
        return Choose(hits.Select(task =>
        {
            var plan = TaskEdit(state, task, request, correct);
            if (hits.Count <= 1) return plan;
            var detail = task.DueAt is long date ? $"due {Clock.FormatDayTime(date)}" : $"added {Clock.FormatDayTime(task.CreatedAt)}";
            return plan with { Summary = $"{plan.Summary} · {detail}" };
        }), "task", request.Target);
    }

    // Keep the normal modal editors, their unsaved-draft checks and their explicit Copy / Send buttons.
    // Queue opening after the timer tick, so other countdowns keep running inside ShowDialog.
    private static VoicePlan Editor<T>(string label, Func<bool> stillAvailable, Action open) where T : EditorWindow =>
        new(label, () =>
        {
            var state = AppState.Current;
            var main = App.Current.Main;
            var profile = state.Data;
            var owner = Identity;
            bool Valid() => state.Data == profile && Identity == owner &&
                state.Phone.ShowTasks && main.IsVisible && main.IsEnabled && stillAvailable();
            if (!Valid()) return null;
            bool cancelled = false;
            T? pending = null;
            _ = main.Dispatcher.InvokeAsync(() =>
            {
                if (cancelled || !Valid()) return;
                var before = App.Current.Windows.OfType<T>().ToHashSet();
                _ = main.Dispatcher.InvokeAsync(() =>
                    pending = App.Current.Windows.OfType<T>().FirstOrDefault(w => !before.Contains(w) && w.IsVisible));
                open();
            });
            return () =>
            {
                cancelled = true;
                if (pending?.IsVisible == true) pending.Close();
                return pending?.IsVisible != true;
            };
        });

    private static VoicePlan Choose(IEnumerable<VoicePlan> options, string kind, string name)
    {
        var choices = options.ToArray();
        return choices.Length switch
        {
            0 => VoicePlan.Error($"No matching {kind} for “{name}”. Check the name and try again."),
            1 => choices[0],
            _ => new VoicePlan($"Which {kind} do you mean?", () => null, Choices: choices.Select((p, i) =>
                p with { Summary = $"{i + 1}. {p.Problem ?? p.Summary}" }).ToList())
        };
    }

    private static VoicePlan Edit(AppState state, string summary, VoiceTasksChange change, string? question = null,
        Func<bool>? guard = null, VoiceTextField? field = null)
    {
        var originalData = state.Data;
        var owner = Identity;
        bool Available() => Identity == owner && ReferenceEquals(state, AppState.Current) && ReferenceEquals(state.Data, originalData)
            && !change.ItemIds.Any(id => DoneFlow.IsBusy("item:" + id))
            && !change.CallIds.Any(id => DoneFlow.IsBusy("call:" + id));
        bool Valid() => VoiceController.WithinDeadline && App.Current.Main.IsVisible && Available() &&
            (guard == null || guard()) && change.CanApply(state.Data);

        Func<bool>? Apply()
        {
            if (!Valid()) return null;
            // An ordinary confirmation can pump the dispatcher. Check the bound records again after it.
            if (question != null && (!Ui.Confirm(question) || !Valid())) return null;
            if (!state.ApplyVoiceChange(change)) return null;
            return () => Available() && state.ApplyVoiceChange(change, undo: true);
        }
        void Replace(string value)
        {
            if (!Available() || field == null) throw new InvalidOperationException("The target changed.");
            state.CorrectVoiceText(change, field.Value, value);
        }
        return new(summary, Apply, ReplaceText: field == null ? null : Replace);
    }

    private static VoicePlan Add(AppState state, VoiceCommand command, VoiceMode mode, long? selected,
        Func<string, string> correct, Func<bool>? draftGuard = null)
    {
        if (!state.Phone.ShowTasks) return VoicePlan.Error("Tasks is hidden in your phone settings.");
        if (draftGuard == null && command.ListName == null && MissingList(command.Text, state.Settings.TaskLists))
            return VoicePlan.Error("That list isn’t available. Say its full name or choose another list.");
        var lists = state.Settings.TaskLists;
        var id = Destination(command, mode, selected, lists);
        var pending = id == TaskLists.PendingId && TaskLists.Pending(lists) == null;
        var resolved = pending ? TaskLists.EnsurePending(state.Settings, state.Now).TaskLists : lists;
        var matches = TaskLists.Live(resolved).Where(l => l.Id == id ||
            (command.ListName != null && SameName(l.Name, command.ListName))).ToList();
        var title = correct(command.Text);
        if (string.IsNullOrWhiteSpace(title)) return VoicePlan.Error("Say the task title.");
        bool duplicate = ItemRules.DupActiveMatch(state.Data.Items, Tab.TASKS, title);
        return Choose(matches.Select(list =>
        {
            var item = state.WithNewDue(state.NewItem(Tab.TASKS, title)) with { ListId = list.Id, Group = list.Name };
            var change = new VoiceTasksChange(state.Data, [item], pending ? [list] : null);
            return Edit(state, VoiceCommands.Preview(command with { Text = title, ListName = list.Name }, list.Name),
                change, duplicate ? $"“{title}” is already on your Tasks list. Add it again?" : null,
                () => state.Phone.ShowTasks && (draftGuard == null || draftGuard()) &&
                    (duplicate || !ItemRules.DupActiveMatch(state.Data.Items, Tab.TASKS, title)),
                VoiceTextField.Title);
        }), "list", command.ListName ?? TaskLists.PendingName);
    }

    private static VoicePlan TaskEdit(AppState state, Item task, VoiceTaskRequest request, Func<string, string> correct)
    {
        var lists = TaskLists.Live(state.Settings.TaskLists);
        var from = lists.FirstOrDefault(l => l.Id == TaskLists.HomeIdOf(task, lists));
        var label = $"“{task.Title}” in {from?.Name ?? TaskLists.PendingName}";
        var value = request.Value;
        VoicePlan Update(string summary, Item next, string? question = null, VoiceTextField? field = null) =>
            Edit(state, summary, new VoiceTasksChange(state.Data, [next]), question, () => state.Phone.ShowTasks, field);
        var now = state.Now;

        switch (request.Action)
        {
            case Op.EditTask:
                return Editor<ItemEditor>($"Edit {label}", () => state.Item(task.Id) == task &&
                    !DoneFlow.IsBusy(DoneFlow.Key(task)), () => ItemEditor.Edit(task));
            case Op.Done:
                if (task.Done) return VoicePlan.Error(label + " is already Done.");
                return Update($"Mark {label} done", ItemRules.Complete(task, now).Item);
            case Op.Active:
                if (!task.Done) return VoicePlan.Error(label + " is already Active.");
                return Update($"Return {label} to Active", ItemRules.Revive(task, now));
            case Op.Delete:
                return Update($"Move {label} to the Bin", task with { DeletedAt = now },
                    state.Phone.ConfirmDelete(Tab.TASKS) ? $"Move {label} to the Bin?" : null);
            case Op.Rename:
                var title = correct(value);
                if (string.IsNullOrWhiteSpace(title)) return VoicePlan.Error("Say a new title.");
                return Update($"Rename {label} to “{title}”", task with { Title = title },
                    ItemRules.DupActiveMatch(state.Data.Items, Tab.TASKS, title, task.Id)
                        ? $"Another task is called “{title}”. Continue?" : null, VoiceTextField.Title);
            case Op.Notes:
                var notes = value.Length == 0 ? "" : correct(value);
                return Update(notes.Length == 0 ? $"Clear notes for {label}" : $"Set notes for {label} to “{notes}”",
                    task with { Notes = notes }, field: VoiceTextField.Notes);
            case Op.Move:
                var matches = FindLists(value, lists);
                var createPending = matches.Count == 0 && BareListName(value) == TaskLists.PendingName &&
                    TaskLists.Pending(lists) == null;
                if (createPending) matches.Add(TaskLists.Pending(TaskLists.EnsurePending(state.Settings, now).TaskLists)!);
                return Choose(matches.Select(destination =>
                {
                    bool repeat = TaskListCycle.IsRecursive(destination) && task.RepeatMode != "OFF";
                    var moved = task with { ListId = destination.Id, Group = destination.Name };
                    if (repeat) moved = moved with { RepeatMode = "OFF", RepeatCount = null, RepeatDone = 0 };
                    return Edit(state, $"Move {label} to {destination.Name}",
                        new VoiceTasksChange(state.Data, [moved], createPending ? [destination] : null),
                        repeat ? $"“{destination.Name}” is Recursive. Switch off the task’s own Repeat?" : null,
                        () => state.Phone.ShowTasks);
                }), "destination list", value);
            case Op.Snooze:
                if (task.Done || task.DueAt == null)
                    return VoicePlan.Error("Only an Active task with a due date can be snoozed.");
                if (SnoozeMinutes(value, state.Phone.SnoozeMinutes) is not int minutes)
                    return VoicePlan.Error("Say how long, for example “for ten minutes”.");
                return Update($"Snooze {label} for {minutes} minutes",
                    task with { SnoozedUntil = Reminders.SnoozeTarget(now, minutes) });
            case Op.ClearDate:
                return Update($"Remove the date from {label}", task with { DueAt = null, DueHasTime = true,
                    SnoozedUntil = null, RepeatMode = "OFF", RepeatCount = null, RepeatDone = 0 },
                    task.RepeatMode == "OFF" ? null : "Removing the date also switches off this task’s repeat. Continue?");
            case Op.Date:
                var due = Due(value, now, state.Phone.DueMinuteOfDay);
                if (due == null) return VoicePlan.Error("Give the day and a clear time, for example “tomorrow at nine AM”.");
                var updated = SameName(value, "today")
                    ? DesktopViews.MoveToTodayAt(task, now, state.Phone.DueMinuteOfDay)
                    : task with { DueAt = due.Value.At, DueHasTime = due.Value.HasTime, SnoozedUntil = null };
                var date = Clock.FormatDate(updated.DueAt!.Value);
                if (updated.DueHasTime) date += " at " + Clock.FormatTime(updated.DueAt.Value);
                return Update($"Set {label} to {date}", updated);
            default: return VoicePlan.Error("Say a task command.");
        }
    }
}
