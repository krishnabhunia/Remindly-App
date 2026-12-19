namespace Remindly.Core;

/// <summary>One tab of the Settings page: its code (stored) and the words on the tab.</summary>
public sealed record SettingsTabInfo(string Code, string Label);

/// <summary>
/// Settings in tabs (2.39, option A: tabs on top). Every design has General · Appearance · Tasks &amp; lists · Alerts ·
/// Account &amp; sync. Designs that keep the Bin and About inside Settings (B, C and D) get two more tabs for them;
/// design A has both as pages of their own. The page opens on the tab used last, kept on this PC only.
/// Design A also has Typing (the spelling and grammar check before a task is added, 19 Dec 2026), before Account &amp; sync.
/// </summary>
public static class SettingsTabs
{
    public const string General = "GENERAL";
    public const string Appearance = "APPEARANCE";
    public const string Tasks = "TASKS";
    public const string Alerts = "ALERTS";
    public const string Typing = "TYPING";
    public const string Account = "ACCOUNT";
    public const string Bin = "BIN";
    public const string About = "ABOUT";
    public const string Default = General;

    // The sections of the Settings page; each one sits on exactly one tab.
    public const string SecGeneral = "general";
    public const string SecPhone = "phone";
    public const string SecAppearance = "appearance";
    public const string SecSharing = "sharing";
    public const string SecPopups = "popups";
    public const string SecTyping = "typing";
    public const string SecAccount = "account";
    public const string SecProfiles = "profiles";
    public const string SecBackup = "backup";
    public const string SecBin = "bin";
    public const string SecUpdates = "updates";
    public const string SecAbout = "about";

    private static readonly SettingsTabInfo[] Always =
    {
        new(General, "General"),
        new(Appearance, "Appearance"),
        new(Tasks, "Tasks & lists"),
        new(Alerts, "Alerts"),
        new(Account, "Account & sync"),
    };

    private static readonly SettingsTabInfo TypingTab = new(Typing, "Typing");

    /// <summary>Design A: the five tabs with Typing before Account &amp; sync.</summary>
    private static readonly SettingsTabInfo[] WithTyping = Always.Take(4).Append(TypingTab).Append(Always[4]).ToArray();

    private static readonly SettingsTabInfo[] InsideSettings =
    {
        new(Bin, "Bin"),
        new(About, "About & updates"),
    };

    /// <summary>The tabs of a design, in the order they are shown.</summary>
    public static IReadOnlyList<SettingsTabInfo> For(string? design) =>
        Designs.OwnPages(design) ? (TextCheckRules.Offered(design) ? WithTyping : Always) : Always.Concat(InsideSettings).ToArray();

    /// <summary>The tab to show: the stored one when this design has it, General otherwise.</summary>
    public static string Normalize(string? code, string? design)
    {
        var wanted = (code ?? "").Trim().ToUpperInvariant();
        return For(design).Any(t => t.Code == wanted) ? wanted : Default;
    }

    public static string Label(string? code)
    {
        var wanted = (code ?? "").Trim().ToUpperInvariant();
        return Always.Append(TypingTab).Concat(InsideSettings).FirstOrDefault(t => t.Code == wanted)?.Label ?? Always[0].Label;
    }

    /// <summary>The tab a section sits on.</summary>
    public static string TabOf(string section) => section switch
    {
        SecGeneral or SecPhone => General,
        SecAppearance => Appearance,
        SecSharing => Tasks,
        SecPopups => Alerts,
        SecTyping => Typing,
        SecAccount or SecProfiles or SecBackup => Account,
        SecBin => Bin,
        SecUpdates or SecAbout => About,
        _ => General,
    };

    /// <summary>The sections of a tab in a design, top to bottom.</summary>
    public static IReadOnlyList<string> Sections(string? tab, string? design)
    {
        var code = Normalize(tab, design);
        return AllSections(design).Where(s => TabOf(s) == code).ToArray();
    }

    /// <summary>Every section a design shows, in page order. Design A has no Bin, Updates or About section here.</summary>
    public static IReadOnlyList<string> AllSections(string? design)
    {
        var list = new List<string> { SecGeneral, SecPhone, SecAppearance, SecSharing, SecPopups, SecAccount, SecProfiles, SecBackup };
        if (TextCheckRules.Offered(design)) list.Insert(list.IndexOf(SecAccount), SecTyping);
        if (!Designs.OwnPages(design)) list.AddRange(new[] { SecBin, SecUpdates, SecAbout });
        return list;
    }
}
