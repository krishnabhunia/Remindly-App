using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>
/// Exercises the real recognised-command UI path in the existing isolated --smoke-test process. No microphone,
/// account, network request, update installation or destructive external action is used. Supersedes the 2.41
/// confirmation/open-list expectations; all original v2.40.2 workspace checks still run afterwards.
/// </summary>
internal static class VoiceWorkspaceSmoke
{
    public static async Task Run(MainWindow main, string directory)
    {
        var state = AppState.Current;
        var before = state.TakeSnapshot();
        var options = VoiceTypingStore.Current;
        var journal = VoiceWorkspace.For(main).History;
        var report = new List<string>();
        void Check(bool condition, string name)
        {
            report.Add((condition ? "PASS " : "FAIL ") + name);
            if (!condition) SmokeTest.Fail(new InvalidOperationException("Voice 2.42: " + name));
        }
        Task Idle() => main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
        async Task Say(string text, VoiceMode mode = VoiceMode.Command)
        {
            main.Go(main.TasksTab);
            main.VoiceTaskPage.VoiceHeardForTest(text, mode);
            await Idle();
        }
        Item? TaskNamed(string title) => state.LiveItems(Tab.TASKS).SingleOrDefault(i => VoiceRequests.Key(i.Title) == VoiceRequests.Key(title));
        try
        {
            VoiceTypingStore.Update(s => s with { VoiceEnabled = true, UndoSeconds = 60, AutoCorrect = true,
                SimpleGrammar = true, Dictionary = new() });
            var home = new TaskList { Id = Ids.Next(), Name = "v242 Home", CreatedAt = state.Now, UpdatedAt = state.Now };
            var work = new TaskList { Id = Ids.Next(), Name = "v242 Work", CreatedAt = state.Now, UpdatedAt = state.Now };
            state.Restore(before with { Settings = before.Settings with
            { TaskLists = before.Settings.TaskLists.Concat(new[] { home, work }).ToList() } });
            main.ChooseDesign(Designs.Fluent);
            main.Width = 1100; main.Height = 800; main.Show(); main.Activate();
            main.Go(main.TasksTab); await Idle();
            Check(Find(main, "voice-command") is Button && Find(main, "voice-add") is Button && Find(main, "voice-search") is Button,
                "Fluent Tasks exposes Voice, add and search microphones");

            main.VoiceTaskPage.OpenTaskList(home.Id);
            await Say("add v242 pending task");
            Check(TaskNamed("v242 pending task")?.ListId == TaskLists.PendingId,
                "unnamed speech goes to Pending even from an open list");
            Check(journal.Rows is [{ Applied: true, Held: false }], "add executes after preview and creates one Undo entry");
            journal.UndoLast(); await Idle();
            Check(TaskNamed("v242 pending task") == null, "Undo add removes only the added task from live tasks");

            await Say("add v242 first task to v242 Home");
            long first = journal.Rows.Single().Id;
            await Say("add v242 second task to v242 Work");
            Check(TaskNamed("v242 first task")?.ListId == home.Id && TaskNamed("v242 second task")?.ListId == work.Id,
                "explicit destinations are respected");
            Check(journal.Count == 2, "two commands have two independent Undo entries");
            journal.Undo(first); await Idle();
            Check(TaskNamed("v242 first task") == null && TaskNamed("v242 second task") != null,
                "Undo an earlier independent add leaves a later add intact");
            journal.UndoAll(); await Idle();
            Check(TaskNamed("v242 second task") == null && journal.Count == 0, "Undo all reverses the remaining command");

            await Say("add v242 recieve parcel to v242 Home");
            Check(TaskNamed("v242 receive parcel") != null, "spoken title uses offline correction");
            var correction = Find(main, "voice-undo-correction") as Button;
            Check(correction != null, "spoken correction has its own Undo control");
            correction?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle();
            Check(TaskNamed("v242 recieve parcel") != null, "Undo correction restores original words");
            journal.UndoLast(); await Idle();
            Check(TaskNamed("v242 recieve parcel") == null, "command Undo still works after correction Undo");
            VoiceTypingStore.Ignored.Clear();

            await Say("add v242 lifecycle to v242 Home"); journal.Clear();
            await Say("mark v242 lifecycle done");
            var completed = TaskNamed("v242 lifecycle");
            Check(completed?.Done == true, "mark done executes through the task rules");
            if (completed != null) state.Upsert(completed with { Notes = "Later unrelated edit" });
            journal.UndoLast(); await Idle();
            Check(TaskNamed("v242 lifecycle") is { Done: false, Notes: "Later unrelated edit" },
                "Undo done preserves a later unrelated field edit");
            await Say("move v242 lifecycle to v242 Work");
            Check(TaskNamed("v242 lifecycle")?.ListId == work.Id, "move changes task membership");
            journal.UndoLast(); await Idle();
            Check(TaskNamed("v242 lifecycle")?.ListId == home.Id, "Undo move restores membership");
            await Say("rename task v242 lifecycle to v242 renamed");
            Check(TaskNamed("v242 renamed") != null, "rename resolves one exact task");
            journal.UndoLast(); await Idle();
            Check(TaskNamed("v242 lifecycle") != null, "Undo rename restores the old name");
            await Say("set date of v242 lifecycle to 03/04/2027 at 9 am");
            var dated = TaskNamed("v242 lifecycle");
            Check(dated?.DueAt != null && dated.DueHasTime, "explicit Indian date and time are applied");
            journal.UndoLast(); await Idle();

            int count = state.Data.Items.Count;
            await Say("add v242 missing destination to list Missing");
            Check(state.Data.Items.Count == count && journal.Count == 0, "a missing explicit list does not create a task");
            await Say("this is not a supported command");
            Check(state.Data.Items.Count == count && journal.Count == 0, "unknown speech changes nothing");

            await Say("delete task v242 lifecycle");
            Check(TaskNamed("v242 lifecycle") == null, "ordinary delete moves a task to the Bin");
            journal.Clear();
            int hidden = state.Settings.CloudHiddenDeletedItemIds.Count;
            await Say("empty bin");
            Check(journal.Rows is [{ Held: true, Applied: false }] && state.Settings.CloudHiddenDeletedItemIds.Count == hidden,
                "Empty Bin stays pending without executing");
            journal.UndoLast(); await Idle();
            Check(state.Settings.CloudHiddenDeletedItemIds.Count == hidden, "cancel held Empty Bin preserves Bin contents");
            await Say("restore task v242 lifecycle");
            Check(TaskNamed("v242 lifecycle") != null, "restore returns the task from the Bin");
            journal.UndoLast(); await Idle();
            Check(TaskNamed("v242 lifecycle") == null, "restore itself is undoable");

            main.Go(main.TasksTab);
            main.VoiceTaskPage.PrepareVoiceSearch("before voice search").Run();
            await Say("v242 query", VoiceMode.Search);
            Check(main.VoiceTaskPage.VoiceLocationStamp.Contains("v242 query", StringComparison.Ordinal),
                "search microphone fills the existing search field");
            journal.UndoLast(); await Idle();
            Check(main.VoiceTaskPage.VoiceLocationStamp.Contains("before voice search", StringComparison.Ordinal),
                "Undo search restores its previous query");
            main.VoiceTaskPage.PrepareVoiceSearch("").Run();

            await Say("open about");
            Check(main.SelectedTab == main.AboutTab, "open page uses the existing navigation");
            journal.UndoLast(); await Idle();
            Check(main.SelectedTab == main.TasksTab, "navigation Undo returns to the prior page");

            await Say("set voice undo time to 15");
            Check(VoiceTypingStore.Current.UndoSeconds == 15, "voice can change an existing setting choice");
            journal.UndoLast(); await Idle();
            Check(VoiceTypingStore.Current.UndoSeconds == 60, "Undo a setting restores the old value");
            await Say("turn voice off");
            Check(!VoiceTypingStore.Current.VoiceEnabled && journal.Count == 1,
                "disabling voice retains Undo for the already-applied setting change");
            journal.UndoLast(); await Idle();
            Check(VoiceTypingStore.Current.VoiceEnabled, "Undo can re-enable voice without another microphone command");

            main.Go(main.SettingsTab); await Idle();
            if (main.Page.Content is SettingsView settings)
            {
                settings.ShowTab(SettingsTabs.Voice); await Idle();
                Check(Find(settings, "settings-voice-seconds") is ComboBox, "Voice tab has its duration selector");
                settings.ShowTab(SettingsTabs.Typing); await Idle();
                Check(Find(settings, "typing-dictionary") is ListBox, "Typing tab has its personal dictionary editor");
            }
            else Check(false, "Settings page opens");
            main.Go(main.TasksTab); await Idle();
            await Say("empty bin");
            Check(journal.Count == 1, "a held action can be staged before hiding the window");
            main.Hide(); await Idle();
            Check(journal.Count == 0, "hiding the window cancels held actions instead of flushing them");
            main.Show(); await Idle();
        }
        finally
        {
            journal.Clear(); TypingAssist.ClearTransient();
            VoiceTypingStore.Update(_ => options);
            state.Restore(before);
            main.ChooseDesign(before.Settings.Design);
            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, "voice-smoke.txt"), report);
        }
    }

    private static DependencyObject? Find(DependencyObject root, string id)
    {
        if (AutomationProperties.GetAutomationId(root) == id) return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = Find(VisualTreeHelper.GetChild(root, i), id);
            if (found != null) return found;
        }
        return null;
    }
}
