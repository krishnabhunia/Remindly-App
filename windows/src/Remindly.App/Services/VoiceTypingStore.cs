using System.IO;
using System.Text.Json;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>Profile-local preferences and explicitly saved dictionary words. Never stores audio or transcripts.</summary>
internal static class VoiceTypingStore
{
    private static string? _loadedPath;
    private static VoiceTypingOptions _current = new();
    public static event Action? Changed;
    public static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase);
    private static string FilePath => Path.Combine(AppPaths.DataRoot, "voice-typing.json");

    public static VoiceTypingOptions Current
    {
        get
        {
            if (_loadedPath == FilePath) return _current;
            _loadedPath = FilePath;
            Ignored.Clear();
            try
            {
                _current = File.Exists(FilePath)
                    ? (JsonSerializer.Deserialize<VoiceTypingOptions>(File.ReadAllText(FilePath), Json.Options) ?? new()).Clean()
                    : new();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                _current = new();
                // Preserve the unreadable file; do not log its contents or replace it merely by opening a page.
            }
            return _current;
        }
    }

    public static void Update(Func<VoiceTypingOptions, VoiceTypingOptions> change)
    {
        var next = change(Current).Clean();
        Directory.CreateDirectory(AppPaths.DataRoot);
        var temporary = FilePath + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(next, Json.Options));
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null);
            else File.Move(temporary, FilePath);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        _current = next;
        Changed?.Invoke();
    }

    public static bool AddWord(string text)
    {
        var word = PersonalWords.Normalize(text);
        if (word == null) return false;
        if (PersonalWords.Contains(Current.Dictionary, word)) return true;
        if (Current.Dictionary.Count >= 5000) throw new InvalidOperationException("The personal dictionary can hold 5,000 words.");
        Update(s => s with { Dictionary = s.Dictionary.Append(word).ToList() });
        return true;
    }

    public static void ClearAccountWords()
    {
        Ignored.Clear();
        Update(s => s with { Dictionary = new() });
    }
}
