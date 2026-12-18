using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>
/// Uses the existing checkbox/choice handlers, including their confirmations and theme/update side effects.
/// Detached read views avoid rebuilding the visible Settings page and discarding an unfinished edit. Read-only,
/// ambiguous and unknown settings are rejected; no setting is inferred from a partial match.
/// </summary>
internal static class VoiceSettingsBridge
{
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["textsize"] = "settings-text-scale", ["textscale"] = "settings-text-scale",
        ["buttonsside"] = "settings-buttons-side", ["coloredtext"] = "settings-coloured-text",
        ["colouredtext"] = "settings-coloured-text", ["showaddedday"] = "settings-show-added",
        ["showthedayataskwasadded"] = "settings-show-added", ["popuplayout"] = "settings-popup-layout",
        ["defaultlistsort"] = "settings-default-list-sort", ["defaulttasksort"] = "settings-default-task-sort",
        ["autoupdate"] = "updates-auto", ["betaupdates"] = "updates-beta",
        ["include betaupdates"] = "updates-beta", ["voice"] = "settings-voice-enabled",
        ["voicecommands"] = "settings-voice-enabled", ["undotime"] = "settings-voice-seconds",
        ["voiceundotime"] = "settings-voice-seconds", ["voiceundoseconds"] = "settings-voice-seconds",
        ["popupcorner"] = "settings-voice-corner", ["voicepopupcorner"] = "settings-voice-corner",
        ["autocorrect"] = "settings-typing-spelling", ["autocorrectspelling"] = "settings-typing-spelling",
        ["simplegrammar"] = "settings-typing-grammar", ["grammarcorrections"] = "settings-typing-grammar",
    };

    private sealed record Value(bool? Checked, string? Choice);
    private sealed record Located(Control Control, string Identity);

    public static PreparedVoice Prepare(VoiceRequest request)
    {
        var found = Find(request.Target);
        var before = Read(found.Control);
        var desired = Desired(found.Control, request.Value);
        return new PreparedVoice
        {
            Preview = VoiceRequests.Preview(request),
            Run = () =>
            {
                var current = Find(found.Identity);
                if (Read(current.Control) != before) throw new InvalidOperationException("That setting changed after the command was understood. Say the command again.");
                Write(current.Control, desired);
                var after = Read(Find(found.Identity).Control);
                if (after != desired) throw new InvalidOperationException("That setting was not changed. Complete its existing on-screen confirmation first.");
                return () =>
                {
                    var latest = Find(found.Identity);
                    if (Read(latest.Control) != after) throw new InvalidOperationException("That setting changed again. The later choice was kept.");
                    Write(latest.Control, before);
                };
            },
        };
    }

    private static Located Find(string target)
    {
        string key = VoiceRequests.Key(target);
        if (Aliases.TryGetValue(key, out var alias)) key = VoiceRequests.Key(alias);
        var settings = new SettingsView(); settings.Refresh();
        var root = new StackPanel(); root.Children.Add(settings);
        if (Designs.OwnPages(Theme.Design))
        {
            var updates = new UpdatesPanel(); updates.Rebuild(heading: true); root.Children.Add(updates);
        }
        root.Children.Add(VoiceSettingsPanels.Voice()); root.Children.Add(VoiceSettingsPanels.Typing());
        var found = Walk(root).OfType<Control>().Where(c => c is CheckBox or ComboBox)
            .Select(c => (Control: c, Names: Names(c).Distinct().ToArray()))
            .Where(x => x.Names.Any(n => VoiceRequests.Key(n) == key)).ToList();
        if (found.Count != 1) throw new InvalidOperationException(found.Count == 0
            ? "That setting was not found. Use its full on-screen label; text-entry fields are not voice choices."
            : "That name matches several settings. Use a more specific setting label or change it on screen.");
        var control = found[0].Control;
        if (!control.IsEnabled || control is ComboBox { IsReadOnly: true }) throw new InvalidOperationException("That setting is read-only here. Change the phone-owned choice on your phone.");
        string identity = found[0].Names.FirstOrDefault(n => n.StartsWith("settings-", StringComparison.Ordinal) || n.StartsWith("updates-", StringComparison.Ordinal))
            ?? found[0].Names.First();
        return new Located(control, identity);
    }

    private static IEnumerable<string> Names(Control control)
    {
        string id = AutomationProperties.GetAutomationId(control);
        if (id.Length > 0) yield return id;
        string name = AutomationProperties.GetName(control);
        if (name.Length > 0) yield return name;
        if (control is CheckBox check)
        {
            var label = Label(check.Content);
            if (label.Length > 0) yield return label;
        }
        if (control is ComboBox)
        {
            DependencyObject? parent = LogicalTreeHelper.GetParent(control);
            for (int depth = 0; parent != null && depth < 3; depth++, parent = LogicalTreeHelper.GetParent(parent))
            {
                string parentId = AutomationProperties.GetAutomationId(parent);
                if (parentId.Length > 0) yield return parentId;
                string parentName = AutomationProperties.GetName(parent);
                if (parentName.Length > 0) yield return parentName;
                if (parent is StackPanel panel)
                {
                    var label = panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text;
                    if (!string.IsNullOrWhiteSpace(label)) yield return label;
                }
            }
        }
    }

    private static Value Read(Control control) => control is CheckBox check ? new(check.IsChecked, null)
        : new(null, ChoiceLabel((ComboBox)control, ((ComboBox)control).SelectedItem));

    private static Value Desired(Control control, string value)
    {
        if (control is CheckBox)
        {
            bool? state = VoiceRequests.Key(value) switch { "on" or "true" or "yes" or "enabled" => true,
                "off" or "false" or "no" or "disabled" => false, _ => null };
            return state is bool on ? new Value(on, null) : throw new InvalidOperationException("Say on or off for that switch.");
        }
        var combo = (ComboBox)control;
        string wanted = VoiceRequests.Key(value.Replace("seconds", "", StringComparison.OrdinalIgnoreCase).Trim());
        var matches = combo.Items.Cast<object>().Select(item => ChoiceLabel(combo, item)).Where(label => VoiceRequests.Key(label ?? "") == wanted).Distinct().ToList();
        if (matches.Count != 1) throw new InvalidOperationException("That is not one of the choices for this setting. Use the choice's on-screen label.");
        return new Value(null, matches[0]);
    }

    private static void Write(Control control, Value value)
    {
        if (control is CheckBox check)
        {
            check.IsChecked = value.Checked;
            // Ui.Setting intentionally invokes its action from Click, not Checked/Unchecked.
            check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, check));
        }
        else
        {
            var combo = (ComboBox)control;
            if (value.Choice == null) { combo.SelectedIndex = -1; return; }
            var matches = combo.Items.Cast<object>().Where(item => ChoiceLabel(combo, item) == value.Choice).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException("That choice is no longer available.");
            combo.SelectedItem = matches[0];
        }
    }

    private static string? ChoiceLabel(ComboBox combo, object? item)
    {
        if (item == null) return null;
        if (combo.DisplayMemberPath.Length > 0)
        {
            var property = item.GetType().GetProperty(combo.DisplayMemberPath);
            if (property != null) return Label(property.GetValue(item));
        }
        return Label(item);
    }

    private static string Label(object? value) => value switch
    {
        null => "", string text => text, TextBlock text => text.Text,
        ContentControl content => Label(content.Content),
        Panel panel => panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "",
        _ => value.ToString() ?? "",
    };

    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        yield return root;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject dependency)
                foreach (var nested in Walk(dependency)) yield return nested;
    }
}
