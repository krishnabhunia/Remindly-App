using Remindly.App.Views;
using Remindly.Core;
using Remindly.Core.Sync;

namespace Remindly.App.Services;

internal sealed class PreparedVoice
{
    public required string Preview { get; init; }
    public required Func<Action?> Run { get; init; }
    public bool Held { get; init; }
    public string? Correction { get; init; }
    public Action? UndoCorrection { get; init; }
}

/// <summary>Resolves a command once, then verifies the same records immediately before committing. No fuzzy destructive matching.</summary>
internal static class VoiceActions
{
    private static AppState State => AppState.Current;

    public static PreparedVoice Prepare(VoiceRequest request, ItemsView page)
    {
        var state = State;
        switch (request.Kind)
        {
            case VoiceActionKind.Add:
            {
                TaskList? named = request.ListId is long id ? TaskLists.Live(state.Settings.TaskLists).SingleOrDefault(l => l.Id == id) : null;
                if (request.ListId != null && named == null) throw new InvalidOperationException("That destination list no longer exists.");
                if (request.Value != TaskLists.PendingName && named == null) throw new InvalidOperationException("That destination list was not found.");
                var item = state.WithNewDue(state.NewItem(Tab.TASKS, request.Target));
                return TextPlan(request, request.Target, title =>
                {
                    if (named != null) RequireList(named);
                    return Commit((items, lists, now) =>
                    {
                        // EnsurePending may return the same settings/list when Pending already exists.
                        // Copy before mutating the working list, otherwise Clear would erase both references.
                        var ensured = TaskLists.EnsurePending(state.Settings with { TaskLists = lists }, now).TaskLists.ToList();
                        lists.Clear(); lists.AddRange(ensured);
                        var destination = named ?? TaskLists.Pending(lists)!;
                        items.Add(item with { Title = title, ListId = destination.Id, Group = destination.Name });
                    });
                }, item.Id, corrected => request with { Target = corrected });
            }
            case VoiceActionKind.RenameTask:
            {
                var item = FindTask(request.Target);
                return TextPlan(request, request.Value, title =>
                {
                    RequireItem(item);
                    return Commit((items, _, _) => Replace(items, item with { Title = title }));
                }, item.Id, corrected => request with { Value = corrected });
            }
            case VoiceActionKind.DeleteTask:
            case VoiceActionKind.Done:
            case VoiceActionKind.Active:
            case VoiceActionKind.MoveTask:
            case VoiceActionKind.SetDate:
            case VoiceActionKind.RemoveDate:
            {
                var item = FindTask(request.Target);
                var destination = request.Kind == VoiceActionKind.MoveTask ? FindList(request.Value) : null;
                DateTime due = default; bool hasTime = false;
                if (request.Kind == VoiceActionKind.SetDate && !VoiceRequests.TryDate(request.Value, DateTime.Today, out due, out hasTime))
                    throw new InvalidOperationException("Use today, tomorrow, dd/MM/yyyy or yyyy-MM-dd, optionally followed by ‘at 9 am’. No date was guessed.");
                return Plan(request, () =>
                {
                    RequireItem(item);
                    if (destination != null) RequireList(destination);
                    return Commit((items, _, now) =>
                    {
                        var next = request.Kind switch
                        {
                            VoiceActionKind.DeleteTask => item with { DeletedAt = now },
                            VoiceActionKind.Done => ItemRules.Complete(item, now).Item,
                            VoiceActionKind.Active => ItemRules.Revive(item, now),
                            VoiceActionKind.MoveTask => item with { ListId = destination!.Id, Group = destination.Name },
                            VoiceActionKind.SetDate => item with { DueAt = Clock.FromLocal(due), DueHasTime = hasTime, SnoozedUntil = null },
                            VoiceActionKind.RemoveDate => item with { DueAt = null, DueHasTime = false, SnoozedUntil = null },
                            _ => item,
                        };
                        Replace(items, next);
                    }).Undo;
                });
            }
            case VoiceActionKind.NewList:
            {
                ValidateNewName(request.Target);
                var list = new TaskList { Id = Ids.Next(), Name = request.Target, CreatedAt = state.Now };
                return Plan(request, () =>
                {
                    ValidateNewName(request.Target);
                    return Commit((_, lists, now) => lists.Add(TaskListCycle.WithType(list, request.Recursive,
                        "DAILY", Array.Empty<int>(), 1, "D", 0, now))).Undo;
                });
            }
            case VoiceActionKind.RenameList:
            case VoiceActionKind.DeleteList:
            case VoiceActionKind.ResetList:
            {
                var list = FindList(request.Target);
                if (TaskLists.IsPending(list, state.Settings.TaskLists)) throw new InvalidOperationException("Today's Pending is a standing list. It cannot be renamed, deleted or reset by voice.");
                if (request.Kind == VoiceActionKind.ResetList && !TaskListCycle.IsRecursive(list)) throw new InvalidOperationException("Only a Recursive list can be reset.");
                if (request.Kind == VoiceActionKind.RenameList) ValidateNewName(request.Value, list.Id);
                var members = TaskLists.Members(state.Data.Items, list.Id, state.Settings.TaskLists);
                return Plan(request, () =>
                {
                    RequireList(list); RequireMembers(list, members);
                    if (request.Kind == VoiceActionKind.RenameList) ValidateNewName(request.Value, list.Id);
                    return Commit((items, lists, now) =>
                    {
                        if (request.Kind == VoiceActionKind.RenameList)
                        {
                            Replace(lists, list with { Name = request.Value });
                            foreach (var item in members) Replace(items, item with { ListId = list.Id, Group = request.Value });
                        }
                        else if (request.Kind == VoiceActionKind.DeleteList)
                        {
                            var deleted = TaskBin.Delete(list, members, now);
                            Replace(lists, deleted.List);
                            foreach (var item in deleted.Tasks) Replace(items, item);
                        }
                        else
                        {
                            foreach (var item in TaskListCycle.ResetNow(members, now)) Replace(items, item);
                            Replace(lists, list with { LastResetAt = now });
                        }
                    }).Undo;
                });
            }
            case VoiceActionKind.RestoreTask:
            {
                var item = FindTask(request.Target, deleted: true);
                return Plan(request, () =>
                {
                    RequireItem(item);
                    if (item.ListId is long id && state.Settings.TaskLists.Any(l => l.Id == id && l.DeletedAt != null))
                        throw new InvalidOperationException("Restore the deleted list first; its tasks will come back with it.");
                    return Commit((items, _, _) => Replace(items, item with { DeletedAt = null })).Undo;
                });
            }
            case VoiceActionKind.RestoreList:
            {
                var list = FindList(request.Target, deleted: true);
                var members = TaskBin.DeletedWith(list, state.Data.Items);
                return Plan(request, () =>
                {
                    RequireList(list);
                    var current = TaskBin.DeletedWith(list, state.Data.Items);
                    if (!SameItems(members, current)) throw new InvalidOperationException("The deleted list changed. Say the command again.");
                    return Commit((items, lists, now) =>
                    {
                        var restored = TaskBin.Restore(list, items, lists, now);
                        Replace(lists, restored.List);
                        foreach (var item in restored.Tasks) Replace(items, item);
                    }).Undo;
                });
            }
            case VoiceActionKind.DeleteForever:
            {
                var item = FindTask(request.Target, deleted: true);
                return Plan(request, () => { RequireItem(item); state.DeleteForever(item); return null; });
            }
            case VoiceActionKind.EmptyBin:
            {
                var items = state.Data.Items.Where(i => i.DeletedAt != null).ToList();
                var lists = state.Settings.TaskLists.Where(l => l.DeletedAt != null).ToList();
                var calls = (state.Data.Calls ?? new()).Where(c => c.DeletedAt != null).ToList();
                if (items.Count + lists.Count + calls.Count == 0) throw new InvalidOperationException("The Bin is already empty.");
                return Plan(request, () =>
                {
                    bool same = SameItems(items, state.Data.Items.Where(i => i.DeletedAt != null)) &&
                        SameLists(lists, state.Settings.TaskLists.Where(l => l.DeletedAt != null)) &&
                        calls.OrderBy(c => c.Id).Select(c => System.Text.Json.JsonSerializer.Serialize(c, Json.Options)).SequenceEqual(
                            (state.Data.Calls ?? new()).Where(c => c.DeletedAt != null).OrderBy(c => c.Id).Select(c => System.Text.Json.JsonSerializer.Serialize(c, Json.Options)));
                    if (!same) throw new InvalidOperationException("The Bin changed during the countdown. Nothing was permanently removed.");
                    state.EmptyBin(); return null;
                });
            }
            case VoiceActionKind.Search: return page.PrepareVoiceSearch(request.Target);
            case VoiceActionKind.Sort:
            case VoiceActionKind.Filter: return page.PrepareVoiceView(request);
            case VoiceActionKind.Open: return App.Current.Main.PrepareVoiceOpen(request);
            case VoiceActionKind.Setting: return App.Current.Main.PrepareVoiceSetting(request);
            case VoiceActionKind.CheckUpdates:
                return Plan(request, () =>
                {
                    if (App.Updates == null || App.Updates.Busy) throw new InvalidOperationException("The update checker is unavailable or busy.");
                    var undo = App.Current.Main.OpenVoiceUpdates();
                    _ = CheckUpdatesAsync();
                    return undo;
                });
            case VoiceActionKind.Update:
            case VoiceActionKind.Downgrade:
                return Plan(request, () =>
                {
                    if (App.Updates == null || App.Updates.Busy) throw new InvalidOperationException("The updater is unavailable or busy.");
                    _ = OpenVersionsAsync(); return null;
                });
            case VoiceActionKind.SignOut:
                if (App.Cloud?.SignedIn != true) throw new InvalidOperationException("No Google account is signed in.");
                return Plan(request, () => { App.Cloud?.SignOut(); return null; });
            default: throw new InvalidOperationException(request.Problem ?? "That command is not supported.");
        }
    }

    private static PreparedVoice Plan(VoiceRequest request, Func<Action?> run) => new()
    { Preview = VoiceRequests.Preview(request), Held = request.Held, Run = run };

    private static PreparedVoice TextPlan(VoiceRequest request, string original, Func<string, VoiceMutation> apply,
        long itemId, Func<string, VoiceRequest> describe)
    {
        var correction = TypingCorrections.Correct(original, VoiceTypingStore.Current, VoiceTypingStore.Ignored);
        string title = correction.After;
        VoiceMutation? mutation = null;
        return new PreparedVoice
        {
            Preview = VoiceRequests.Preview(describe(title)),
            Correction = correction.Changed ? original + " → " + title : null,
            Run = () => { mutation = apply(title); return mutation.Undo; },
            UndoCorrection = !correction.Changed ? null : () =>
            {
                if (mutation == null) { title = original; return; }
                var current = State.Item(itemId);
                if (current == null || current.DeletedAt != null || current.Title != correction.After)
                    throw new InvalidOperationException("The title changed afterwards; that later edit was kept.");
                State.Upsert(current with { Title = original });
                mutation.ChangeExpectedTitle(itemId, original);
                foreach (var edit in correction.Edits) VoiceTypingStore.Ignored.Add(edit.Before);
                title = original;
            },
        };
    }

    private static Item FindTask(string name, bool deleted = false)
    {
        var matches = State.Data.Items.Where(i => i.Tab == Tab.TASKS && (i.DeletedAt != null) == deleted &&
            !State.Settings.CloudHiddenDeletedItemIds.Contains(i.Id) && VoiceRequests.Key(i.Title) == VoiceRequests.Key(name)).ToList();
        return matches.Count == 1 ? matches[0] : throw new InvalidOperationException(matches.Count == 0
            ? "No task with that exact name was found. Nothing was changed."
            : "Several tasks have that name. Rename one or use the task's on-screen controls; no task was guessed.");
    }

    private static TaskList FindList(string name, bool deleted = false)
    {
        var source = deleted ? State.BinLists : TaskLists.Live(State.Settings.TaskLists);
        var matches = source.Where(l => VoiceRequests.Key(l.Name) == VoiceRequests.Key(name)).ToList();
        return matches.Count == 1 ? matches[0] : throw new InvalidOperationException(matches.Count == 0
            ? "No list with that exact name was found. Nothing was changed."
            : "Several lists have that name. No list was guessed.");
    }

    private static void ValidateNewName(string name, long? except = null)
    {
        if (!TaskLists.ValidName(name) || name.Length > 200) throw new InvalidOperationException("Choose a non-empty list name of at most 200 characters, other than Unsorted.");
        if (TaskLists.Live(State.Settings.TaskLists).Any(l => l.Id != except && VoiceRequests.Key(l.Name) == VoiceRequests.Key(name)))
            throw new InvalidOperationException("A list with that name already exists.");
    }

    private static void RequireItem(Item expected)
    {
        var current = State.Item(expected.Id);
        if (current == null || !VoiceRecordPatch<Item>.SameValue(current, expected))
            throw new InvalidOperationException("That task changed after the command was understood. Say the command again.");
    }

    private static void RequireList(TaskList expected)
    {
        var current = State.Settings.TaskLists.FirstOrDefault(l => l.Id == expected.Id);
        if (current == null || !VoiceRecordPatch<TaskList>.SameValue(current, expected))
            throw new InvalidOperationException("That list changed after the command was understood. Say the command again.");
    }

    private static void RequireMembers(TaskList list, List<Item> expected)
    {
        if (!SameItems(expected, TaskLists.Members(State.Data.Items, list.Id, State.Settings.TaskLists)))
            throw new InvalidOperationException("The tasks in that list changed. Say the command again.");
    }

    private static bool SameItems(IEnumerable<Item> left, IEnumerable<Item> right)
    {
        var a = left.OrderBy(i => i.Id).ToList(); var b = right.OrderBy(i => i.Id).ToList();
        return a.Count == b.Count && a.Zip(b).All(p => p.First.Id == p.Second.Id && VoiceRecordPatch<Item>.SameValue(p.First, p.Second));
    }

    private static bool SameLists(IEnumerable<TaskList> left, IEnumerable<TaskList> right)
    {
        var a = left.OrderBy(i => i.Id).ToList(); var b = right.OrderBy(i => i.Id).ToList();
        return a.Count == b.Count && a.Zip(b).All(p => p.First.Id == p.Second.Id && VoiceRecordPatch<TaskList>.SameValue(p.First, p.Second));
    }

    private static void Replace(List<Item> items, Item item) { int at = items.FindIndex(i => i.Id == item.Id); if (at < 0) throw new InvalidOperationException("The task disappeared."); items[at] = item; }
    private static void Replace(List<TaskList> lists, TaskList list) { int at = lists.FindIndex(l => l.Id == list.Id); if (at < 0) throw new InvalidOperationException("The list disappeared."); lists[at] = list; }

    private static VoiceMutation Commit(Action<List<Item>, List<TaskList>, long> edit)
    {
        var state = State;
        var before = state.TakeSnapshot();
        var items = before.Items.ToList(); var lists = before.Settings.TaskLists.ToList();
        long now = state.Now;
        edit(items, lists, now);
        var oldItems = before.Items.ToDictionary(i => i.Id);
        var oldLists = before.Settings.TaskLists.ToDictionary(l => l.Id);
        items = items.Select(i => !oldItems.TryGetValue(i.Id, out var old) ? i with { UpdatedAt = now }
            : VoiceRecordPatch<Item>.SameValue(old, i) ? old : i with { UpdatedAt = CloudWire.NextStamp(now, old.UpdatedAt) }).ToList();
        lists = lists.Select(l => !oldLists.TryGetValue(l.Id, out var old) ? l with { UpdatedAt = now }
            : VoiceRecordPatch<TaskList>.SameValue(old, l) ? old : l with { UpdatedAt = CloudWire.NextStamp(now, old.UpdatedAt) }).ToList();
        state.Restore(new Snapshot(items, before.Calls, TaskLists.Mirror(before.Settings with { TaskLists = lists })));
        return new VoiceMutation(before, state.TakeSnapshot());
    }

    private static async Task CheckUpdatesAsync()
    {
        try { if (App.Updates != null) await App.Updates.CheckNowAsync(interactive: true); }
        catch { App.Current.Main.Snack("The update check could not finish. Try again from About."); }
    }

    private static async Task OpenVersionsAsync()
    {
        try { await SettingsView.ShowVersionPickerAsync(App.Current.Main); }
        catch { App.Current.Main.Snack("The version picker could not open. No version was installed."); }
    }
}

/// <summary>One command's data delta, not a whole-database rollback. Unrelated edits and fresh cloud data survive Undo.</summary>
internal sealed class VoiceMutation
{
    private readonly Snapshot _before;
    private Snapshot _after;
    public VoiceMutation(Snapshot before, Snapshot after) { _before = before; _after = after; }

    public void ChangeExpectedTitle(long id, string title) =>
        _after = _after with { Items = _after.Items.Select(i => i.Id == id ? i with { Title = title } : i).ToList() };

    public void Undo()
    {
        var state = AppState.Current;
        var current = state.TakeSnapshot();
        var items = current.Items.ToList(); var lists = current.Settings.TaskLists.ToList();
        var oldItems = _before.Items.ToDictionary(i => i.Id);
        var oldLists = _before.Settings.TaskLists.ToDictionary(l => l.Id);
        bool conflict = false; long now = state.Now;
        foreach (var after in _after.Items)
        {
            int index = items.FindIndex(i => i.Id == after.Id);
            if (!oldItems.TryGetValue(after.Id, out var before))
            {
                if (index < 0 || items[index].DeletedAt != null) continue;
                if (!VoiceRecordPatch<Item>.SameValue(items[index], after)) { conflict = true; continue; }
                items[index] = items[index] with { DeletedAt = now, UpdatedAt = CloudWire.NextStamp(now, items[index].UpdatedAt) };
                continue;
            }
            var patch = new VoiceRecordPatch<Item>(before, after);
            if (!patch.HasChanges) continue;
            if (index < 0) { conflict = true; continue; }
            var restored = patch.Undo(items[index], out bool changedLater);
            conflict |= changedLater;
            if (!VoiceRecordPatch<Item>.SameValue(items[index], restored))
                items[index] = restored with { UpdatedAt = CloudWire.NextStamp(now, items[index].UpdatedAt) };
        }
        foreach (var after in _after.Settings.TaskLists)
        {
            int index = lists.FindIndex(l => l.Id == after.Id);
            if (!oldLists.TryGetValue(after.Id, out var before))
            {
                if (after.Id == TaskLists.PendingId || index < 0 || lists[index].DeletedAt != null) continue;
                if (!VoiceRecordPatch<TaskList>.SameValue(lists[index], after) || items.Any(i => i.Tab == Tab.TASKS && i.DeletedAt == null && i.ListId == after.Id))
                { conflict = true; continue; }
                lists[index] = lists[index] with { DeletedAt = now, UpdatedAt = CloudWire.NextStamp(now, lists[index].UpdatedAt) };
                continue;
            }
            var patch = new VoiceRecordPatch<TaskList>(before, after);
            if (!patch.HasChanges) continue;
            if (index < 0) { conflict = true; continue; }
            var restored = patch.Undo(lists[index], out bool changedLater);
            conflict |= changedLater;
            if (!VoiceRecordPatch<TaskList>.SameValue(lists[index], restored))
                lists[index] = restored with { UpdatedAt = CloudWire.NextStamp(now, lists[index].UpdatedAt) };
        }
        state.Restore(new Snapshot(items, current.Calls, TaskLists.Mirror(current.Settings with { TaskLists = lists })));
        if (conflict) App.Current.Main.Snack("Undo kept conflicting later edits. Unchanged parts of the voice command were reversed.");
    }
}
