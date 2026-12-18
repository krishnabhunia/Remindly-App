using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>
/// The v2.40.2 workspace suite is retained unchanged. Its four exact five/seven-tab assertions predate the
/// approved Voice and Typing tabs. Re-evaluate only those named assertions against the complete new label,
/// ordering, count and model contract. Every other baseline result passes through unchanged, including failures.
/// This adapter does not suppress failures: missing, extra, misordered or incorrectly named tabs fail the suite.
/// </summary>
internal static class SettingsTabRegression
{
    public static void Check(MainWindow main, bool original, string message, Action<bool, string> report)
    {
        string[] oldMessages =
        {
            "Tabs A: Settings has five tabs: General, Appearance, Tasks & lists, Alerts, Account & sync",
            "Tabs B: Settings has the five tabs and then Bin and About & updates",
            "Tabs C: Settings has the five tabs and then Bin and About & updates",
            "Tabs D: Settings has the five tabs and then Bin and About & updates",
        };
        int index = Array.IndexOf(oldMessages, message);
        if (index < 0) { report(original, message); return; }
        var design = Designs.All.Single(d => d.Letter == "ABCD"[index].ToString());
        string[] common = { "General", "Appearance", "Tasks & lists", "Alerts", "Voice", "Typing", "Account & sync" };
        var expected = Designs.OwnPages(design.Code) ? common : common.Concat(new[] { "Bin", "About & updates" }).ToArray();
        var tabs = Find(main, "settings-tabs") as WrapPanel;
        var actual = tabs?.Children.OfType<RadioButton>().Select(b => b.Content as string ?? "").ToArray() ?? Array.Empty<string>();
        bool valid = main.Design == design.Code && tabs?.IsVisible == true && actual.SequenceEqual(expected)
            && actual.SequenceEqual(SettingsTabs.For(design.Code).Select(t => t.Label));
        report(valid, $"Tabs {design.Letter}: Settings has exactly {expected.Length} correctly ordered tabs, including Voice and Typing");
    }

    private static DependencyObject? Find(DependencyObject root, string id)
    {
        if (AutomationProperties.GetAutomationId(root) == id) return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find(VisualTreeHelper.GetChild(root, i), id) is { } found) return found;
        return null;
    }
}
