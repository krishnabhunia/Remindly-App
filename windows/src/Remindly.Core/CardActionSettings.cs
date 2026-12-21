namespace Remindly.Core;

/// <summary>Task action popup preferences for this PC. Times are in milliseconds.</summary>
public sealed record CardActionSettings
{
    public const string Floating = "FLOATING", Expanding = "EXPANDING", ReplaceLabels = "REPLACE_LABELS";

    public string Style { get; init; } = Floating;
    public bool Above { get; init; }
    public bool Fade { get; init; } = true;
    public int FadeInMs { get; init; } = 150;
    public int FadeOutMs { get; init; } = 200;
    public int ShowDelayMs { get; init; } = 150;
    public int HideDelayMs { get; init; } = 300;

    public static IReadOnlyList<int> FadeTimes { get; } = [100, 150, 200, 300, 500];
    public static IReadOnlyList<int> ShowDelays { get; } = [0, 150, 300, 500];
    public static IReadOnlyList<int> HideDelays { get; } = [0, 300, 500, 1000];

    private static readonly CardActionSettings Defaults = new();

    /// <summary>Recover individual invalid values without discarding the user's other choices.</summary>
    public static CardActionSettings Normalize(CardActionSettings? settings)
    {
        if (settings == null) return Defaults;
        return settings with
        {
            Style = settings.Style?.Trim().ToUpperInvariant() switch
            {
                Expanding => Expanding,
                ReplaceLabels => ReplaceLabels,
                _ => Floating,
            },
            FadeInMs = FadeTimes.Contains(settings.FadeInMs) ? settings.FadeInMs : Defaults.FadeInMs,
            FadeOutMs = FadeTimes.Contains(settings.FadeOutMs) ? settings.FadeOutMs : Defaults.FadeOutMs,
            ShowDelayMs = ShowDelays.Contains(settings.ShowDelayMs) ? settings.ShowDelayMs : Defaults.ShowDelayMs,
            HideDelayMs = HideDelays.Contains(settings.HideDelayMs) ? settings.HideDelayMs : Defaults.HideDelayMs,
        };
    }
}
