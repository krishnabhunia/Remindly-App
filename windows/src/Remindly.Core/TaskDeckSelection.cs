namespace Remindly.Core;

/// <summary>One selection per Tasks page. References in Today's Pending share the same ID.</summary>
public sealed class TaskDeckSelection
{
    private readonly HashSet<long> _ids = new();
    private long? _anchor;
    private List<long> _visible = new();

    public int Count => _ids.Count;
    public int Available => _visible.Count;
    public bool Contains(long id) => _ids.Contains(id);

    public void Show(IEnumerable<long> visible)
    {
        _visible = visible.Distinct().ToList();
        _ids.IntersectWith(_visible);
        if (_anchor is long id && !_visible.Contains(id)) _anchor = null;
    }

    public void All(bool selected)
    {
        _ids.Clear();
        _anchor = null;
        if (selected) _ids.UnionWith(_visible);
    }

    public void Tick(long id, bool selected, bool extend)
    {
        int index = _visible.IndexOf(id);
        if (index < 0) return;
        int start = extend && _anchor is long anchor ? _visible.IndexOf(anchor) : -1;
        if (start < 0) { start = index; _anchor = id; }
        for (int i = Math.Min(start, index); i <= Math.Max(start, index); i++)
            if (selected) _ids.Add(_visible[i]); else _ids.Remove(_visible[i]);
    }
}

public enum DeckAction { Done, Reopen, Snooze, Wake, Today, Move, Priority, Link, Unlink, Delete }

/// <summary>Apply the same task, date, recurrence and list rules as a single action.</summary>
public static class TaskBatch
{
    public static bool CanApply(DeckAction action, Item t, List<TaskList> lists, long now) =>
        t.Tab == Tab.TASKS && t.DeletedAt == null && (action switch
        {
            DeckAction.Done or DeckAction.Today => !t.Done,
            DeckAction.Reopen => t.Done,
            DeckAction.Snooze => !t.Done && t.DueAt.HasValue && !(t.SnoozedUntil > now),
            DeckAction.Wake => !t.Done && t.SnoozedUntil > now,
            DeckAction.Link => !TaskLists.InPending(t, lists),
            DeckAction.Unlink => TaskLists.InPending(t, lists),
            _ => true,
        });

    public static Item Apply(DeckAction action, Item t, AppSettings settings, long now,
        Priority? priority = null, long? destination = null)
    {
        var lists = settings.TaskLists;
        if (!CanApply(action, t, lists, now)) return t;
        var phone = settings.Phone ?? new PhonePrefs();
        switch (action)
        {
            case DeckAction.Done: return ItemRules.Complete(t, now).Item;
            case DeckAction.Reopen: return ItemRules.Revive(t, now);
            case DeckAction.Snooze: return t with { SnoozedUntil = Reminders.SnoozeTarget(now, phone.SnoozeMinutes) };
            case DeckAction.Wake: return t with { SnoozedUntil = null };
            case DeckAction.Today: return DesktopViews.MoveToTodayAt(t, now, phone.DueMinuteOfDay);
            case DeckAction.Priority: return t with { Priority = priority };
            case DeckAction.Link: return TaskLists.AddToPending(t, lists, now);
            case DeckAction.Unlink: return TaskLists.RemoveFromPending(t, lists);
            case DeckAction.Delete: return t with { DeletedAt = now };
            case DeckAction.Move:
                if (destination == null || (TaskLists.HomeIdOf(t, lists) ?? TaskLists.UngroupedId) == destination) return t;
                var target = TaskLists.Live(lists).FirstOrDefault(l => l.Id == destination);
                if (destination != TaskLists.UngroupedId && (target == null || TaskLists.IsPending(target, lists))) return t;
                var moved = TaskLists.MoveTo(t, target, lists);
                return TaskListCycle.IsRecursive(target) && moved.RepeatMode != "OFF"
                    ? moved with { RepeatMode = "OFF", RepeatCount = null, RepeatDone = 0 } : moved;
            default: throw new ArgumentOutOfRangeException(nameof(action));
        }
    }
}
