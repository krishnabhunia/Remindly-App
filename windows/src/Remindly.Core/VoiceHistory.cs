namespace Remindly.Core;

public static class VoicePolicy
{
    public static readonly int[] UndoSeconds = { 3, 5, 7, 10, 15, 30, 45, 60 };
    public static readonly string[] Corners = { "Bottom left", "Bottom right", "Top left", "Top right" };
    public static int Duration(int seconds) => UndoSeconds.Contains(seconds) ? seconds : 10;
    public static string Corner(string? corner) => Corners.Contains(corner) ? corner! : Corners[0];
}

public sealed record VoiceHistoryRow(long Id, string Summary, int SecondsLeft, bool Held, bool Applied);

/// <summary>
/// Window-owned UI-thread journal using a monotonic, injectable clock. Independent deadlines start at Stage,
/// not at execution or confirmation. No audio, transcript, callbacks or undo data is ever serialized.
/// </summary>
public sealed class VoiceHistory
{
    private sealed class Entry
    {
        public long Id, Deadline;
        public string Summary = "";
        public bool Held, Applied;
        public Func<Action?>? Run;
        public Action? Reverse;
        public void Forget() { Run = null; Reverse = null; Summary = ""; }
    }
    private readonly Func<long> _clock;
    private readonly List<Entry> _entries = new();
    private long _nextId;
    public event Action? Changed;
    public event Action<string>? Failed;
    public VoiceHistory(Func<long>? clock = null) => _clock = clock ?? (() => Environment.TickCount64);
    public int Count => _entries.Count;
    public IReadOnlyList<VoiceHistoryRow> Rows => _entries.Select(e => new VoiceHistoryRow(e.Id, e.Summary,
        (int)Math.Max(0, Math.Ceiling((e.Deadline - _clock()) / 1000.0)), e.Held, e.Applied)).ToArray();

    public long? Stage(string summary, int seconds, bool held, Func<Action?> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (_entries.Count >= 64) { Failed?.Invoke("There are too many pending voice commands. Undo or cancel one before trying again."); return null; }
        var entry = new Entry { Id = ++_nextId, Summary = summary, Deadline = _clock() + VoicePolicy.Duration(seconds) * 1000L,
            Held = held, Run = run };
        _entries.Add(entry); Changed?.Invoke(); return entry.Id;
    }

    /// <summary>Apply a reversible command after its preview is rendered. Held commands cannot run here.</summary>
    public bool Apply(long id)
    {
        var entry = _entries.FirstOrDefault(e => e.Id == id);
        if (entry == null || entry.Held || entry.Applied) return false;
        if (_clock() >= entry.Deadline) { Remove(entry); Changed?.Invoke(); return false; }
        try
        {
            var run = entry.Run;
            entry.Run = null; entry.Applied = true; // at most once, including re-entrant UI events
            entry.Reverse = run?.Invoke();
            if (!_entries.Contains(entry)) entry.Forget();
            Changed?.Invoke(); return true;
        }
        catch (Exception ex)
        {
            Remove(entry); Report(ex, "That voice command could not finish. Check the current data before trying again.");
            Changed?.Invoke(); return false;
        }
    }

    public bool Undo(long id)
    {
        var entry = _entries.FirstOrDefault(e => e.Id == id);
        if (entry == null || _clock() >= entry.Deadline) return false;
        var reverse = entry.Applied ? entry.Reverse : null;
        Remove(entry);
        try { reverse?.Invoke(); }
        catch (Exception ex) { Report(ex, "That command could not be completely undone. Later edits have been kept."); }
        Changed?.Invoke(); return true;
    }

    public bool UndoLast()
    {
        var entry = _entries.LastOrDefault(e => _clock() < e.Deadline);
        return entry != null && Undo(entry.Id);
    }
    public void UndoAll() { foreach (var id in _entries.Select(e => e.Id).Reverse().ToArray()) Undo(id); }

    public void Tick()
    {
        foreach (var id in _entries.Where(e => _clock() >= e.Deadline).Select(e => e.Id).ToArray())
        {
            var entry = _entries.FirstOrDefault(e => e.Id == id);
            if (entry == null) continue;
            var run = entry.Held ? entry.Run : null;
            Remove(entry);
            try { run?.Invoke(); }
            catch (Exception ex) { Report(ex, "A held voice command could not finish. Nothing will be retried automatically."); }
        }
        Changed?.Invoke();
    }

    /// <summary>Disabling voice cancels held/unapplied commands, while keeping Undo for already applied changes.</summary>
    public void CancelPending()
    {
        foreach (var entry in _entries.Where(e => !e.Applied).ToArray()) Remove(entry);
        Changed?.Invoke();
    }

    /// <summary>Shutdown/account changes discard pending callbacks, never flush them.</summary>
    public void Clear()
    {
        foreach (var entry in _entries) entry.Forget();
        _entries.Clear(); Changed?.Invoke();
    }
    private void Remove(Entry entry) { _entries.Remove(entry); entry.Forget(); }
    private void Report(Exception ex, string fallback) => Failed?.Invoke(ex is InvalidOperationException ? ex.Message : fallback);
}
