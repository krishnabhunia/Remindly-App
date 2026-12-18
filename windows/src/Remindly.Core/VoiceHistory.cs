namespace Remindly.Core;

/// <summary>In-memory actions for one window. Time is monotonic. A deadline never depends on a subsequent preference.</summary>
public sealed class VoiceHistory
{
    public sealed class Entry
    {
        internal Entry(string label, long now, int seconds, bool held, Func<Func<bool>?> apply)
        {
            Label = label;
            Deadline = now + seconds * 1000L;
            Ready = held ? Deadline : now + 1000;
            Held = held;
            Apply = apply;
        }
        public string Label { get; internal set; }
        public bool Held { get; }
        public long Deadline { get; }
        internal long Ready { get; }
        internal Func<Func<bool>?>? Apply;
        internal Func<bool>? Reverse;
        public bool Pending => Apply != null;
        public int SecondsLeft(long now) => (int)Math.Max(0, (Deadline - now + 999) / 1000);
    }

    private readonly List<Entry> _entries = new();
    public IReadOnlyList<Entry> Entries => _entries;
    public event Action<string>? Problem;
    public Entry Schedule(string label, long now, int seconds, bool held, Func<Func<bool>?> apply)
    {
        var entry = new Entry(label, now, VoicePreferences.UndoTimes.Contains(seconds) ? seconds : 10, held, apply);
        _entries.Insert(0, entry);
        return entry;
    }

    public void Clear() => _entries.Clear();

    public void Advance(long now, Func<long>? clock = null)
    {
        foreach (var entry in _entries.AsEnumerable().Reverse().ToArray())
        {
            if (!_entries.Contains(entry)) continue;
            now = clock?.Invoke() ?? now;
            // Never commit a reversible operation late (e.g. returning from sleep without time to undo).
            if (now >= entry.Deadline && !entry.Held) { _entries.Remove(entry); continue; }
            if (now < entry.Ready || entry.Apply == null) continue;
            var apply = entry.Apply;
            entry.Apply = null; // A nested dialog may pump the dispatcher. Never dispatch this entry twice.
            if (entry.Held) _entries.Remove(entry);
            try { entry.Reverse = apply(); }
            catch (Exception) { entry.Reverse = null; }
            if (entry.Reverse != null) continue;
            _entries.Remove(entry);
            Problem?.Invoke("The action could not finish. Check the selection and try again.");
        }
    }

    public bool Undo(Entry entry, long now)
    {
        if (!_entries.Contains(entry) || now >= entry.Deadline) return false;
        if (!entry.Pending)
        {
            try
            {
                if (entry.Reverse?.Invoke() == true) { _entries.Remove(entry); return true; }
            }
            catch (Exception) { /* Never log the dictated text. */ }
            Problem?.Invoke("This changed again. Undo the newer change first or review the item.");
            return false;
        }
        return _entries.Remove(entry);
    }

    public void UndoAll(long now)
    {
        foreach (var entry in _entries.OrderByDescending(e => e.Pending).ToArray()) Undo(entry, now);
    }
}
