using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>Builds the Voice and Typing extension panels without replacing the existing Settings sections.</summary>
internal static class VoiceSettingsPanels
{
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        TypingAssist.Install();
    }

    /// <summary>
    /// Settings.Refresh replaces its panel objects, including collapsed tabs. Populate those logical children
    /// on the owner's layout pass rather than waiting for a collapsed panel's Loaded event. At most nine direct
    /// panel children are examined; populated panels are untouched, preserving their edits and keyboard focus.
    /// </summary>
    public static void Watch(MainWindow main)
    {
        void Fill(object? sender, EventArgs e)
        {
            if (main.Page.Content is not SettingsView view) return;
            var scroll = view.Children.OfType<ScrollViewer>().FirstOrDefault();
            if (scroll?.Content is not StackPanel root) return;
            foreach (var panel in root.Children.OfType<StackPanel>())
            {
                if (panel.Children.Count != 0) continue;
                switch (AutomationProperties.GetAutomationId(panel))
                {
                    case "settings-panel-voice": panel.Children.Add(Voice()); break;
                    case "settings-panel-typing": panel.Children.Add(Typing()); break;
                }
            }
        }
        main.LayoutUpdated += Fill;
        main.Closed += (_, _) => main.LayoutUpdated -= Fill;
    }

    public static FrameworkElement Voice()
    {
        var options = VoiceTypingStore.Current;
        var body = Ui.Stack(Ui.Header("Voice"), Ui.Sub("Offline on this PC. English (India) is preferred, then another installed English recogniser. No wake word, saved audio or command history."));
        body.Margin = new Thickness(0, 16, 0, 16);
        body.Children.Add(WorkspaceUi.Identify(Ui.Setting("Enable voice commands", options.VoiceEnabled,
            on => Save(s => s with { VoiceEnabled = on })), "settings-voice-enabled", "Enable voice commands"));
        body.Children.Add(Ui.Sub("Press Voice or Ctrl+Space on Tasks. Every recognised command has its own countdown. Permanent deletion, Empty Bin, update, downgrade and sign-out are held until it ends."));
        var seconds = new ComboBox { MinWidth = 100, ItemsSource = VoicePolicy.UndoSeconds, SelectedItem = options.UndoSeconds };
        WorkspaceUi.Identify(seconds, "settings-voice-seconds", "Voice Undo seconds");
        seconds.SelectionChanged += (_, _) => { if (seconds.SelectedItem is int value) Save(s => s with { UndoSeconds = value }); };
        var corner = new ComboBox { MinWidth = 160, ItemsSource = VoicePolicy.Corners, SelectedItem = options.PopupCorner };
        WorkspaceUi.Identify(corner, "settings-voice-corner", "Voice popup corner");
        corner.SelectionChanged += (_, _) => { if (corner.SelectedItem is string value) Save(s => s with { PopupCorner = value }); };
        body.Children.Add(Ui.Row(Ui.Sub("Undo time (seconds) "), seconds));
        body.Children.Add(Ui.Row(Ui.Sub("Popup corner "), corner));
        body.Children.Add(Ui.Sub("Changing the duration affects new commands only. The popup stays inside the page, away from the navigation menu."));
        body.Children.Add(WorkspaceUi.Identify(Ui.Btn("What can I say?", () => Ui.Info(VoiceRequests.Help)), "voice-help", "What can I say?"));
        return body;
    }

    public static FrameworkElement Typing()
    {
        var options = VoiceTypingStore.Current;
        var body = Ui.Stack(Ui.Header("Typing"), Ui.Sub("Conservative spelling and simple grammar corrections run offline. Names in your personal dictionary are never changed."));
        body.Margin = new Thickness(0, 16, 0, 16);
        body.Children.Add(WorkspaceUi.Identify(Ui.Setting("Auto-correct spelling", options.AutoCorrect,
            on => Save(s => s with { AutoCorrect = on })), "settings-typing-spelling", "Auto-correct spelling"));
        body.Children.Add(WorkspaceUi.Identify(Ui.Setting("Simple grammar corrections", options.SimpleGrammar,
            on => Save(s => s with { SimpleGrammar = on })), "settings-typing-grammar", "Simple grammar corrections"));
        body.Children.Add(Ui.Sub("Typing corrections appear with old → new and Undo correction. Right-click a word for spelling suggestions, Add to dictionary or Ignore for this session."));
        body.Children.Add(Ui.Header("Personal dictionary"));
        body.Children.Add(Ui.Sub("This draft saves words in this profile on this PC. Synchronising dictionary words with the phone is not implemented yet."));
        var word = WorkspaceUi.Identify(new TextBox { MinWidth = 180, MaxLength = 64 }, "typing-dictionary-word", "New dictionary word");
        var words = WorkspaceUi.Identify(new ListBox { MinHeight = 120, MaxHeight = 280, ItemsSource = options.Dictionary }, "typing-dictionary", "Personal dictionary");
        void RefreshWords() => words.ItemsSource = VoiceTypingStore.Current.Dictionary;
        void Add()
        {
            try
            {
                if (!VoiceTypingStore.AddWord(word.Text)) { Ui.Info("Enter one word of up to 64 characters. Letters, numbers, apostrophes and hyphens are accepted."); return; }
                word.Clear(); RefreshWords();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException) { Ui.Info("The dictionary could not be saved. " + ex.Message); }
        }
        body.Children.Add(Ui.Row(word, Ui.Btn("Add word", Add)));
        body.Children.Add(words);
        body.Children.Add(Ui.Btn("Remove selected word", () =>
        {
            if (words.SelectedItem is not string selected) return;
            Save(s => s with { Dictionary = s.Dictionary.Where(w => !w.Equals(selected, StringComparison.OrdinalIgnoreCase)).ToList() });
            RefreshWords();
        }));
        return body;
    }

    public static void OpenOptions(Window owner)
    {
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Voice", Content = new ScrollViewer { Content = Voice(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        tabs.Items.Add(new TabItem { Header = "Typing", Content = new ScrollViewer { Content = Typing(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        new Window { Title = "Voice & Typing", Owner = owner, Content = tabs, Width = 560, Height = 540,
            MinWidth = 400, MinHeight = 320, WindowStartupLocation = WindowStartupLocation.CenterOwner }.ShowDialog();
    }

    private static void Save(Func<VoiceTypingOptions, VoiceTypingOptions> change)
    {
        try { VoiceTypingStore.Update(change); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        { Ui.Info("Voice and Typing settings could not be saved. " + ex.Message); }
    }
}
