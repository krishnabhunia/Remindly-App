using System.Text.Json;
using Remindly.Core.Sync;

namespace Remindly.Core;

/// <summary>
/// One preview's exact write set. Only affected records are retained. Validate the whole
/// operation before writing anything, in both directions. Undoing a more recent command
/// restores the previous values with a newer sync stamp, so undo compares values, not stamps.
/// </summary>
public sealed class VoiceTasksChange
{
    private sealed record Edit<T>(T? Before, T After) where T : class;
    private readonly Dictionary<long, Edit<Item>> _items;
    private readonly Dictionary<long, Edit<TaskList>> _lists;
    private readonly Dictionary<long, Edit<CallReminder>> _calls;
    private readonly Dictionary<long, TaskList?> _related;
    private readonly string? _owner;
    private readonly HashSet<string> _silenced;
    private bool _applied, _finished;
    public IEnumerable<long> ItemIds => _items.Keys;
    public IEnumerable<long> CallIds => _calls.Keys;

    public VoiceTasksChange(RemindlyData data, IEnumerable<Item>? items = null, IEnumerable<TaskList>? lists = null,
        IEnumerable<CallReminder>? calls = null, IEnumerable<string>? silence = null)
    {
        _owner = data.Settings.CloudLinkedUid;
        _items = Build(data.Items, items, i => i.Id);
        _lists = Build(data.Settings.TaskLists, lists, l => l.Id);
        _calls = Build(data.Calls ?? new(), calls, c => c.Id);
        if (_calls.Values.Any(e => e.Before == null)) throw new ArgumentException("Only existing calls can be restored.", nameof(calls));
        _silenced = (silence ?? []).Except(data.FiredKeys).ToHashSet();
        _related = _items.Values.SelectMany(e => new[] { e.Before, e.After })
            .Where(i => i is { Tab: Tab.TASKS, ListId: not null })
            .Select(i => i!.ListId!.Value).Distinct().Where(id => !_lists.ContainsKey(id))
            .ToDictionary(id => id, id => data.Settings.TaskLists.FirstOrDefault(l => l.Id == id));
    }

    private static Dictionary<long, Edit<T>> Build<T>(IEnumerable<T> current, IEnumerable<T>? next, Func<T, long> id)
        where T : class
    {
        if (next == null) return new();
        var original = current.ToDictionary(id);
        return next.ToDictionary(id, value => new Edit<T>(original.GetValueOrDefault(id(value)), value));
    }

    // Array-valued properties in wire records do not have value equality after a cloud round trip.
    private static bool Same<T>(T? a, T? b) where T : class =>
        Equals(a, b) || (a != null && b != null && JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b));

    // Editing a title and editing its notes are independent. Keep later edits to untouched
    // text fields. Creations and Bin transitions require the entire affected record intact.
    private static Item KeepText(Edit<Item> edit, Item candidate, Item current)
    {
        if (edit.Before is not { } old || old.DeletedAt != edit.After.DeletedAt) return candidate;
        return candidate with
        {
            Title = old.Title == edit.After.Title ? current.Title : candidate.Title,
            Notes = old.Notes == edit.After.Notes ? current.Notes : candidate.Notes
        };
    }

    private static bool Matches<T>(Dictionary<long, Edit<T>> edits, IEnumerable<T> current, Func<T, long> id,
        Func<T, T> unstamped, bool undo, Func<Edit<T>, T, T, T>? keep = null) where T : class
    {
        if (edits.Count == 0) return true;
        var rows = current.ToDictionary(id);
        foreach (var (key, edit) in edits)
        {
            var row = rows.GetValueOrDefault(key);
            if (!undo)
            {
                if (!Same(edit.Before, row)) return false;
                continue;
            }
            if (row == null || !Same(unstamped(keep?.Invoke(edit, edit.After, row) ?? edit.After), unstamped(row)))
                return false;
        }
        return true;
    }

    public bool CanApply(RemindlyData data, bool undo = false)
    {
        var settings = data.Settings;
        if (_finished || undo != _applied || settings.CloudLinkedUid != _owner ||
            !Matches(_items, data.Items, i => i.Id, i => i with { UpdatedAt = 0 }, undo, KeepText) ||
            !Matches(_lists, settings.TaskLists, l => l.Id, l => l with { UpdatedAt = 0 }, undo) ||
            !Matches(_calls, data.Calls ?? [], c => c.Id, c => c with { UpdatedAt = 0 }, undo)) return false;

        if (settings.CloudHiddenDeletedItemIds.Any(_items.ContainsKey) ||
            settings.CloudHiddenDeletedCallIds.Any(_calls.ContainsKey) ||
            settings.BinHiddenTaskListIds.Any(_lists.ContainsKey)) return false;

        foreach (var (id, expected) in _related)
        {
            var actual = settings.TaskLists.FirstOrDefault(x => x.Id == id);
            if (actual?.Name != expected?.Name || actual?.DeletedAt != expected?.DeletedAt ||
                actual?.Type != expected?.Type) return false;
        }

        foreach (var (id, edit) in _lists)
        {
            var (from, to) = undo ? (edit.After, edit.Before) : (edit.Before, edit.After);
            if (undo && id == TaskLists.PendingId) continue; // Implicit destination can be shared by later additions.
            if (to is { DeletedAt: null } && TaskLists.Live(settings.TaskLists)
                    .Any(l => l.Id != id && l.Name.Equals(to.Name, StringComparison.OrdinalIgnoreCase))) return false;
            // Never orphan or silently rename tasks added to a list since preview or since Apply.
            if (from != null && (to == null || from.Name != to.Name || from.DeletedAt != to.DeletedAt))
            {
                var members = from.DeletedAt != null ? TaskBin.DeletedWith(from, data.Items)
                    : TaskLists.Members(data.Items, id, settings.TaskLists);
                if (members.Any(i => !_items.ContainsKey(i.Id))) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Revert a spelling correction without reverting the voice command itself. Keep the
    /// expected values in step so a later Undo of the entire command remains safe.
    /// </summary>
    public bool TryReplaceText(RemindlyData data, VoiceTextField field, string value, long now)
    {
        value = value.Trim();
        if (!CanApply(data, undo: true) || string.IsNullOrWhiteSpace(value)) return false;
        var items = new List<Item>();
        var lists = new List<TaskList>();
        if (field == VoiceTextField.ListName)
        {
            if (!TaskLists.ValidName(value) || _lists.Count != 1 ||
                VoiceTasksGrammar.BareListName(value) == TaskLists.PendingName) return false;
            var list = _lists.Values.Single().After;
            if (TaskLists.IsPending(list, data.Settings.TaskLists)) return false;
            lists.Add(list with { Name = value });
            items.AddRange(TaskLists.Members(data.Items, list.Id, data.Settings.TaskLists)
                .Select(i => i with { Group = value }));
        }
        else
        {
            if (_items.Count != 1) return false;
            var target = _items.Values.Single();
            var item = data.Items.Single(i => i.Id == target.After.Id);
            if (field == VoiceTextField.Notes ? item.Notes != target.After.Notes : item.Title != target.After.Title)
                return false;
            items.Add(field == VoiceTextField.Notes ? item with { Notes = value } : item with { Title = value });
        }
        if (items.Any(i => !_items.ContainsKey(i.Id))) return false;
        if (!new VoiceTasksChange(data, items, lists).TryApply(data, now)) return false;
        foreach (var item in items)
        {
            var edit = _items[item.Id];
            var after = field switch
            {
                VoiceTextField.Title => edit.After with { Title = value },
                VoiceTextField.Notes => edit.After with { Notes = value },
                _ => edit.After with { Group = value }
            };
            _items[item.Id] = edit with { After = after };
        }
        foreach (var list in lists) _lists[list.Id] = _lists[list.Id] with { After = list };
        return true;
    }

    /// <summary>Apply atomically on the owning UI thread. The caller persists and refreshes once.</summary>
    public bool TryApply(RemindlyData data, long now, bool undo = false)
    {
        if (!CanApply(data, undo)) return false;
        var settings = data.Settings;
        var hiddenItems = new HashSet<long>();
        var hiddenLists = new HashSet<long>();
        if (_items.Count > 0)
        {
            var current = data.Items.ToDictionary(i => i.Id);
            foreach (var (id, edit) in _items)
            {
                long stamp = CloudWire.NextStamp(now, current.GetValueOrDefault(id)?.UpdatedAt ?? 0);
                var replacement = undo ? edit.Before : edit.After;
                if (replacement != null)
                {
                    if (undo) replacement = KeepText(edit, replacement, current[id]);
                    current[id] = replacement with { UpdatedAt = stamp };
                }
                else if (!settings.CloudSyncSetupComplete) current.Remove(id);
                else
                {
                    // A synced add must be undone by a hidden tombstone, or Android can resurrect it.
                    current[id] = edit.After with { UpdatedAt = stamp, DeletedAt = stamp };
                    hiddenItems.Add(id);
                }
            }
            data.Items = current.Values.ToList();
        }
        if (_calls.Count > 0)
        {
            data.Calls = (data.Calls ?? []).Select(c => _calls.TryGetValue(c.Id, out var edit)
                ? (undo ? edit.Before! : edit.After) with { UpdatedAt = CloudWire.NextStamp(now, c.UpdatedAt) } : c).ToList();
        }
        if (_lists.Count > 0)
        {
            var current = settings.TaskLists.ToDictionary(l => l.Id);
            foreach (var (id, edit) in _lists)
            {
                if (undo && id == TaskLists.PendingId &&
                    TaskLists.Members(data.Items, id, settings.TaskLists).Count > 0) continue;
                long stamp = CloudWire.NextStamp(now, current.GetValueOrDefault(id)?.UpdatedAt ?? 0);
                var replacement = undo ? edit.Before : edit.After;
                if (replacement != null) current[id] = replacement with { UpdatedAt = stamp };
                else if (!settings.CloudSyncSetupComplete) current.Remove(id);
                else
                {
                    current[id] = edit.After with { UpdatedAt = stamp, DeletedAt = stamp };
                    if (id != TaskLists.PendingId) hiddenLists.Add(id);
                }
            }
            settings = TaskLists.Mirror(settings with { TaskLists = current.Values.ToList() });
        }
        if (hiddenItems.Count > 0)
            settings = settings with { CloudHiddenDeletedItemIds = settings.CloudHiddenDeletedItemIds.Union(hiddenItems).ToList() };
        if (hiddenLists.Count > 0)
            settings = settings with { BinHiddenTaskListIds = settings.BinHiddenTaskListIds.Union(hiddenLists).ToList() };
        data.Settings = settings;
        if (_silenced.Count != 0)
            data.FiredKeys = undo ? data.FiredKeys.Except(_silenced).ToList() : Reminders.TrimFired(data.FiredKeys.Union(_silenced).ToList());
        _applied = true;
        _finished = undo;
        return true;
    }
}

public enum VoiceTextField { Title, Notes, ListName }
