namespace Remindly.App.Services;

/// <summary>One bound action. Resolution is read-only. Apply returns the inverse, or null for a stale target.</summary>
internal sealed record VoicePlan(string Summary, Func<Func<bool>?> Apply, bool Held = false, string? Problem = null,
    IReadOnlyList<VoicePlan>? Choices = null, Action<string>? ReplaceText = null)
{
    public static VoicePlan Error(string message) => new("", () => null, Problem: message);
}
