namespace Remindly.Core;

public sealed record SettingsTabInfo(string Code, string Label);

/// <summary>Stable settings-tab identifiers shared by navigation, search and the Voice/Typing extension panels.</summary>
public static class SettingsTabs
{
    public const string General = "GENERAL", Appearance = "APPEARANCE", Tasks = "TASKS", Alerts = "ALERTS",
        Voice = "VOICE", Typing = "TYPING", Account = "ACCOUNT", Bin = "BIN", About = "ABOUT";
    public const string Default = General;
    public const string SecGeneral = "general", SecPhone = "phone", SecAppearance = "appearance", SecSharing = "sharing",
        SecPopups = "popups", SecVoice = "voice", SecTyping = "typing", SecAccount = "account", SecProfiles = "profiles",
        SecBackup = "backup", SecBin = "bin", SecUpdates = "updates", SecAbout = "about";

    private static readonly SettingsTabInfo[] Always =
    {
        new(General, "General"), new(Appearance, "Appearance"), new(Tasks, "Tasks & lists"), new(Alerts, "Alerts"),
        new(Voice, "Voice"), new(Typing, "Typing"), new(Account, "Account & sync"),
    };
    private static readonly SettingsTabInfo[] InsideSettings = { new(Bin, "Bin"), new(About, "About & updates") };

    public static IReadOnlyList<SettingsTabInfo> For(string? design) =>
        Designs.OwnPages(design) ? Always : Always.Concat(InsideSettings).ToArray();

    public static string Normalize(string? code, string? design)
    {
        string wanted = (code ?? "").Trim().ToUpperInvariant();
        return For(design).Any(t => t.Code == wanted) ? wanted : Default;
    }

    public static string Label(string? code)
    {
        string wanted = (code ?? "").Trim().ToUpperInvariant();
        return Always.Concat(InsideSettings).FirstOrDefault(t => t.Code == wanted)?.Label ?? Always[0].Label;
    }

    public static string TabOf(string section) => section switch
    {
        SecGeneral or SecPhone => General, SecAppearance => Appearance, SecSharing => Tasks, SecPopups => Alerts,
        SecVoice => Voice, SecTyping => Typing, SecAccount or SecProfiles or SecBackup => Account,
        SecBin => Bin, SecUpdates or SecAbout => About, _ => General,
    };

    public static IReadOnlyList<string> Sections(string? tab, string? design)
    {
        string code = Normalize(tab, design);
        return AllSections(design).Where(s => TabOf(s) == code).ToArray();
    }

    public static IReadOnlyList<string> AllSections(string? design)
    {
        var sections = new List<string> { SecGeneral, SecPhone, SecAppearance, SecSharing, SecPopups, SecVoice, SecTyping,
            SecAccount, SecProfiles, SecBackup };
        if (!Designs.OwnPages(design)) sections.AddRange(new[] { SecBin, SecUpdates, SecAbout });
        return sections;
    }
}
