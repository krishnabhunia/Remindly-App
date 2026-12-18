using System.Text.RegularExpressions;

namespace Remindly.Core;

public sealed record PersonalWord(string Word, long UpdatedAt, bool Removed = false);

/// <summary>Per-word last edit wins. Phone and PC keep removals to block resurrection by older backups.</summary>
public static class PersonalDictionary
{
    private static readonly Regex SingleWord = new(@"\A\p{L}[\p{L}\p{M}]*(?:['’\-]\p{L}[\p{L}\p{M}]*)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool Valid(string? word) => word is { Length: > 0 and <= 64 } && SingleWord.IsMatch(word);

    public static List<PersonalWord> Merge(IEnumerable<PersonalWord>? local, IEnumerable<PersonalWord>? incoming = null)
    {
        var winners = new SortedDictionary<string, PersonalWord>(StringComparer.Ordinal);
        foreach (var item in (local ?? []).Concat(incoming ?? []))
        {
            if (item == null || !Valid(item.Word) || item.UpdatedAt <= 0 || item.UpdatedAt == long.MaxValue) continue;
            string key = item.Word.Normalize().ToLowerInvariant();
            if (!winners.TryGetValue(key, out var other) || item.UpdatedAt > other.UpdatedAt ||
                (item.UpdatedAt == other.UpdatedAt && (item.Removed != other.Removed
                    ? item.Removed : string.CompareOrdinal(item.Word, other.Word) > 0)))
                winners[key] = item;
        }
        return winners.Values.ToList();
    }

    public static List<PersonalWord> Change(IEnumerable<PersonalWord>? words, string word, bool remove, long now)
    {
        var clean = Merge(words);
        word = word.Trim().Normalize();
        if (!Valid(word)) return clean;
        var old = clean.Find(x => x.Word.Normalize().Equals(word, StringComparison.OrdinalIgnoreCase));
        if (old?.Removed == remove || (remove && old == null)) return clean;
        long stamp = Math.Max(now, (old?.UpdatedAt ?? 0) + 1);
        return Merge(clean, [new PersonalWord(word, stamp, remove)]);
    }
}
