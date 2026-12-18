using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>Drive the actual Windows controls with the existing smoke test's isolated profile.</summary>
internal static class TypingSmoke
{
    public static async Task RunAsync(MainWindow main, Action<bool, string> check)
    {
        var state = AppState.Current;
        var before = state.Settings;
        var quick = Find<TextBox>(main, "quick-task-title");
        string draft = quick.Text;
        try
        {
            state.UpdateSettingsQuiet(s => s with { CorrectSpelling = true, PersonalDictionary = [] });
            quick.Text = "Collect teh";
            quick.CaretIndex = quick.Text.Length;
            var enter = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main)!, Environment.TickCount, Key.Enter)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            quick.RaiseEvent(enter);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(quick.Text == "Collect the" && enter.Handled, "A corrected final word is visible before quick add");
            Click(Find<Button>(main, "undo-correction"));
            check(quick.Text == "Collect teh", "Undo correction restores the typed word");
            quick.Clear();

            main.Go(main.SettingsTab);
            ((SettingsView)main.Page.Content).ShowTab(SettingsTabs.Typing);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Find<TextBox>(main, "dictionary-word").Text = "Teh";
            Click(Find<Button>(main, "dictionary-add"));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(TypingAssist.Dictation("Collect teh").Corrected == "Collect teh",
                "A personal word protects dictation regardless of case");
            Click(Find<Button>(main, "dictionary-remove"));
            check(TypingAssist.Dictation("Collect teh").Corrected == "Collect the" &&
                  state.Settings.PersonalDictionary.Single().Removed, "Removing a word retains its sync deletion marker");
        }
        finally
        {
            state.UpdateSettingsQuiet(s => s with
            {
                CorrectSpelling = before.CorrectSpelling, PersonalDictionary = before.PersonalDictionary,
                SettingsTab = before.SettingsTab
            });
            main.Go(main.TasksTab);
            quick.Text = draft;
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static T Find<T>(DependencyObject root, string id) where T : FrameworkElement
    {
        static IEnumerable<DependencyObject> Walk(DependencyObject node)
        {
            yield return node;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
                foreach (var child in Walk(VisualTreeHelper.GetChild(node, i))) yield return child;
        }
        return Walk(root).OfType<T>().FirstOrDefault(x => AutomationProperties.GetAutomationId(x) == id)
            ?? throw new InvalidOperationException($"Typing control missing: {id}");
    }
}
