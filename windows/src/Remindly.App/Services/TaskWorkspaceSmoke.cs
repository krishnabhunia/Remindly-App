using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>Runs in the existing Windows smoke-test process with its isolated --data-dir.</summary>
internal static class TaskWorkspaceSmoke
{
    public static async Task Run(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        var state = AppState.Current;
        var snapshot = state.TakeSnapshot();
        var list = new TaskList { Id = Ids.Next(), Name = "R1 Projects", CreatedAt = state.Now, UpdatedAt = state.Now, Pinned = true };
        var filler = Enumerable.Range(1, 28).Select(n => new TaskList
        { Id = Ids.Next(), Name = $"R1 Empty {n:00}", CreatedAt = state.Now, UpdatedAt = state.Now }).ToList();
        state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = s.TaskLists.Concat(filler).Append(list).ToList() }));
        var item = state.NewItem(Tab.TASKS, "R1 Verify single click") with { ListId = list.Id, Group = list.Name };
        state.Upsert(item);
        // The phone's Move-to-Done countdown, shortened for the test; animations shortened too.
        state.UpdateSettings(s => s with { Phone = s.Phone with { TasksMoveDelaySec = 1, CallsMoveDelaySec = 1 } });
        (DoneFlow.CelebrateMs, DoneFlow.CollapseMs, DoneFlow.SlideMs, DoneFlow.GlowMs) = (60, 40, 60, 120);
        try
        {
            foreach (var design in Designs.All)
            {
                ItemsView.CommandView = ItemsView.AllView;
                main.ChooseDesign(design.Code);
                main.Go(main.TasksTab);
                await Idle();
                var view = (ItemsView)main.Page.Content;
                string prefix = "R1 " + design.Letter + ": ";
                void Check(bool result, string message) => check(result, prefix + message);
                var search = Require<TextBox>(view, "workspace-search");
                Check(Require<RadioButton>(view, "view-lists").IsChecked == true, "Lists selected on overview");
                Check(!Require<RadioButton>(view, "filter-active").IsVisible, "task filters hidden on overview");
                Check(Require<TextBox>(view, "quick-task-title").IsVisible, "task composer shown on overview (adds to Un-grouped)");
                Check(Require<Button>(view, "workspace-new-task").IsVisible, "overview offers New task beside New list");
                Check(Require<Button>(view, "workspace-new").Content.ToString() == "+ New list", "overview action is New list");
                search.Text = "R1";
                await Idle();
                Check(Require<StackPanel>(view, "lists-pinned-heading").IsVisible, "pinned lists have a Pinned heading");
                Check(Require<StackPanel>(view, "lists-all-heading").IsVisible, "other lists sit under All lists");
                Check(Require<TextBlock>(view, $"task-list-pin-{list.Id}").Text == Glyphs.Pin, "pinned list shows a pin icon");
                Check(!Descendants(view).OfType<TextBlock>().Any(t => t.Text.Contains("· Pinned")), "no 'Pinned' word on list rows");
                var scroll = Descendants(view).OfType<ScrollViewer>().First(s => s.ScrollableHeight > 0);
                scroll.ScrollToVerticalOffset(150);
                await Idle();
                double position = scroll.VerticalOffset;
                var open = Require<Button>(view, $"open-task-list-{list.Id}");
                Check(open.FocusVisualStyle != null, "list name has visible keyboard focus style");
                Click(open);
                await Idle();
                Check(view.CurrentLocation.ListId == list.Id, "one button Click opens the list");
                Check(!Require<RadioButton>(view, "view-all-tasks").IsVisible, "All tasks switch hidden inside list");
                Check(Require<Button>(view, "workspace-new").Content.ToString() == "+ New task", "inside list cannot create a list");
                Check(Require<Button>(view, "crumb-lists").IsVisible, "Lists breadcrumb is visible");
                Check(Require<Button>(view, "task-back").IsVisible, "Back is visible");
                // 2.38: design A shows the list's actions as icons beside its name; B, C and D keep the ⋯ menu.
                Check(Designs.ButtonsLeft(design.Code) ? Require<StackPanel>(view, "current-list-icons").IsVisible && Find<Button>(view, "current-list-menu") == null
                    : Require<Button>(view, "current-list-menu").IsVisible, "the list's actions are visible inside the list");
                Check(Require<RadioButton>(view, "filter-active").IsChecked == true, "Active initially selected");
                Click(Require<Button>(view, $"edit-task-{item.Id}"));
                await Idle();
                Check(Application.Current.Windows.OfType<ItemEditor>().Count() == 1, "one task-name click opens exactly one editor");
                var editor = Application.Current.Windows.OfType<ItemEditor>().Single();
                editor.Close();
                await Idle();
                var checkbox = Require<CheckBox>(view, $"complete-task-{item.Id}");
                checkbox.IsChecked = true;
                checkbox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Idle();
                Check(!state.Item(item.Id)!.Done && DoneFlow.IsPending(DoneFlow.Key(item)), "tick starts the phone's countdown; nothing saved yet");
                Check(Require<Border>(view, $"done-countdown-item-{item.Id}").IsVisible, "Moving to Done chip is shown on the card");
                Check(Require<CheckBox>(view, $"complete-task-{item.Id}").IsChecked == true, "checkbox stays ticked during the countdown");
                Click(Require<Button>(view, $"done-undo-item-{item.Id}"));
                await Idle();
                Check(!DoneFlow.IsBusy(DoneFlow.Key(item)) && !state.Item(item.Id)!.Done, "UNDO keeps the task active");
                Check(!Descendants(view).OfType<Border>().Any(b => AutomationProperties.GetAutomationId(b) == $"done-countdown-item-{item.Id}"), "UNDO removes the chip");
                checkbox = Require<CheckBox>(view, $"complete-task-{item.Id}");
                checkbox.IsChecked = true;
                checkbox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(await Until(() => state.Item(item.Id)!.Done, 4000), "after the countdown and the green tick the task is Done");
                Check(!Application.Current.Windows.OfType<ItemEditor>().Any(), "checkbox does not open editor");
                state.Revive(state.Item(item.Id)!);
                await Idle();
                Click(Require<Button>(view, "task-back"));
                await Idle();
                Check(view.CurrentLocation.IsOverview && search.Text == "R1", "Back restores overview search");
                var restoredScroll = Descendants(view).OfType<ScrollViewer>().First(s => s.ScrollableHeight > 0);
                Check(Math.Abs(restoredScroll.VerticalOffset - position) < 2, "Back restores overview scroll position");
                view.ShowAllTasks();
                await Idle();
                Check(Require<RadioButton>(view, "view-all-tasks").IsChecked == true, "All tasks selected");
                Check(Require<RadioButton>(view, "view-lists").IsChecked == false, "Lists not selected in All tasks");
                Check(Require<Button>(view, "workspace-new").Content.ToString() == "+ New task", "New list absent from All tasks");
                var quick = Require<TextBox>(view, "quick-task-title");
                quick.Text = "R1 Quick add";
                Check(Require<Button>(view, "quick-task-add").IsEnabled, "All tasks adds to Un-grouped when no list is chosen");
                // 2.43: the first entry is Un-grouped (no list) and the rest are the lists; Today's Pending is not offered.
                var destinations = Require<ComboBox>(view, "quick-task-list");
                Check(destinations.Items.Cast<object>().All(c => !(c.ToString() ?? "").Contains("Unsorted") && !(c.ToString() ?? "").Contains(TaskLists.PendingName))
                        && (destinations.Items[0]?.ToString() ?? "").Contains(TaskLists.UngroupedName) && destinations.Items.Count >= 2,
                    "the destination box offers Un-grouped and the lists, without Today's Pending");
                destinations.SelectedIndex = 1; // an explicit list
                Check(Require<Button>(view, "quick-task-add").IsEnabled, "an explicit list is allowed");
                destinations.SelectedIndex = 0;
                quick.Clear();
                search.Text = "R1 Verify";
                await Idle();
                Click(Require<Button>(view, $"task-list-badge-{item.Id}"));
                await Idle();
                Check(view.CurrentLocation.ListId == list.Id, "list badge opens its list");
                view.BackInTasks();
                await Idle();
                Check(view.CurrentLocation.IsAllTasks && search.Text == "R1 Verify", "badge Back restores filtered All tasks");
                search.Text = "no-match-6f28be";
                await Idle();
                // Design A (2.34, round 3 step 4) searches lists and tasks together and words a miss for both.
                string miss = Designs.ButtonsLeft(design.Code) ? "Nothing matches “no-match-6f28be”" : "No matching tasks";
                Check(Descendants(view).OfType<TextBlock>().Any(t => t.Text == miss), "search miss has a distinct empty state");
                search.Clear();
                view.OpenTaskList(list.Id);
                await Idle();
                Check(view.HandleWorkspaceShortcut(Key.N, ModifierKeys.Control), "workspace handles Ctrl+N");
                await Idle();
                editor = Application.Current.Windows.OfType<ItemEditor>().Single();
                Check(Require<ComboBox>(editor, "task-editor-list").Text.Contains(list.Name), "Ctrl+N preselects open list");
                editor.Close();
                await Idle();
                capture(main, "r1-" + design.Letter.ToLowerInvariant() + "-inside-list");

                Click(Require<Button>(view, $"edit-task-{item.Id}"));
                await Idle();
                editor = Application.Current.Windows.OfType<ItemEditor>().Single();
                var original = state.Item(item.Id)!.Title;
                Require<TextBox>(editor, "task-editor-title").Text = original + " unsaved";
                editor.UnsavedDecisionForTest = () => MessageBoxResult.Cancel;
                editor.Close();
                Check(editor.IsVisible && editor.HasUnsavedChanges, "Cancel close retains dirty editor");
                Check(state.Item(item.Id)!.Title == original, "unsaved title never reaches the store");
                editor.UnsavedDecisionForTest = () => MessageBoxResult.No;
                editor.Close();
                await Idle();
                Check(!editor.IsVisible && state.Item(item.Id)!.Title == original, "discard leaves original data unchanged");

                Click(Require<Button>(view, $"edit-task-{item.Id}"));
                await Idle();
                editor = Application.Current.Windows.OfType<ItemEditor>().Single();
                Require<TextBox>(editor, "task-editor-title").Text = "";
                Click(Require<Button>(editor, "editor-save"));
                Check(editor.IsVisible, "invalid save keeps editor open");
                Require<TextBox>(editor, "task-editor-title").Text = original;
                Require<ComboBox>(editor, "task-editor-status").SelectedIndex = 1;
                Click(Require<Button>(editor, "editor-save"));
                await Idle();
                Check(!editor.IsVisible && state.Item(item.Id)!.Done, "status edit saves using task completion rules");
                state.Revive(state.Item(item.Id)!);
                await Idle();

                // Esc goes back from a list, but not while typing in the search box.
                Check(!view.HandleWorkspaceShortcut(Key.Escape, ModifierKeys.None, Require<TextBox>(view, "workspace-search"))
                    && view.CurrentLocation.IsInsideList,
                    "Esc in the search box stays in the list");
                Check(view.HandleWorkspaceShortcut(Key.Escape, ModifierKeys.None, Require<Button>(view, "task-back")),
                    "workspace handles Esc");
                await Idle();
                Check(!view.CurrentLocation.IsInsideList, "Esc goes back from a list");
                Check(Designs.ButtonsLeft(design.Code) ? !Require<StackPanel>(view, "current-list-icons").IsVisible
                    : !Require<Button>(view, "current-list-menu").IsVisible, "the list's actions are hidden outside a list");

                view.ShowAllTasks();
                await Idle();
                Click(Require<Button>(view, "workspace-new"));
                await Idle();
                editor = Application.Current.Windows.OfType<ItemEditor>().Single();
                Require<TextBox>(editor, "task-editor-title").Text = "R1 Explicit destination " + design.Letter;
                Click(Require<Button>(editor, "editor-save"));
                await Idle();
                var pendingList = TaskLists.Pending(state.Settings.TaskLists);
                // 2.43 (approved 19 Dec 2026): no list means Un-grouped; Today's Pending shows the task as a reference.
                var explicitTask = state.LiveItems(Tab.TASKS).FirstOrDefault(i => i.Title == "R1 Explicit destination " + design.Letter);
                Check(!editor.IsVisible && pendingList != null && explicitTask is { ListId: null, Group: null, InPending: true }
                        && TaskLists.Members(state.Data.Items, TaskLists.UngroupedId, state.Settings.TaskLists).Any(i => i.Id == explicitTask.Id)
                        && TaskLists.Members(state.Data.Items, pendingList.Id, state.Settings.TaskLists).Any(i => i.Id == explicitTask.Id),
                    "new task with no list chosen is saved in Un-grouped and referenced from Today's Pending");
                Check(ItemsView.ListMenu(pendingList, pendingList?.Id ?? 0).Items.Count == 2, "Today's Pending cannot be edited or deleted from its menu");
                view.ShowTaskLists();
                await Idle();
                capture(main, "r1-" + design.Letter.ToLowerInvariant() + "-lists");
            }
            await IconPickerAndNames(main, check);
            await DoneFlowAndPhone(main, check, list, item);
            await ShareAndCopy(main, check, capture);
            await RecursiveLists(main, check);
            await ButtonsOnTheLeft(main, check, list, item);
            await SearchSortFilter(main, check, list, item);
            await RoundSixActionIcons(main, check, capture);
            await NavigationBinAbout(main, check, capture);
            await SettingsInTabs(main, check, capture);
            await SettingsSearchAndText(main, check, capture);
            await VoiceAddAndSearch(main, check, list);
            await CheckBeforeAdding(main, check, capture, list);
            await CardLayouts(main, check, capture);

            // Simulate a list disappearing from synchronized settings; the page must recover without deleting tasks.
            main.Go(main.TasksTab);
            var currentView = (ItemsView)main.Page.Content;
            currentView.OpenTaskList(list.Id);
            long stamp = state.Now + 1;
            state.UpdateSettings(s => s with { TaskLists = s.TaskLists.Select(l => l.Id == list.Id ? l with { DeletedAt = stamp, UpdatedAt = stamp } : l).ToList() });
            await Idle();
            check(currentView.CurrentLocation.IsOverview, "R1: deleted open list returns to overview");
            check(state.Item(item.Id)!.DeletedAt == null, "R1: navigation recovery never deletes tasks");
        }
        finally
        {
            foreach (var editor in Application.Current.Windows.OfType<EditorWindow>().ToArray())
            { editor.UnsavedDecisionForTest = () => MessageBoxResult.No; editor.Close(); }
            DoneFlow.CancelAll();
            state.Restore(snapshot);
            ItemsView.CommandView = ItemsView.AllView;
            main.ChooseDesign(Designs.Fluent);
        }
    }

    /// <summary>
    /// Issue #51, part 1: voice add and voice search in design A. The build machine has no microphone, so the words a
    /// listen would return are handed to the page directly; everything after hearing them is the real code path.
    /// </summary>
    private static async Task VoiceAddAndSearch(MainWindow main, Action<bool, string> check, TaskList list)
    {
        const string p = "V1 A: ";
        var state = AppState.Current;
        ItemsView.CommandView = ItemsView.AllView;
        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
        var view = (ItemsView)main.Page.Content;
        view.ShowTaskLists();
        await Idle();
        check(Find<Button>(view, "voice-command") is { IsVisible: true } && Find<Button>(view, "voice-add") is { IsVisible: true }
                && Find<Button>(view, "voice-search") is { IsVisible: true },
            p + "a Voice button in the action bar and a mic beside quick add and beside the search box");
        var voiceBar = Require<Border>(view, "voice-bar");
        check(!voiceBar.IsVisible, p + "the voice bar is hidden until a mic is used");

        const string title = "V1 voice task";
        var name = TaskLists.Live(state.Settings.TaskLists).First(l => l.Id == list.Id).Name;
        view.VoiceHeardForTest("add v1 voice task to the " + name + " list", VoiceMode.Command);
        await Idle();
        check(voiceBar.IsVisible && Descendants(voiceBar).OfType<TextBlock>().Any(t => t.Text == $"Will add \u201c{title}\u201d to {name}."),
            p + "the bar shows what was heard and what will be added");
        check(!state.LiveItems(Tab.TASKS).Any(i => i.Title == title), p + "nothing is added before Add task is pressed");
        Click(Require<Button>(view, "voice-confirm-add"));
        await Idle();
        var added = state.LiveItems(Tab.TASKS).FirstOrDefault(i => i.Title == title);
        check(added?.ListId == list.Id && !voiceBar.IsVisible, p + "Add task adds it to the list that was named and closes the bar");

        view.VoiceHeardForTest("add v1 spoken pending task", VoiceMode.Command);
        await Idle();
        check(Descendants(voiceBar).OfType<TextBlock>().Any(t => t.Text == $"Will add \u201cV1 spoken pending task\u201d to {TaskLists.UngroupedName}."),
            p + "with no list named the task goes to Un-grouped");
        Click(Require<Button>(view, "voice-cancel"));
        await Idle();
        check(!voiceBar.IsVisible && !state.LiveItems(Tab.TASKS).Any(i => i.Title == "V1 spoken pending task"), p + "Cancel adds nothing");

        // The destination shown is the one used, even if another page is opened before Add task.
        view.OpenTaskList(list.Id);
        await Idle();
        view.VoiceHeardForTest("add v1 open list task", VoiceMode.Command);
        await Idle();
        Click(Require<Button>(view, "task-back"));
        await Idle();
        Click(Require<Button>(view, "voice-confirm-add"));
        await Idle();
        check(state.LiveItems(Tab.TASKS).FirstOrDefault(i => i.Title == "V1 open list task")?.ListId == list.Id,
            p + "a task heard inside a list goes to that list even after going back before Add task");

        view.VoiceHeardForTest("search for v1 voice", VoiceMode.Command);
        await Idle();
        check(Require<TextBox>(view, "workspace-search").Text == "v1 voice" && voiceBar.IsVisible, p + "a spoken search fills the same search box");
        Click(Require<Button>(view, "voice-close"));
        Require<TextBox>(view, "workspace-search").Clear();
        await Idle();

        view.VoiceHeardForTest("hello there", VoiceMode.Command);
        await Idle();
        check(voiceBar.IsVisible && Find<Button>(view, "voice-confirm-add") == null, p + "a sentence that isn't a command runs nothing");
        check(view.HandleWorkspaceShortcut(Key.Escape, ModifierKeys.None, Require<TextBox>(view, "workspace-search")) && !voiceBar.IsVisible,
            p + "Esc closes the voice bar");

        main.ChooseDesign(Designs.All.First(d => !Designs.ButtonsLeft(d.Code)).Code);
        main.Go(main.TasksTab);
        await Idle();
        check(Find<Button>(main, "voice-command") == null, p + "designs B, C and D have no voice controls yet");
        main.ChooseDesign(Designs.Fluent);
        await Idle();
    }

    /// <summary>
    /// Issue #83 (design A, approved 19 Dec 2026, option B): spelling and grammar are checked before a task is added.
    /// Quick add asks in a popup — every time, also after it was closed — with Correct / Keep mine for each finding
    /// and Add to my dictionary for a word that is not in the dictionary. The New task popup asks inside itself on
    /// Save, a spoken task is corrected at once, and Settings has a Typing tab with the personal dictionary.
    /// </summary>
    private static async Task CheckBeforeAdding(MainWindow main, Action<bool, string> check, Action<Window, string> capture, TaskList list)
    {
        const string p = "TC A: ";
        var state = AppState.Current;
        var before = state.Settings;
        ItemsView.CommandView = ItemsView.AllView;
        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
        var view = (ItemsView)main.Page.Content;
        view.ShowTaskLists();
        await Idle();
        var quick = Require<TextBox>(view, "quick-task-title");
        TextCheckWindow? Popup() => Application.Current.Windows.OfType<TextCheckWindow>().SingleOrDefault(w => w.IsVisible);
        static string Said(TextBlock? block) => block == null ? "" : block.Inlines.Count > 0 ? string.Concat(block.Inlines.OfType<Run>().Select(r => r.Text)) : block.Text;
        Item? TaskNamed(string title) => state.LiveItems(Tab.TASKS).FirstOrDefault(i => i.Title == title);
        async Task Press(DependencyObject root, string id) { Click(Require<Button>(root, id)); await Idle(); }
        async Task Add(string words) { quick.Text = words; await Idle(); Click(Require<Button>(view, "quick-task-add")); await Idle(); }
        string Message() => Find<TextBlock>(main, "message-text") is { IsVisible: true } text ? text.Text : "";

        try
        {
            const string typed = "by milk and a egg tray from dmart tomorow", fixedUp = "Buy milk and an egg tray from dmart tomorrow";
            quick.Text = typed;
            await Idle();
            check(SpellMarks.Of(quick) is { Count: 4 }, p + "while typing, the four words the check will ask about are underlined");
            Click(Require<Button>(view, "quick-task-add"));
            await Idle();
            var popup = Popup();
            check(popup != null && TaskNamed(typed) == null && TaskNamed(fixedUp) == null && quick.Text == typed,
                p + "Add opens the check as a popup, and nothing is added until a button is pressed");
            if (popup == null) return;
            capture(popup, "check-before-adding-popup");
            check(Descendants(Require<Border>(popup, "text-check-summary")).OfType<TextBlock>().Any(t => t.Text == "1 spelling · 2 grammar · 1 not in dictionary"),
                p + "the popup says what it found: 1 spelling, 2 grammar, 1 not in dictionary");
            check(Said(Find<TextBlock>(popup, "text-check-typed-0")) == typed && Said(Find<TextBlock>(popup, "text-check-result-0")) == fixedUp,
                p + "it shows what was typed and what will be added");
            check(Require<Button>(popup, "text-check-correct").Content as string == "Correct and add" && Find<Button>(popup, "text-check-as-typed") is { IsVisible: true }
                    && Find<Button>(popup, "text-check-keep-editing") is { IsVisible: true },
                p + "its buttons are Correct and add, Add as typed and Keep editing");
            await Press(popup, "text-check-keep-0-1");
            check(Said(Find<TextBlock>(popup, "text-check-result-0")) == "Buy milk and a egg tray from dmart tomorrow", p + "Keep mine leaves that one word as typed");
            await Press(popup, "text-check-use-0-1");
            check(Said(Find<TextBlock>(popup, "text-check-result-0")) == fixedUp, p + "Correct puts the correction back");

            await Press(popup, "text-check-keep-editing");
            check(Popup() == null && quick.Text == typed && TaskNamed(fixedUp) == null, p + "Keep editing closes the popup and keeps the words in the box");
            Click(Require<Button>(view, "quick-task-add"));
            await Idle();
            popup = Popup();
            check(popup != null, p + "Add after the popup was closed opens the check as a popup again");
            if (popup == null) return;
            bool escaped = popup.Check.HandleKey(Key.Escape, ModifierKeys.None);
            await Idle();
            check(escaped && Popup() == null && quick.Text == typed && TaskNamed(fixedUp) == null, p + "Esc closes the popup like Keep editing");
            Click(Require<Button>(view, "quick-task-add"));
            await Idle();
            popup = Popup();
            check(popup != null, p + "and the next Add is a popup again");
            if (popup == null) return;

            await Press(popup, "text-check-learn-0-2");
            check(PersonalWords.Has(state.Settings.PersonalDictionary, "dmart") && Find<TextBlock>(popup, "text-check-word-state-0-2")?.Text == "Saved to your personal dictionary"
                    && Find<Button>(popup, "text-check-word-undo-0-2") is { IsVisible: true },
                p + "Add to my dictionary saves the word at once, with Undo beside it");
            await Press(popup, "text-check-correct");
            var added = TaskNamed(fixedUp);
            check(Popup() == null && added != null && quick.Text.Length == 0 && Message().Contains("3 words corrected"),
                p + "Correct and add adds the corrected task and says how many words were corrected");
            check(Find<Button>(main, "message-undo") is { IsVisible: true } undo && AutomationProperties.GetName(undo) == "Undo correction"
                    && Find<Button>(main, "message-second") is { IsVisible: true } second && AutomationProperties.GetName(second) == "Undo add",
                p + "the message offers Undo correction and Undo add");
            await Press(main, "message-undo");
            check(added != null && state.Item(added.Id)?.Title == typed && Message().Contains("Correction undone"), p + "Undo correction shows the typed words on the task again");
            await Press(main, "message-undo");
            check(added != null && state.Item(added.Id) is not { DeletedAt: null }, p + "Undo add removes the task");

            // A task was added and removed: the next Add with a mistake is a popup again. "dmart" is now a known word.
            await Add("Visit dmart tomorow");
            popup = Popup();
            check(popup != null && Descendants(Require<Border>(popup!, "text-check-summary")).OfType<TextBlock>().Any(t => t.Text == "1 spelling"),
                p + "after a task was added the check is still a popup, and a word in the dictionary is not asked about");
            if (popup == null) return;
            await Press(popup, "text-check-as-typed");
            check(Popup() == null && TaskNamed("Visit dmart tomorow") != null && Message().Contains("as typed"), p + "Add as typed adds the words unchanged");

            await Add("Order paneer");
            popup = Popup();
            check(popup != null && Find<Button>(popup!, "text-check-as-typed") == null && Require<Button>(popup!, "text-check-correct").Content as string == "Add task",
                p + "a word that is only not in the dictionary asks, and the button is Add task");
            if (popup == null) return;
            await Press(popup, "text-check-ignore-0-0");
            check(Find<TextBlock>(popup, "text-check-word-state-0-0")?.Text == "Ignored this time" && !PersonalWords.Has(state.Settings.PersonalDictionary, "paneer"),
                p + "Ignore once leaves the dictionary alone");
            await Press(popup, "text-check-correct");
            check(Popup() == null && TaskNamed("Order paneer") != null, p + "the task is added with the word as typed");

            // Correct and add at once, and Off.
            state.UpdateSettingsQuiet(s => s with { AddCheck = CheckModes.Auto });
            await Add("Call teh bank");
            check(Popup() == null && TaskNamed("Call the bank") != null && Message().Contains("1 word corrected"), p + "Correct and add at once corrects with no popup");
            state.UpdateSettingsQuiet(s => s with { AddCheck = CheckModes.Off });
            await Add("Call teh shop");
            check(Popup() == null && TaskNamed("Call teh shop") != null, p + "Off adds the task exactly as typed");
            state.UpdateSettingsQuiet(s => s with { AddCheck = CheckModes.Ask, TypingMarks = TypingMarkModes.Off });
            quick.Text = "tomorow";
            await Idle();
            check(SpellMarks.Of(quick) is { Count: 0 }, p + "While typing: Off shows no underlines");
            state.UpdateSettingsQuiet(s => s with { TypingMarks = TypingMarkModes.Mark });
            quick.Text = "";

            // The New task popup asks inside itself when Save is pressed.
            ItemEditor.New(Tab.TASKS, listId: list.Id);
            await Idle();
            var editor = Application.Current.Windows.OfType<ItemEditor>().Single();
            Require<TextBox>(editor, "task-editor-title").Text = "pay teh rent";
            await Press(editor, "editor-save");
            check(editor.IsVisible && editor.CheckShowing && Find<StackPanel>(editor, "text-check-panel") is { IsVisible: true } && !Require<Button>(editor, "editor-save").IsVisible
                    && TaskNamed("Pay the rent") == null && TaskNamed("pay teh rent") == null,
                p + "Save in the New task popup shows the check inside the popup, and nothing is saved yet");
            capture(editor, "check-before-saving-editor");
            check(Require<Button>(editor, "text-check-correct").Content as string == "Correct and save", p + "its button is Correct and save");
            await Press(editor, "text-check-keep-editing");
            check(editor.IsVisible && !editor.CheckShowing && Require<Button>(editor, "editor-save").IsVisible && Require<TextBox>(editor, "task-editor-title").Text == "pay teh rent",
                p + "Keep editing goes back to the popup's own Save and Cancel");
            await Press(editor, "editor-save");
            check(editor.CheckShowing, p + "Save asks again");
            await Press(editor, "text-check-correct");
            check(!Application.Current.Windows.OfType<ItemEditor>().Any(w => w.IsVisible) && TaskNamed("Pay the rent") is { } rent && rent.ListId == list.Id
                    && Message().Contains("2 words corrected"),
                p + "Correct and save saves the corrected task and closes the popup");

            // A spoken task is corrected at once; the voice bar offers the words as heard.
            main.Go(main.TasksTab);
            await Idle();
            view = (ItemsView)main.Page.Content;
            view.ShowTaskLists();
            await Idle();
            var voiceBar = Require<Border>(view, "voice-bar");
            bool BarSays(string words) => Descendants(voiceBar).OfType<TextBlock>().Any(t => t.Text.Contains(words));
            view.VoiceHeardForTest("add call teh office", VoiceMode.Command);
            await Idle();
            check(BarSays("“Call the office”") && BarSays("1 word corrected") && Find<Button>(view, "voice-as-heard") is { IsVisible: true },
                p + "a spoken task is corrected at once and the voice bar offers Use as heard");
            await Press(view, "voice-as-heard");
            check(BarSays("“Call teh office”") && Find<Button>(view, "voice-corrected") is { IsVisible: true }, p + "Use as heard puts the heard words back");
            // The destination shown stays the destination: opening another list and switching the words does not move it.
            view.OpenTaskList(list.Id);
            await Idle();
            await Press(view, "voice-corrected");
            // 2.43: with no list named and none open, a spoken task goes to Un-grouped (it was Today's Pending).
            check(BarSays("“Call the office”") && BarSays(TaskLists.UngroupedName), p + "Use corrected keeps the destination the bar showed");
            await Press(view, "voice-confirm-add");
            check(TaskNamed("Call the office") is { } spoken && spoken.ListId != list.Id, p + "and the task goes there, not to the list opened meanwhile");
            if (TaskNamed("Call the office") is { } spokenTask) state.DeleteForever(spokenTask);
            view.ShowTaskLists();
            await Idle();

            // Settings → Typing.
            main.Go(main.SettingsTab);
            await Idle();
            await OpenSettingsTab(main, SettingsTabs.Typing);
            bool Shown(string id) => Find<FrameworkElement>(main, id) is { IsVisible: true };
            check(Shown("settings-typing-marks") && Shown("settings-add-check") && Shown("settings-check-for") && Shown("settings-unknown-words") && Shown("settings-dictionary")
                    && Require<RadioButton>(main, "settings-add-check-ask").IsChecked == true && Require<RadioButton>(main, "settings-typing-marks-mark").IsChecked == true,
                p + "Settings has a Typing tab: While typing, When a task is added and the Personal dictionary");
            capture(main, "settings-typing");
            Require<RadioButton>(main, "settings-add-check-auto").IsChecked = true;
            var grammar = Require<CheckBox>(main, "settings-check-grammar");
            grammar.IsChecked = false; grammar.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Require<RadioButton>(main, "settings-unknown-leave").IsChecked = true;
            check(state.Settings.AddCheck == CheckModes.Auto && !state.Settings.CheckGrammar && !state.Settings.AskUnknownWords, p + "its choices are saved on this PC");
            state.UpdateSettingsQuiet(s => s with { AddCheck = CheckModes.Ask, CheckGrammar = true, AskUnknownWords = true });
            check(Shown("settings-dictionary-remove-dmart"), p + "the word saved from the check is in the personal dictionary");
            var word = Require<TextBox>(main, "settings-dictionary-word");
            word.Text = "two words";
            await Press(main, "settings-dictionary-add");
            check(Shown("settings-dictionary-note") && state.Settings.PersonalDictionary.Count == 1, p + "more than one word is not added, and the page says why");
            word.Text = "paneer";
            await Press(main, "settings-dictionary-add");
            check(PersonalWords.Has(state.Settings.PersonalDictionary, "paneer") && Shown("settings-dictionary-remove-paneer") && word.Text.Length == 0,
                p + "Add word puts a word into the personal dictionary");
            await Press(main, "settings-dictionary-remove-dmart");
            check(!PersonalWords.Has(state.Settings.PersonalDictionary, "dmart") && !Shown("settings-dictionary-remove-dmart"), p + "a word can be removed again");

            // Designs B, C and D: no check and no Typing tab yet.
            main.ChooseDesign(Designs.All.First(d => !Designs.ButtonsLeft(d.Code)).Code);
            main.Go(main.SettingsTab);
            await Idle();
            check(Find<RadioButton>(main, "settings-tab-typing") == null, p + "designs B, C and D have no Typing tab yet");
            main.Go(main.TasksTab);
            await Idle();
            var other = (ItemsView)main.Page.Content;
            Require<TextBox>(other, "quick-task-title").Text = "by curd tomorow";
            await Idle();
            Click(Require<Button>(other, "quick-task-add"));
            await Idle();
            check(Popup() == null && TaskNamed("by curd tomorow") != null, p + "and their quick add adds the words as typed");
        }
        finally
        {
            foreach (var window in Application.Current.Windows.OfType<TextCheckWindow>().ToArray()) window.Close();
            foreach (var open in Application.Current.Windows.OfType<ItemEditor>().ToArray()) { open.UnsavedDecisionForTest = () => MessageBoxResult.No; open.Close(); }
            state.UpdateSettingsQuiet(s => s with
            {
                AddCheck = before.AddCheck, TypingMarks = before.TypingMarks, CheckSpelling = before.CheckSpelling, CheckGrammar = before.CheckGrammar,
                CheckQuickAdd = before.CheckQuickAdd, CheckEditor = before.CheckEditor, CheckVoice = before.CheckVoice, AskUnknownWords = before.AskUnknownWords,
                PersonalDictionary = before.PersonalDictionary, SettingsTab = before.SettingsTab,
            });
            main.ChooseDesign(Designs.Fluent);
            main.Go(main.TasksTab);
            await Idle();
        }
    }

    /// <summary>F14 icon picker and F1 single-click names on Calls, Shops and Products.</summary>
    private static async Task IconPickerAndNames(MainWindow main, Action<bool, string> check)
    {
        var state = AppState.Current;
        var list = TaskLists.Live(state.Settings.TaskLists).First(l => l.Name == "R1 Projects");
        TaskListEditor.Edit(list);
        await Idle();
        var editor = Application.Current.Windows.OfType<TaskListEditor>().Single();
        var icons = Descendants(editor).OfType<RadioButton>()
            .Where(r => AutomationProperties.GetAutomationId(r).StartsWith("task-list-icon-")).ToList();
        check(icons.Count == TaskListIcons.Presets.Count, "Icons: picker shows every preset");
        check(icons.Count(r => r.IsChecked == true) == 1 && (string)icons.Single(r => r.IsChecked == true).Content == TaskListIcons.Default,
            "Icons: a list without an icon shows the default selected");
        check(!Descendants(editor).OfType<TextBox>().Any(t => AutomationProperties.GetAutomationId(t) != "task-list-name"),
            "Icons: no free-text icon box");
        var briefcase = icons.First(r => (string)r.Content == "💼");
        briefcase.IsChecked = true;
        Click(Require<Button>(editor, "editor-save"));
        await Idle();
        check(TaskLists.Live(state.Settings.TaskLists).First(l => l.Id == list.Id).Icon == "💼", "Icons: chosen icon is saved");

        void Names<TEditor>(string id, string what) where TEditor : Window
        {
            var name = Descendants(main).OfType<Button>().FirstOrDefault(b => AutomationProperties.GetAutomationId(b).StartsWith(id));
            check(name != null, $"{what}: name is a button");
            if (name == null) return;
            Click(name);
            check(Application.Current.Windows.OfType<TEditor>().Count() == 1, $"{what}: one click on the name opens one editor");
            foreach (var w in Application.Current.Windows.OfType<TEditor>().ToArray()) w.Close();
        }
        main.SetMode("TASK"); main.Go(main.CallsTab); await Idle();
        Names<CallEditor>("call-name-", "Calls");
        await Idle();
        main.SetMode("SHOP"); main.Go(main.ShopsTab); await Idle();
        Names<ShopEditor>("shop-name-", "Shops");
        await Idle();
        main.Go(main.ProductsTab); await Idle();
        Names<ProductEditor>("product-name-", "Products");
        await Idle();
        main.SetMode("TASK"); main.Go(main.TasksTab); await Idle();
    }

    /// <summary>Approved M1–M5 and S5/S8/S14: revive, delay Off, Calls countdown, phone settings in Settings and on cards.</summary>
    private static async Task DoneFlowAndPhone(MainWindow main, Action<bool, string> check, TaskList list, Item item)
    {
        var state = AppState.Current;
        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
        var view = (ItemsView)main.Page.Content;
        view.OpenTaskList(list.Id);
        await Idle();
        state.Complete(state.Item(item.Id)!);
        Require<RadioButton>(view, "filter-done").IsChecked = true;
        await Idle();
        var done = Require<CheckBox>(view, $"complete-task-{item.Id}");
        done.IsChecked = false;
        done.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check(await Until(() => !state.Item(item.Id)!.Done, 3000), "Done: untick slides the task back to Active");
        Require<RadioButton>(view, "filter-active").IsChecked = true;
        await Idle();

        state.UpdateSettings(s => s with { Phone = s.Phone with { TasksMoveDelaySec = 0 } });
        await Idle();
        var tick = Require<CheckBox>(view, $"complete-task-{item.Id}");
        tick.IsChecked = true;
        tick.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check(!DoneFlow.IsPending(DoneFlow.Key(item)), "Done: delay Off has no countdown");
        check(await Until(() => state.Item(item.Id)!.Done, 3000), "Done: delay Off goes straight to the green tick");
        state.Revive(state.Item(item.Id)!);

        // Card details from the phone: checkbox hidden on Tasks cards.
        state.UpdateSettings(s => s with { Phone = s.Phone with { TabCardOv = new() { ["tCardCheckbox"] = "OFF" } } });
        await Idle();
        check(Require<CheckBox>(view, $"complete-task-{item.Id}").Visibility == Visibility.Collapsed, "Phone: Card details hides the checkbox");
        state.UpdateSettings(s => s with { Phone = s.Phone with { TabCardOv = new() } });

        // New item's due date from the phone (Tomorrow 10:00 by default).
        check(ItemsView.AddQuick(Tab.TASKS, "R1 Phone default due", list.Id), "Phone: quick add works");
        var added = state.LiveItems(Tab.TASKS).First(i => i.Title == "R1 Phone default due");
        check(added.DueAt == state.Phone.NewDue(Tab.TASKS, state.Now).DueAt, "Phone: quick add uses the phone's new-item due date");

        // Calls: same countdown with UNDO.
        main.Go(main.CallsTab);
        await Idle();
        var call = state.LiveCalls().First(c => !c.Done);
        var callCheck = Require<CheckBox>(main, $"complete-call-{call.Id}");
        callCheck.IsChecked = true;
        callCheck.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Idle();
        check(Require<Border>(main, $"done-countdown-call-{call.Id}").IsVisible, "Calls: Moving to Done chip is shown");
        Click(Require<Button>(main, $"done-undo-call-{call.Id}"));
        await Idle();
        check(!state.LiveCalls().First(c => c.Id == call.Id).Done, "Calls: UNDO keeps the call-back active");
        // With the phone's checkbox hidden on Calls cards, the ✓ button still completes the call-back.
        state.UpdateSettings(s => s with { Phone = s.Phone with { TabCardOv = new() { ["cCardCheckbox"] = "OFF" } } });
        await Idle();
        check(Require<CheckBox>(main, $"complete-call-{call.Id}").Visibility == Visibility.Collapsed, "Calls: Card details hides the checkbox");
        Click(Require<Button>(main, $"done-call-{call.Id}"));
        await Idle();
        check(DoneFlow.IsPending(DoneFlow.Key(call)), "Calls: ✓ button starts the countdown when the checkbox is hidden");
        Click(Require<Button>(main, $"done-undo-call-{call.Id}"));
        await Idle();
        state.UpdateSettings(s => s with { Phone = s.Phone with { TabCardOv = new() } });
        await Idle();

        // Visible tabs and Settings → Follows your phone.
        state.UpdateSettings(s => s with { Phone = s.Phone with { ShowLearn = false } });
        await Idle();
        check(main.NavEntries().All(e => e.Tab != main.LearnTab), "Phone: a tab hidden on the phone is hidden in the menu");
        state.UpdateSettings(s => s with { Phone = s.Phone with { ShowLearn = true } });
        main.Go(main.SettingsTab);
        await Idle();
        await OpenSettingsTab(main, SettingsTabs.General);
        check(Require<StackPanel>(main, "settings-phone").IsVisible, "Settings: Follows your phone section is shown");
        check(Require<TextBlock>(main, "settings-phone-source").Text.Contains("phone's defaults"), "Settings: says where the values come from");
        main.Go(main.TasksTab);
        await Idle();
    }

    /// <summary>2.32: a Recursive list shows its cycle and progress, and Reset now brings Done tasks back to Active.</summary>
    private static async Task RecursiveLists(MainWindow main, Action<bool, string> check)
    {
        var state = AppState.Current;
        long t = state.Now;
        var list = TaskListCycle.WithType(new TaskList { Id = Ids.Next(), Name = "R2 Daily", CreatedAt = t, UpdatedAt = t, Color = "#0F766E" },
            true, "DAILY", null, 1, "D", 0, t);
        state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = s.TaskLists.Append(list).ToList() }));
        var done = state.NewItem(Tab.TASKS, "R2 Morning walk") with { ListId = list.Id, Group = list.Name, Done = true, DoneAt = t };
        var open = state.NewItem(Tab.TASKS, "R2 Read") with { ListId = list.Id, Group = list.Name };
        state.UpsertMany(new[] { done, open });
        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
        var view = (ItemsView)main.Page.Content;
        view.OpenTaskList(list.Id);
        await Idle();
        check(Require<Button>(view, "recursive-reset-now").IsVisible, "Recursive: the list page shows Reset now");
        string summary = Require<TextBlock>(view, "recursive-summary").Text;
        check(summary.Contains("Every day") && summary.Contains("1 of 2 done") && summary.Contains("Next reset"),
            "Recursive: the banner shows the cycle, this cycle's progress and the next reset");
        check(ItemsView.ListMenu(list, list.Id).Items.OfType<MenuItem>().Any(m => m.Header is string header && header.StartsWith("Reset now")),
            "Recursive: the list menu offers Reset now");
        check(ItemsView.ListBrush(list) != null && ItemsView.ListBrush(list with { Color = null }) == null, "Recursive: the chosen name colour is used");
        TaskListEditor.ResetNow(list);
        await Idle();
        check(state.Item(done.Id) is { Done: false, DoneAt: null }, "Recursive: Reset now brings a Done task back to Active");
        check(!state.ResetRecursiveLists(), "Recursive: no scheduled reset is due on the day the list was made");
        view.ShowTaskLists();
        await Idle();
    }

    /// <summary>
    /// 2.34 (round 3, step 4): in design A one search finds lists and tasks, and Sort and Filter sit in the row of
    /// buttons. Designs B, C and D keep their search and their A–Z / Recent box.
    /// </summary>
    /// <summary>
    /// Round 3, step 5 (design A): the menu with Today's Pending, Bin, Settings and About and the account card;
    /// the Bin and About pages; a deleted list goes to the Bin with its tasks and comes back with them.
    /// </summary>
    private static async Task NavigationBinAbout(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        var state = AppState.Current;
        bool Shown(string id) => Find<FrameworkElement>(main, id) is { IsVisible: true };
        TaskList MakeList(string name, params string[] titles)
        {
            long now = state.Now;
            var made = new TaskList { Id = Ids.Next(), Name = name, CreatedAt = now, UpdatedAt = now };
            state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { made }) }));
            state.UpsertMany(titles.Select(t => state.NewItem(Tab.TASKS, t) with { ListId = made.Id, Group = name }).ToList());
            return made;
        }
        List<Item> Tasks(TaskList of) => state.Data.Items.Where(i => i.Tab == Tab.TASKS && i.ListId == of.Id).ToList();
        foreach (var design in Designs.All)
        {
            bool own = Designs.OwnPages(design.Code);
            string p = "R5 " + design.Letter + ": ";
            ItemsView.CommandView = ItemsView.AllView;
            main.ChooseDesign(design.Code);
            main.Go(main.TasksTab);
            await Idle();
            check(Shown("nav-bin") == own && Shown("nav-about") == own && Shown("nav-pending") == own,
                p + (own ? "the menu has Today's Pending, Bin and About" : "the menu is as before"));
            if (!own)
            {
                main.Go(main.BinTab);
                await Idle();
                bool binTab = ReferenceEquals(main.SelectedTab, main.SettingsTab) && Shown("bin-actions") && !Shown("updates-check");
                main.Go(main.AboutTab);
                await Idle();
                check(binTab && ReferenceEquals(main.SelectedTab, main.SettingsTab) && Shown("updates-check") && !Shown("bin-actions"),
                    p + "Bin, Updates and About stay inside Settings, on its Bin tab and its About & updates tab");
                main.Go(main.BinTab);
                await Idle();
                var kept = MakeList("R5 Kept " + design.Letter, "R5 kept task");
                TaskListEditor.Remove(kept);
                await Idle();
                check(state.BinLists.Any(l => l.Id == kept.Id) && Shown($"bin-row-list-{kept.Id}"), p + "a deleted list shows in Settings → Bin");
                Click(Require<Button>(main, $"bin-forever-list-{kept.Id}"));
                await Idle();
                check(state.BinLists.All(l => l.Id != kept.Id) && Tasks(kept).All(i => state.BinItems.All(b => b.Id != i.Id)), p + "Delete forever clears it there too");
                continue;
            }

            // The menu.
            var card = Require<Button>(main, "account-sync");
            check(card.IsVisible && !Descendants(main.UpdateSlot).Contains(card) && Require<Button>(main, "profile-chip").IsVisible,
                p + "the account card is at the foot of the menu; the profile chip stays top right");
            Click(Require<Button>(main, "nav-pending"));
            await Idle();
            var view = (ItemsView)main.Page.Content;
            var pending = TaskLists.Pending(state.Settings.TaskLists);
            check(pending != null && view.CurrentLocation.ListId == pending.Id && main.PendingOpen, p + "Today's Pending in the menu opens that list");
            Click(Require<Button>(main, "nav-tasks"));
            await Idle();
            check(view.CurrentLocation.IsOverview && !main.PendingOpen, p + "Tasks in the menu goes back to the lists");
            view.OpenTaskList(pending!.Id);
            await Idle();
            check(main.PendingOpen && Require<Button>(main, "nav-pending").Background == Ui.Res("NavSelectedBrush"), p + "the menu follows when the list is opened from its card");
            view.ShowTaskLists();
            await Idle();

            // Settings keeps its own sections only.
            Click(Require<Button>(main, "nav-settings"));
            await Idle();
            await OpenSettingsTab(main, SettingsTabs.General);
            check(ReferenceEquals(main.SelectedTab, main.SettingsTab) && !Shown("bin-actions") && !Shown("updates-check") && Shown("settings-phone"),
                p + "Settings no longer holds Updates, Bin or About");

            // About.
            Click(Require<Button>(main, "nav-about"));
            await Idle();
            check(ReferenceEquals(main.SelectedTab, main.AboutTab) && Require<TextBlock>(main, "about-version").Text == main.VersionLabel
                    && Shown("updates-check") && Shown("updates-choose-version") && Shown("updates-release-notes") && Shown("updates-auto") && Shown("updates-beta")
                    && Shown("about-app-info") && Shown("about-github"),
                p + "About shows the version, the update controls, release notes, app info and GitHub");
            capture(main, "r5-a-about");

            // A deleted list goes to the Bin with its tasks.
            var list = MakeList("R5 Bin list", "R5 bin task one", "R5 bin task two");
            var loose = state.NewItem(Tab.TASKS, "R5 loose task") with { ListId = pending.Id, Group = pending.Name };
            state.Upsert(loose);
            main.Go(main.TasksTab);
            await Idle();
            int before = state.BinCount;
            TaskListEditor.Remove(list);
            await Idle();
            var inBin = state.BinLists.FirstOrDefault(l => l.Id == list.Id);
            check(inBin != null && TaskLists.Live(state.Settings.TaskLists).All(l => l.Id != list.Id) && Tasks(list).Count == 2
                    && Tasks(list).All(i => i.DeletedAt == inBin.DeletedAt) && state.BinCount == before + 1,
                p + "deleting a list sends the list and its tasks to the Bin as one record");
            check(Find<TextBlock>(main, "message-text") is { IsVisible: true } said && said.Text.Contains("moved to the Bin"), p + "the message says the list went to the Bin");
            state.SoftDelete(new[] { state.Item(loose.Id)! });
            Click(Require<Button>(main, "nav-bin"));
            await Idle();
            check(ReferenceEquals(main.SelectedTab, main.BinTab) && Shown($"bin-row-list-{list.Id}") && Shown($"bin-row-item-{loose.Id}")
                    && Tasks(list).All(i => !Shown($"bin-row-item-{i.Id}")) && Require<TextBlock>(main, "bin-count").Text.StartsWith(state.BinCount + " in the Bin"),
                p + "the Bin page lists the deleted list once, with its tasks inside, and the single task");
            capture(main, "r5-a-bin");
            Require<RadioButton>(main, "bin-filter-lists").IsChecked = true;
            await Idle();
            check(Shown($"bin-row-list-{list.Id}") && !Shown($"bin-row-item-{loose.Id}"), p + "Lists shows deleted lists only");
            Require<RadioButton>(main, "bin-filter-tasks").IsChecked = true;
            await Idle();
            check(!Shown($"bin-row-list-{list.Id}") && Shown($"bin-row-item-{loose.Id}"), p + "Tasks shows single tasks only");
            Require<RadioButton>(main, "bin-filter-all").IsChecked = true;
            await Idle();

            // Restore brings the tasks back with the list; Undo puts all of it back in the Bin.
            Click(Require<Button>(main, $"bin-restore-list-{list.Id}"));
            await Idle();
            check(TaskLists.Live(state.Settings.TaskLists).Any(l => l.Id == list.Id && l.Name == "R5 Bin list")
                    && TaskLists.Members(state.Data.Items, list.Id, state.Settings.TaskLists).Count == 2 && !Shown($"bin-row-list-{list.Id}"),
                p + "Restore brings the list back with both tasks");
            var page = (BinView)main.Page.Content;
            check(Find<Border>(page, "message-strip") is { IsVisible: true } && Find<TextBlock>(page, "message-text")!.Text.Contains("with 2 tasks"),
                p + "the message and its Undo sit under the Bin's buttons");
            Click(Require<Button>(page, "message-undo"));
            await Idle();
            var again = state.BinLists.FirstOrDefault(l => l.Id == list.Id);
            check(again != null && again.DeletedAt == inBin!.DeletedAt && TaskBin.DeletedWith(again, state.Data.Items).Count == 2 && Shown($"bin-row-list-{list.Id}"),
                p + "Undo returns the list and its tasks to the Bin with the same day");

            // A name taken meanwhile: the restored list gets "(restored)".
            var twin = MakeList("R5 Bin list");
            await Idle();
            Click(Require<Button>(main, $"bin-restore-list-{list.Id}"));
            await Idle();
            check(TaskLists.Live(state.Settings.TaskLists).Any(l => l.Id == list.Id && l.Name == "R5 Bin list (restored)")
                    && TaskLists.Members(state.Data.Items, list.Id, state.Settings.TaskLists).All(i => i.Group == "R5 Bin list (restored)"),
                p + "a list restored beside one of the same name is called (restored)");

            // Single records: Restore with Undo, then Delete forever.
            Click(Require<Button>(main, $"bin-restore-item-{loose.Id}"));
            await Idle();
            check(state.Item(loose.Id) is { DeletedAt: null }, p + "Restore brings a single task back");
            Click(Require<Button>(page, "message-undo"));
            await Idle();
            check(state.Item(loose.Id) is { DeletedAt: not null } && Shown($"bin-row-item-{loose.Id}"), p + "Undo puts it back in the Bin");
            // A task edited after Restore (here or on the phone) is newer work: Undo must leave it alone.
            Click(Require<Button>(main, $"bin-restore-item-{loose.Id}"));
            await Idle();
            state.Upsert(state.Item(loose.Id)! with { Title = "R5 loose task, edited" });
            await Idle();
            Click(Require<Button>(page, "message-undo"));
            await Idle();
            check(state.Item(loose.Id) is { DeletedAt: null, Title: "R5 loose task, edited" } && !Shown($"bin-row-item-{loose.Id}")
                    && Find<TextBlock>(page, "message-text") is { IsVisible: true } left && left.Text.Contains("changed again"),
                p + "Undo leaves a task that changed after Restore as it is, and says so");
            state.SoftDelete(new[] { state.Item(loose.Id)! });
            await Idle();
            Click(Require<Button>(main, $"bin-forever-item-{loose.Id}"));
            await Idle();
            check(state.BinItems.All(i => i.Id != loose.Id) && !Shown($"bin-row-item-{loose.Id}"), p + "Delete forever removes a task from the Bin");

            // Delete forever for a list takes its tasks with it and the list never returns to the Bin.
            TaskListEditor.Remove(TaskLists.Live(state.Settings.TaskLists).First(l => l.Id == list.Id));
            TaskListEditor.Remove(twin);
            await Idle();
            Click(Require<Button>(main, $"bin-forever-list-{list.Id}"));
            await Idle();
            check(state.BinLists.All(l => l.Id != list.Id) && TaskLists.Live(state.Settings.TaskLists).All(l => l.Id != list.Id)
                    && Tasks(list).All(i => state.BinItems.All(b => b.Id != i.Id)) && !Shown($"bin-row-list-{list.Id}"),
                p + "Delete forever removes the list and its tasks from the Bin");
            check(state.BinLists.Any(l => l.Id == twin.Id), p + "an empty deleted list is in the Bin too");
            Click(Require<Button>(main, "bin-restore-all"));
            await Idle();
            check(state.BinCount == 0 && TaskLists.Live(state.Settings.TaskLists).Any(l => l.Id == twin.Id) && Shown("bin-empty-state")
                    && !Require<Button>(main, "bin-restore-all").IsEnabled,
                p + "Restore all empties the Bin and the page says so");
            Click(Require<Button>(page, "message-undo"));
            await Idle();
            check(state.BinLists.Any(l => l.Id == twin.Id), p + "Undo of Restore all returns everything to the Bin");
            Click(Require<Button>(main, "bin-empty"));
            await Idle();
            check(state.BinCount == 0 && Shown("bin-empty-state"), p + "Empty Bin clears the Bin");

            // Today's Pending cannot go to the Bin.
            check(state.DeleteTaskList(pending.Id) == null && TaskLists.Pending(state.Settings.TaskLists) != null, p + "Today's Pending cannot be deleted");
        }
        ItemsView.CommandView = ItemsView.AllView;
        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
    }

    private static async Task SearchSortFilter(MainWindow main, Action<bool, string> check, TaskList list, Item item)
    {
        var state = AppState.Current;
        void Choose(ContextMenu menu, string id) => menu.Items.OfType<MenuItem>().First(m => AutomationProperties.GetAutomationId(m) == id)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        bool Ticked(ContextMenu menu, string id) => menu.Items.OfType<MenuItem>().First(m => AutomationProperties.GetAutomationId(m) == id).IsChecked;
        string Text(Button button) => button.Content as string ?? "";
        ItemsView.ResetSortAndFilter();
        foreach (var design in Designs.All)
        {
            bool left = Designs.ButtonsLeft(design.Code);
            string p = "R4 " + design.Letter + ": ";
            ItemsView.CommandView = ItemsView.AllView;
            main.ChooseDesign(design.Code);
            main.Go(main.TasksTab);
            await Idle();
            var view = (ItemsView)main.Page.Content;
            view.ShowTaskLists();
            await Idle();
            var search = Require<TextBox>(view, "workspace-search");
            var sort = Find<Button>(view, "workspace-sort");
            var filter = Find<Button>(view, "workspace-filter");
            check((sort is { IsVisible: true }) == left && (filter is { IsVisible: true }) == left && (Find<ComboBox>(view, "list-sort") is { IsVisible: true }) == !left,
                p + (left ? "Sort and Filter buttons replace the A–Z / Recent box" : "the A–Z / Recent box is kept"));

            // One search for lists and tasks.
            search.Text = "R1 Verify";
            await Idle();
            check((Find<TextBlock>(view, "search-tasks-heading") != null) == left && (Find<Button>(view, $"edit-task-{item.Id}") != null) == left,
                p + (left ? "a search on the overview also finds tasks" : "the overview search still looks at list names only"));
            if (!left) { search.Clear(); await Idle(); continue; }
            if (sort == null || filter == null) continue;
            check(Descendants(view).OfType<TextBlock>().Any(t => t.Text == "Search") && !sort.IsVisible && !Require<TextBox>(view, "quick-task-title").IsVisible
                    && Require<Button>(view, "workspace-new-task").IsVisible && !Require<Button>(view, "workspace-new").IsVisible,
                p + "search results take the page: no Sort, quick add or New list; New task stays");
            check(Find<Button>(view, $"task-list-badge-{item.Id}") != null, p + "a found task shows which list it is in");
            Require<RadioButton>(view, "search-scope-lists").IsChecked = true;
            await Idle();
            check(Find<Button>(view, $"edit-task-{item.Id}") == null, p + "Lists only hides the tasks");
            Require<RadioButton>(view, "search-scope-tasks").IsChecked = true;
            await Idle();
            check(Find<Button>(view, $"edit-task-{item.Id}") != null && Find<TextBlock>(view, "search-lists-heading") == null, p + "Tasks only shows the tasks and no lists");
            Require<RadioButton>(view, "search-scope-all").IsChecked = true;
            search.Text = "r1 projects";
            await Idle();
            check(Find<TextBlock>(view, "search-lists-heading") != null && Find<Button>(view, $"open-task-list-{list.Id}") != null,
                p + "a list is found by its name, whatever the letter case");
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == list.Id && search.Text == "" && Find<Button>(view, $"edit-task-{item.Id}") != null,
                p + "opening a found list leaves the search and shows the list");
            check(Require<Button>(view, "workspace-new").IsVisible && Text(Require<Button>(view, "workspace-new")) == "+ New task",
                p + "New task is back after a found list is opened");

            // Inside a list the same box searches everything, not just this list.
            search.Text = "Today";
            await Idle();
            var pending = TaskLists.Pending(state.Settings.TaskLists);
            check(pending == null || Find<Button>(view, $"open-task-list-{pending.Id}") != null, p + "a search from inside a list still finds other lists");
            search.Clear();
            await Idle();
            check(view.CurrentLocation.ListId == list.Id && sort.IsVisible, p + "clearing the search returns to the list");
            // A search from inside a list can find that same list: opening it must leave the results.
            search.Text = "r1 projects";
            await Idle();
            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == list.Id && search.Text == "" && sort.IsVisible && Find<Button>(view, $"edit-task-{item.Id}") != null,
                p + "opening the list you are already in leaves the search");
            view.ShowTaskLists();
            await Idle();
            search.Text = "R1";
            await Idle();
            search.Clear();
            await Idle();
            check(view.CurrentLocation.IsOverview && Require<Button>(view, "workspace-new").IsVisible && Text(Require<Button>(view, "workspace-new")) == "+ New list",
                p + "New list is back when the overview search is cleared");
            view.OpenTaskList(list.Id);
            await Idle();

            // Sort and Filter for tasks.
            check(Text(sort).StartsWith("Sort: ") && Ticked(view.SortMenu(), "sort-task-" + TaskFind.EffectiveTaskSort(null, state.Phone.Sort(Tab.TASKS)).ToLowerInvariant()),
                p + "the Sort button names the order in use; with no choice made it is the phone's");
            Choose(view.SortMenu(), "sort-task-name");
            await Idle();
            check(Text(sort).Contains("Name") && Descendants(view).OfType<TextBlock>().Any(t => t.Text.StartsWith("Sorted by name ·")), p + "Sort by Name shows one group, A to Z");
            Choose(view.SortMenu(), "sort-order-reversed");
            await Idle();
            check(Text(sort).Contains("reversed") && Descendants(view).OfType<TextBlock>().Any(t => t.Text.StartsWith("Sorted by name · reversed")), p + "Reversed flips the order");
            var current = state.Item(item.Id)!;
            Choose(view.FilterMenu(), current.DueAt == null ? "filter-due-dated" : "filter-due-undated");
            await Idle();
            check(Find<Button>(view, $"edit-task-{item.Id}") == null && Text(filter).StartsWith("Filter · 1 on"), p + "a due-date filter hides the tasks that do not match and counts itself");
            Choose(view.FilterMenu(), current.DueAt == null ? "filter-due-undated" : "filter-due-dated");
            await Idle();
            check(Find<Button>(view, $"edit-task-{item.Id}") != null, p + "the matching due-date filter keeps the task");
            Choose(view.FilterMenu(), "filter-clear");
            await Idle();
            check(Find<Button>(view, $"edit-task-{item.Id}") != null && Text(filter).StartsWith("Filter ▾") && !view.FilterMenu().Items.OfType<MenuItem>().Last().IsEnabled,
                p + "Clear filters brings every task back");

            // Sort and Filter for lists.
            view.ShowTaskLists();
            await Idle();
            search.Clear();
            await Idle();
            check(Ticked(view.SortMenu(), "sort-list-name") && Text(sort).StartsWith("Sort: Name"), p + "lists start sorted by Name");
            Choose(view.SortMenu(), "sort-list-active");
            await Idle();
            var firstCard = Descendants(view).OfType<Button>().Select(AutomationProperties.GetAutomationId).First(id => id.StartsWith("open-task-list-"));
            check(Text(sort).Contains("Most active tasks") && (pending == null || (firstCard == $"open-task-list-{pending.Id}" && Find<TextBlock>(view, "lists-standing-heading") != null)),
                p + "another list order keeps Today's Pending first, under Always here");
            Choose(view.FilterMenu(), "filter-type-recursive");
            await Idle();
            check(Find<Button>(view, $"open-task-list-{list.Id}") == null && Text(filter).StartsWith("Filter · 1 on") && Find<Button>(view, "open-task-list-0") == null,
                p + "Recursive lists only hides the normal lists, and Always here with them");
            Choose(view.FilterMenu(), "filter-type-normal");
            await Idle();
            check(Find<Button>(view, $"open-task-list-{list.Id}") != null, p + "Normal lists shows the normal lists");
            Choose(view.FilterMenu(), "filter-clear");
            ItemsView.ResetSortAndFilter();
            view.Refresh();
            await Idle();
            check(Text(sort).StartsWith("Sort: Name") && Text(filter).StartsWith("Filter ▾"), p + "Sort and Filter are back to their first choices");
        }
        ItemsView.ResetSortAndFilter();
        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
    }

    /// <summary>
    /// 2.33 (round 3, step 3): in design A the buttons line up on the left, a list's and a task's name open their
    /// editors, ⋯ and the row actions sit beside the name, UNDO sits on the ticked row and a message shows in the
    /// strip under the buttons. Designs B, C and D keep their layout until their own drawings are approved.
    /// </summary>
    private static async Task ButtonsOnTheLeft(MainWindow main, Action<bool, string> check, TaskList list, Item item)
    {
        var state = AppState.Current;
        state.UpdateSettings(s => s with { Phone = s.Phone with { TasksMoveDelaySec = 1 } });
        foreach (var design in Designs.All)
        {
            bool left = Designs.ButtonsLeft(design.Code);
            string p = "R3 " + design.Letter + ": ";
            ItemsView.CommandView = ItemsView.AllView;
            main.ChooseDesign(design.Code);
            main.Go(main.TasksTab);
            await Idle();
            var view = (ItemsView)main.Page.Content;
            view.ShowTaskLists();
            await Idle();

            // List card: click the name to edit, ⋯ beside the name, anywhere else opens the list.
            var listName = Find<Button>(view, $"edit-task-list-{list.Id}");
            check((listName != null) == left, p + (left ? "a list's name is its edit button" : "list cards keep their layout"));
            // 2.34.0: the progress bar is under the list's name, starting at the same left edge (it was at the far right).
            var progress = Find<WrapPanel>(view, $"task-list-progress-{list.Id}");
            check((progress != null) == left, p + (left ? "list progress sits under the list's name" : "list cards keep their progress column"));
            if (progress != null && listName != null)
            {
                var nameRow = Ancestors(listName).OfType<WrapPanel>().First();
                var at = progress.TranslatePoint(new Point(0, 0), nameRow);
                check(Math.Abs(at.X) < 1 && at.Y >= nameRow.ActualHeight - 1, p + "list progress starts at the name's left edge, on the line below it");
            }
            if (listName != null)
            {
                check(SameRow<WrapPanel>(listName, Require<Button>(view, $"list-share-{list.Id}")) && Find<Button>(view, $"task-list-menu-{list.Id}") == null,
                    p + "the list's action icons sit beside its name, with no ⋯");
                Click(listName);
                await Idle();
                check(Application.Current.Windows.OfType<TaskListEditor>().Count() == 1 && view.CurrentLocation.IsOverview,
                    p + "one click on a list's name opens its editor and does not open the list");
            }
            else TaskListEditor.Edit(TaskLists.Live(state.Settings.TaskLists).First(l => l.Id == list.Id));
            await Idle();
            var listEditor = Application.Current.Windows.OfType<TaskListEditor>().Single();
            var save = Require<Button>(listEditor, "editor-save");
            var cancel = Require<Button>(listEditor, "editor-cancel");
            check(save.Parent is StackPanel row && ReferenceEquals(cancel.Parent, row)
                    && row.HorizontalAlignment == (left ? HorizontalAlignment.Left : HorizontalAlignment.Right)
                    && row.Children.IndexOf(save) < row.Children.IndexOf(cancel) == left,
                p + (left ? "popup buttons are bottom left, Save then Cancel" : "popup buttons keep their place on the right"));
            listEditor.Close();
            await Idle();
            var pending = TaskLists.Pending(state.Settings.TaskLists);
            check(pending == null || Find<Button>(view, $"edit-task-list-{pending.Id}") == null, p + "Today's Pending keeps its fixed name");

            Click(Require<Button>(view, $"open-task-list-{list.Id}"));
            await Idle();
            check(view.CurrentLocation.ListId == list.Id, p + "the card opens the list");
            check((Find<Button>(view, "edit-current-list") is { IsVisible: true }) == !left, p + (left ? "no separate Edit list… button" : "Edit list… button kept"));
            check(ItemsView.ListMenu(list, list.Id).Items.OfType<MenuItem>().Any(m => m.Header is string h && h.StartsWith("Edit")) == !left,
                p + (left ? "the list menu has no Edit line" : "the list menu keeps Edit list…"));
            var bar = Find<WrapPanel>(view, "workspace-actions");
            check((bar != null) == left, p + (left ? "one row of buttons under the name" : "buttons keep their place"));
            if (left && bar != null)
            {
                var title = Require<Button>(view, "edit-current-list-name");
                check(title.IsHitTestVisible && SameRow<DockPanel>(title, Require<Button>(view, "current-list-share")), p + "the action icons sit beside the open list's name");
                Click(title);
                await Idle();
                check(Application.Current.Windows.OfType<TaskListEditor>().Count() == 1, p + "one click on the open list's name opens its editor");
                foreach (var window in Application.Current.Windows.OfType<TaskListEditor>().ToArray()) window.Close();
                await Idle();
                var inBar = Descendants(bar).OfType<FrameworkElement>().Select(AutomationProperties.GetAutomationId).ToHashSet();
                check(inBar.Contains("workspace-new") && inBar.Contains("filter-active") && inBar.Contains("share-current-list"),
                    p + "New task, Active / Done and Share are in that row");
                check(bar.TranslatePoint(new Point(0, 0), view).X < 2 && Require<Button>(view, "workspace-new").TranslatePoint(new Point(0, 0), view).X < 2,
                    p + "the row starts at the left edge with New task");
                check(Require<Button>(view, "quick-task-add").TranslatePoint(new Point(0, 0), view).X < view.ActualWidth / 2,
                    p + "Add sits right after the quick-add box");
            }

            // Task row: name opens the editor, row actions beside the name, UNDO on the ticked row.
            var taskName = Require<Button>(view, $"edit-task-{item.Id}");
            var delete = Find<Button>(view, $"task-delete-{item.Id}");
            check((delete != null) == left, p + (left ? "Delete sits on the task's row" : "task rows keep their layout"));
            if (delete != null)
            {
                check(SameRow<WrapPanel>(taskName, delete) && SameRow<WrapPanel>(taskName, Require<Button>(view, $"task-done-{item.Id}"))
                    && Find<Button>(view, $"task-menu-{item.Id}") == null,
                    p + "Done and Delete sit beside the task's name as icons, with no ⋯");
                check(Find<Button>(view, $"task-pencil-{item.Id}") == null, p + "no separate pencil at the far end of the row");
                Click(taskName);
                await Idle();
                var taskEditor = Application.Current.Windows.OfType<ItemEditor>().Single();
                var taskSave = Require<Button>(taskEditor, "editor-save");
                var taskRow = (StackPanel)taskSave.Parent;
                var remove = taskRow.Children.OfType<Button>().FirstOrDefault(b => b.Content as string == "Delete…");
                check(remove != null && taskRow.Children.IndexOf(taskSave) < taskRow.Children.IndexOf(Require<Button>(taskEditor, "editor-cancel"))
                        && taskRow.Children.IndexOf(Require<Button>(taskEditor, "editor-cancel")) < taskRow.Children.IndexOf(remove),
                    p + "the task popup's buttons read Save · Cancel · Delete");
                taskEditor.Close();
                await Idle();
            }
            var box = Require<CheckBox>(view, $"complete-task-{item.Id}");
            box.IsChecked = true;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Idle();
            var undo = Require<Button>(view, $"done-undo-item-{item.Id}");
            check(SameRow<WrapPanel>(Require<Button>(view, $"edit-task-{item.Id}"), undo) == left,
                p + (left ? "UNDO sits on the ticked row, beside the name" : "the countdown strip keeps its place"));
            if (left) check(Find<Button>(view, $"task-delete-{item.Id}") == null, p + "the row actions step aside while the countdown runs");
            Click(undo);
            await Idle();
            check(!state.Item(item.Id)!.Done && !DoneFlow.IsBusy(DoneFlow.Key(item)), p + "UNDO on the row keeps the task Active");

            // Message and its Undo.
            bool undone = false;
            main.Snack("R3 message", () => undone = true);
            await Idle();
            var strip = Find<Border>(view, "message-strip");
            var bottom = (Border)main.FindName("SnackBar");
            check((strip is { IsVisible: true }) == left && bottom.IsVisible == !left,
                p + (left ? "a message shows in the strip, not in the bottom bar" : "a message stays in the bar at the bottom"));
            if (left && strip != null && bar != null)
            {
                var at = strip.TranslatePoint(new Point(0, 0), view);
                check(at.X < 2 && at.Y > bar.TranslatePoint(new Point(0, 0), view).Y, p + "the strip is directly under the buttons, at the left edge");
                Click(Require<Button>(view, "message-undo"));
            }
            else Click((Button)main.FindName("SnackUndo"));
            await Idle();
            check(undone && Find<Border>(view, "message-strip") is not { IsVisible: true } && !bottom.IsVisible, p + "Undo in the message runs and clears it");
            if (left)
            {
                main.Snack("R3 message on another page");
                main.Go(main.CallsTab);
                await Idle();
                check(Find<Border>(main.MessageSlot, "message-strip") is { IsVisible: true }, p + "a page without its own strip shows the message top left");
                main.Go(main.TasksTab);
                await Idle();
                check(Find<Border>(view, "message-strip") is { IsVisible: true }, p + "the message follows back under the buttons");
                // A long message in the narrowest window wraps; its Undo stays inside the page.
                double width = main.Width;
                main.Width = main.MinWidth;
                await Idle();
                main.Snack("R3 " + string.Join(" ", Enumerable.Repeat("a long list name", 14)) + " back to Active", () => { });
                await Idle();
                var narrowUndo = Require<Button>(view, "message-undo");
                check(narrowUndo.IsVisible && narrowUndo.TranslatePoint(new Point(narrowUndo.ActualWidth, 0), view).X <= view.ActualWidth + 1,
                    p + "in a narrow window a long message wraps and Undo stays inside the page");
                main.Width = width;
                await Idle();
            }
        }
        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
    }

    /// <summary>
    /// 2.25 (issue #38, design remindly-2.22.0.D1): Share ▾, the one-click copies, Ctrl+Shift+C and the Share window's
    /// five scenarios on the approved example (A to H, four Done, four Active). No browser or mail app is started.
    /// </summary>
    private static async Task ShareAndCopy(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        const string Full = "A - Done\nB - Active\nC - Done\nD - Done\nE - Active\nF - Active\nG - Done\nH - Active";
        var state = AppState.Current;
        long t = state.Now;
        var list = new TaskList { Id = Ids.Next(), Name = "S1 My list", CreatedAt = t, UpdatedAt = t };
        state.UpdateSettings(s => TaskLists.Mirror(s with
        {
            TaskLists = s.TaskLists.Append(list).ToList(), TaskShareStatus = true, TaskShareHeading = false, TaskShareNumbers = false,
        }));
        int n = 0;
        var items = "ABCDEFGH".Select(c => state.NewItem(Tab.TASKS, c.ToString()) with
        {
            ListId = list.Id, Group = list.Name, CreatedAt = t + n++, Done = "ACDG".Contains(c), DoneAt = "ACDG".Contains(c) ? t : null,
        }).ToList();
        var secret = state.NewItem(Tab.TASKS, "S1 Secret") with { ListId = list.Id, Group = list.Name, Personal = true, CreatedAt = t + 50 };
        state.UpsertMany(items.Append(secret));
        string Stamp() => string.Join(",", items.Append(secret).Select(i => state.Item(i.Id) is { } x ? $"{x.UpdatedAt}:{x.Done}:{x.DeletedAt}" : "gone"));
        string before = Stamp();
        void Tick(CheckBox box, bool on) { box.IsChecked = on; box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        void Choose(MenuItem entry) => entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        TaskShareWindow Window() => Application.Current.Windows.OfType<TaskShareWindow>().Single();

        main.ChooseDesign(Designs.Fluent);
        main.Go(main.TasksTab);
        await Idle();
        var view = (ItemsView)main.Page.Content;
        view.ShowTaskLists();
        await Idle();
        check(!Require<Button>(view, "share-current-list").IsVisible, "Share: no Share button on the Lists page");
        var card = ItemsView.ListMenu(list, list.Id).Items.OfType<MenuItem>().ToList();
        check(card.Take(2).Select(m => (string)m.Header).SequenceEqual(new[] { "Share…", "Copy full list" }) && card.Take(2).All(m => m.IsEnabled),
            "Share: a list card's menu starts with Share… and Copy full list");
        check(ItemsView.ListMenu(null, 0).Items.Count == 2, "Share: Un-grouped's menu holds the two share lines only");

        view.OpenTaskList(list.Id);
        await Idle();
        check(Require<Button>(view, "share-current-list").IsVisible, "Share: Share ▾ is shown inside a list");
        var menu = view.ShareMenu().Items.OfType<MenuItem>().ToDictionary(m => AutomationProperties.GetAutomationId(m));
        check(menu.Count == 6 && menu.Values.All(m => m.IsEnabled), "Share: the menu has six lines, all enabled");
        check(menu["share-copy-active"].InputGestureText == "4" && menu["share-copy-done"].InputGestureText == "4", "Share: the menu shows the Active and Done counts");

        bool clipboard = TaskShareActions.Copy("Remindly clipboard probe");
        check(true, "Share: this machine's clipboard can be written = " + clipboard);
        check(view.HandleWorkspaceShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift), "Share: workspace handles Ctrl+Shift+C");
        check(TaskShareActions.LastText == Full, "Share: Ctrl+Shift+C copies the full list as 'A - Done' lines without the Personal task");
        Choose(menu["share-copy-active"]);
        check(TaskShareActions.LastText == "B - Active\nE - Active\nF - Active\nH - Active", "Share: Copy Active only");
        Choose(menu["share-copy-done"]);
        check(TaskShareActions.LastText == "A - Done\nC - Done\nD - Done\nG - Done", "Share: Copy Done only");
        Choose(menu["share-copy-names"]);
        check(TaskShareActions.LastText == "A\nB\nC\nD\nE\nF\nG\nH", "Share: Copy item names only");

        Choose(menu["share-choose"]);
        await Idle();
        var window = Window();
        var preview = Require<TextBox>(window, "task-share-preview");
        var custom = Require<RadioButton>(window, "task-share-scope-custom");
        check(custom.IsChecked == true && preview.Text == Full, "Share: Choose items… opens on Choose items with every item ticked");
        foreach (var other in items.Where(i => !"AGH".Contains(i.Title))) Tick(Require<CheckBox>(window, $"task-share-pick-{other.Id}"), false);
        check(preview.Text == "A - Done\nG - Done\nH - Active", "Share: a custom pick of A, G and H");
        check((string)custom.Content == "Choose items · 3 of 8", "Share: the chip counts the ticked items");
        await Idle();
        capture(window, "share-window-choose-items");
        var work = SystemParameters.WorkArea;
        check(window.ActualHeight <= TaskShare.MaxWindowHeight(work.Height) + 1, "Share: the window is no taller than three quarters of the screen");
        check(double.IsNaN(window.Top) || window.Top < work.Top - 1 || window.Top >= work.Bottom
            || window.Top + window.ActualHeight <= work.Top + work.Height * 0.75 + 1.5, "Share: the window ends above the lower quarter of the screen");
        Require<RadioButton>(window, "task-share-scope-active").IsChecked = true;
        check(preview.Text == "B - Active\nE - Active\nF - Active\nH - Active", "Share: Active chip");
        Require<RadioButton>(window, "task-share-scope-done").IsChecked = true;
        check(preview.Text == "A - Done\nC - Done\nD - Done\nG - Done", "Share: Done chip");
        Require<RadioButton>(window, "task-share-scope-all").IsChecked = true;
        Tick(Require<CheckBox>(window, "task-share-status"), false);
        check(preview.Text == "A\nB\nC\nD\nE\nF\nG\nH", "Share: Show status off gives the item names only");
        Tick(Require<CheckBox>(window, "task-share-heading"), true);
        Tick(Require<CheckBox>(window, "task-share-numbers"), true);
        Tick(Require<CheckBox>(window, "task-share-status"), true);
        check(preview.Text.StartsWith("S1 My list:-\n\n1. A - Done\n2. B - Active"), "Share: list name on top and numbered lines");
        Tick(Require<CheckBox>(window, "task-share-heading"), false);
        Tick(Require<CheckBox>(window, "task-share-numbers"), false);
        custom.IsChecked = true;
        Click(Require<Button>(window, "task-share-pick-none"));
        check(!Require<Button>(window, "editor-save").IsEnabled && !Require<Button>(window, "task-share-whatsapp").IsEnabled
            && !Require<Button>(window, "task-share-mail").IsEnabled, "Share: nothing ticked disables Copy, WhatsApp and E-mail");
        check(Require<TextBlock>(window, "task-share-note").Text.StartsWith("Nothing to share"), "Share: nothing ticked says why");
        Click(Require<Button>(window, "task-share-pick-all"));
        check(preview.Text == Full && Require<TextBlock>(window, "task-share-note").Text == "8 lines · 4 done · 4 active · 1 Personal task left out",
            "Share: the summary counts the lines and names the Personal task left out");
        Click(Require<Button>(window, "task-share-whatsapp"));
        await Idle();
        check(!window.IsVisible && TaskShareActions.LastUrl == TaskShare.WhatsAppUrl(Full), "Share: WhatsApp gets the previewed text and the window closes");

        Choose(menu["share-open"]);
        await Idle();
        window = Window();
        check(Require<RadioButton>(window, "task-share-scope-all").IsChecked == true, "Share: Share… opens on Full list");
        capture(window, "share-window-full-list");
        Click(Require<Button>(window, "task-share-mail"));
        await Idle();
        check(!window.IsVisible && TaskShareActions.LastUrl == TaskShare.MailUrl("S1 My list", Full), "Share: E-mail gets the list name as subject and the text as body");

        TaskShareWindow.OpenFor(view.ShareSource(), TaskShareScope.Done);
        await Idle();
        window = Window();
        Click(Require<Button>(window, "editor-save"));
        await Idle();
        check(TaskShareActions.LastText == "A - Done\nC - Done\nD - Done\nG - Done", "Share: the window's Copy copies the previewed text");
        check(clipboard ? !window.IsVisible : window.IsVisible, "Share: Copy closes the window, or keeps it open with a warning when the clipboard is busy");
        if (window.IsVisible) window.Close();

        var longText = string.Join("\n", Enumerable.Range(1, 400).Select(k => $"Task number {k} - Active"));
        var urlBefore = TaskShareActions.LastUrl;
        TaskShareActions.WhatsApp(longText);
        check(TaskShareActions.LastUrl == urlBefore && TaskShareActions.LastText == longText, "Share: a list too long for a link is copied instead of opened");

        check(Stamp() == before, "Share: sharing and copying changed no task");
        main.Go(main.LearnTab);
        await Idle();
        check(main.Page.Content is ItemsView learn && Require<Button>(learn, "share-current-list").IsVisible, "Share: Learn has the Share ▾ button");
        main.Go(main.SettingsTab);
        await Idle();
        await OpenSettingsTab(main, SettingsTabs.Tasks);
        check(Require<CheckBox>(main, "settings-task-share-status").IsVisible && Require<CheckBox>(main, "settings-task-share-status").IsChecked == true && Require<CheckBox>(main, "settings-task-share-heading").IsChecked == false
            && Require<CheckBox>(main, "settings-task-share-numbers").IsChecked == false, "Share: Settings → Sharing a list has the three Task lists switches");
        main.Go(main.TasksTab);
        await Idle();
    }

    /// <summary>Round 6: open the real Fluent action panels, preserve Undo, and keep the other designs unchanged.</summary>
    private static async Task RoundSixActionIcons(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        var state = AppState.Current;
        var oldPhone = state.Phone;
        string oldIcons = state.Settings.ActionIcons;
        long now = state.Now;
        var list = new TaskList { Id = Ids.Next(), Name = "R6 Icon actions", CreatedAt = now, UpdatedAt = now };
        var recurring = TaskListCycle.WithType(new TaskList { Id = Ids.Next(), Name = "R6 Daily icons", CreatedAt = now, UpdatedAt = now },
            true, "DAILY", null, 1, "D", 0, now);
        state.UpdateSettings(s => TaskLists.EnsurePending(TaskLists.Mirror(s with
        {
            ActionIcons = ActionIconModes.Always,
            TaskLists = s.TaskLists.Append(list).Append(recurring).ToList(),
            Phone = s.Phone with { TasksMoveDelaySec = 3, DeleteStyle = "UNDO", TabGestureOv = new() },
        }), now));
        var task = state.NewItem(Tab.TASKS, "R6 Dated task") with
        { ListId = list.Id, Group = list.Name, DueAt = now + 86_400_000, Url = "https://example.test/remindly", AlertType = "OFF" };
        var undated = state.NewItem(Tab.TASKS, "R6 Undated task") with
        { ListId = list.Id, Group = list.Name, DueAt = null, Url = null, AlertType = "OFF" };
        var done = state.NewItem(Tab.TASKS, "R6 Done task") with
        { ListId = list.Id, Group = list.Name, Done = true, DoneAt = now, AlertType = "OFF" };
        // A task without a list, due two days ago: 2.38 shows it in Today's Pending, reading today's date.
        var loose = state.NewItem(Tab.TASKS, "R6 Task without a list") with
        { ListId = null, Group = null, DueAt = now - 2 * 86_400_000L, DueHasTime = true, AlertType = "OFF" };
        state.UpsertMany(new[] { task, undated, done, loose });
        void Check(bool ok, string message) => check(ok, "R6: " + message);
        static List<MenuItem> Actions(ContextMenu menu) => menu.Items.OfType<MenuItem>()
            .Where(m => m.Tag as string is "round6-icon" or "round6-chip").ToList();
        static MenuItem Action(ContextMenu menu, string id) => menu.Items.OfType<MenuItem>()
            .First(m => AutomationProperties.GetAutomationId(m) == id);
        static void Choose(MenuItem entry) => entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        static bool SameBrush(Brush? a, Brush? b) => a is SolidColorBrush x && b is SolidColorBrush y && x.Color == y.Color;
        void Icons(ContextMenu menu, params (string Id, string Tone)[] expected)
        {
            var actions = Actions(menu);
            Check(actions.Select(AutomationProperties.GetAutomationId).SequenceEqual(expected.Select(e => e.Id)),
                "icon panel keeps the approved action order");
            foreach (var (id, tone) in expected)
            {
                var entry = Action(menu, id);
                Check(entry.Icon is DependencyObject icon && Descendants(icon).OfType<Border>().Any(b =>
                        b.CornerRadius.TopLeft >= 12 && SameBrush(b.Background, WorkspaceUi.ActionBrush(tone)))
                    && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(entry)) && entry.ToolTip != null,
                    id + " has its coloured circle, name for accessibility and tooltip");
            }
        }
        // 2.38: the same actions as round buttons on the row itself.
        void RowIcons(StackPanel row, params (string Id, string Tone)[] expected)
        {
            var buttons = row.Children.OfType<Button>().ToList();
            Check(buttons.Select(AutomationProperties.GetAutomationId).SequenceEqual(expected.Select(e => e.Id)),
                AutomationProperties.GetAutomationId(row) + " shows its icons on the row in the approved order");
            foreach (var (id, tone) in expected)
            {
                var button = buttons.FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == id);
                Check(button != null && SameBrush(button.Background, WorkspaceUi.ActionBrush(tone))
                    && !string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)) && button.ToolTip != null,
                    id + " is a coloured round icon with a name for accessibility and a tooltip");
            }
        }
        async Task<ContextMenu> Open(Button trigger, string id)
        {
            if (WorkspaceUi.ActiveMenu is { } previous) previous.IsOpen = false;
            Click(trigger);
            await Idle();
            var menu = WorkspaceUi.ActiveMenu ?? throw new InvalidOperationException("R6 action panel did not open: " + id);
            Check(menu.IsOpen && ReferenceEquals(menu.PlacementTarget, trigger)
                && AutomationProperties.GetAutomationId(menu) == id && menu.Tag as string == "round6-icon-panel",
                id + " opens from its visible button");
            Check(menu.HorizontalContentAlignment == HorizontalAlignment.Left
                && Descendants(menu).OfType<WrapPanel>().Any(p => p.HorizontalAlignment == HorizontalAlignment.Left),
                id + " renders its icons starting at the left");
            return menu;
        }
        async Task Close(ContextMenu menu) { menu.IsOpen = false; await Idle(); }

        try
        {
            ItemsView.ResetSortAndFilter();
            main.ChooseDesign(Designs.Fluent);
            main.Go(main.SettingsTab);
            await Idle();
            await OpenSettingsTab(main, SettingsTabs.Appearance);
            Check(Require<RadioButton>(main, "settings-action-icons-always").IsChecked == true
                && Require<RadioButton>(main, "settings-action-icons-on_hover").IsVisible,
                "Appearance offers Always shown by default and When you point at a row");
            main.Go(main.TasksTab);
            await Idle();
            var view = (ItemsView)main.Page.Content;
            view.ShowTaskLists();
            Require<TextBox>(view, "workspace-search").Text = "R6 Icon actions";
            await Idle();
            // 2.38 (Round 6, option A as approved): no ⋯ on a list card — its actions are icons beside the name.
            Icons(ItemsView.ListMenu(list, list.Id), ("list-share", "blue"), ("list-copy", "teal"), ("list-pin", "amber"),
                ("list-sub", "green"), ("list-move", "blue"), ("list-delete", "red"));
            var listRow = Require<StackPanel>(view, $"task-list-icons-{list.Id}");
            RowIcons(listRow, ($"list-share-{list.Id}", "blue"), ($"list-copy-{list.Id}", "teal"), ($"list-pin-{list.Id}", "amber"),
                ($"list-sub-{list.Id}", "green"), ($"list-move-{list.Id}", "blue"), ($"list-delete-{list.Id}", "red"));
            Check(Find<Button>(view, $"task-list-menu-{list.Id}") == null, "a Fluent list card has no ⋯ button");
            Check(Require<Button>(view, $"list-delete-{list.Id}").Margin.Left > Require<Button>(view, $"list-pin-{list.Id}").Margin.Left,
                "Delete is last with a separate gap");
            Check(listRow.Opacity == 1 && listRow.IsHitTestVisible, "Always shown exposes the list card's icons without pointing at it");
            Check(Ancestors(listRow).OfType<FrameworkElement>().All(e => e.ContextMenu == null),
                "right-clicking a Fluent list card has no attached context menu");
            Check(Find<Button>(view, "open-task-list-0") == null, "a search for a list's name does not show the Un-grouped card");

            view.OpenTaskList(list.Id);
            await Idle();
            Check(Find<Button>(view, "current-list-menu") == null, "an open Fluent list has no ⋯ button beside its name");
            RowIcons(Require<StackPanel>(view, "current-list-icons"), ("current-list-share", "blue"), ("current-list-copy", "teal"),
                ("current-list-pin", "amber"), ("current-list-sub", "green"), ("current-list-move", "blue"), ("current-list-delete", "red"));
            Click(Require<Button>(view, "current-list-pin"));
            await Idle();
            Check(state.Settings.TaskLists.First(l => l.Id == list.Id).Pinned
                && AutomationProperties.GetName(Require<Button>(view, "current-list-pin")).StartsWith("Unpin"),
                "Pin changes the icon's action to Unpin");
            Click(Require<Button>(view, "current-list-pin"));
            await Idle();
            Check(!state.Settings.TaskLists.First(l => l.Id == list.Id).Pinned, "Unpin puts the list back");
            view.OpenTaskList(recurring.Id);
            await Idle();
            RowIcons(Require<StackPanel>(view, "current-list-icons"), ("current-list-share", "blue"), ("current-list-copy", "teal"),
                ("current-list-pin", "amber"), ("current-list-sub", "green"), ("current-list-move", "blue"),
                ("current-list-reset", "violet"), ("current-list-delete", "red"));

            // Today's Pending: Share and Copy only. 2.38: it also shows the task that has no list, every card reads
            // today's date without a time, and there is no Overdue group and no Move to today in it.
            long pendingId = TaskLists.Pending(state.Settings.TaskLists)!.Id;
            view.OpenTaskList(pendingId);
            await Idle();
            Choose(Action(view.SortMenu(), "sort-task-due"));   // the day groups, whatever order the phone uses
            await Idle();
            RowIcons(Require<StackPanel>(view, "current-list-icons"), ("current-list-share", "blue"), ("current-list-copy", "teal"));
            Check(Find<Button>(view, $"edit-task-{loose.Id}") != null && state.Item(loose.Id) is { ListId: null, Group: null },
                "a task without a list from before 2.43 is still shown in Today's Pending and is not rewritten");
            var looseDate = Require<TextBlock>(view, $"task-meta-{loose.Id}");
            Check(looseDate.Text.StartsWith("Today · ") && !looseDate.Text.Contains(':') && !SameBrush(looseDate.Foreground, Ui.Res("DangerBrush")),
                "a Today's Pending card reads today's date without a time, even when its stored due date has passed");
            Check(state.Item(loose.Id)!.DueAt == loose.DueAt, "showing today's date does not change the stored due date");
            Check(Descendants(view).OfType<TextBlock>().Any(t => t.Text.StartsWith(TaskFind.TodayLabel(state.Now) + " · "))
                && !Descendants(view).OfType<TextBlock>().Any(t => t.Text.StartsWith("Overdue ·")),
                "Today's Pending has one Today group and no Overdue group");
            Check(Find<Button>(view, $"task-done-{loose.Id}") != null && Find<Button>(view, $"task-today-{loose.Id}") == null,
                "a Today's Pending card has no Move to today icon");
            view.OpenTaskList(0);
            await Idle();
            Check(view.CurrentLocation.ListId == TaskLists.UngroupedId && Find<Button>(view, $"edit-task-{loose.Id}") != null
                && !Require<StackPanel>(view, "current-list-icons").IsVisible,
                "Un-grouped opens as a list of its own and shows the task without a list");

            view.OpenTaskList(list.Id);
            await Idle();
            var card = Require<Border>(view, $"task-card-{task.Id}");
            var row = Require<StackPanel>(view, $"task-row-actions-{task.Id}");
            var added = Require<TextBlock>(view, $"task-added-{task.Id}");
            Check(card.ContextMenu == null && Ancestors(Require<Button>(view, $"edit-task-{task.Id}")).OfType<FrameworkElement>().All(e => e.ContextMenu == null),
                "right-clicking a Fluent task card has no attached context menu");
            Check(added.Text.StartsWith("Added ") && SameBrush(added.Foreground, Ui.Res("SuccessBrush")),
                "the Added date is green");
            Check(row.Opacity == 1 && row.IsHitTestVisible, "Always shown exposes the row's icons without pointing at it");
            Check(Find<Button>(view, $"task-menu-{task.Id}") == null, "a Fluent task row has no ⋯ button");
            // 2.43: Copy to Today's Pending and Move to another list sit before Delete.
            Icons(ItemsView.ItemMenu(task), ("task-action-done", "green"), ("task-action-snooze", "indigo"), ("task-action-today", "orange"),
                ("task-action-link", "sky"), ("task-action-topending", "green"), ("task-action-move", "blue"), ("task-action-delete", "red"));
            RowIcons(row, ($"task-done-{task.Id}", "green"), ($"task-snooze-{task.Id}", "indigo"), ($"task-today-{task.Id}", "orange"),
                ($"task-link-{task.Id}", "sky"), ($"task-topending-{task.Id}", "green"), ($"task-move-{task.Id}", "blue"), ($"task-delete-{task.Id}", "red"));
            Check(Require<Button>(view, $"task-delete-{task.Id}").Margin.Left > Require<Button>(view, $"task-link-{task.Id}").Margin.Left,
                "Delete is the last task icon, with a separate gap");
            Check(Require<StackPanel>(view, $"task-row-actions-{undated.Id}").Children.OfType<Button>().Select(AutomationProperties.GetAutomationId)
                    .SequenceEqual(new[] { $"task-done-{undated.Id}", $"task-today-{undated.Id}", $"task-topending-{undated.Id}", $"task-move-{undated.Id}", $"task-delete-{undated.Id}" }),
                "undated tasks without links omit unavailable actions");
            Require<RadioButton>(view, "filter-done").IsChecked = true;
            await Idle();
            var doneIcons = Require<StackPanel>(view, $"task-row-actions-{done.Id}").Children.OfType<Button>().ToList();
            Check(AutomationProperties.GetName(doneIcons.First()) == "Back to Active"
                && doneIcons.All(b => AutomationProperties.GetAutomationId(b) != $"task-snooze-{done.Id}" && AutomationProperties.GetAutomationId(b) != $"task-today-{done.Id}"),
                "Done tasks begin with Back to Active and omit scheduling actions");
            Require<RadioButton>(view, "filter-active").IsChecked = true;
            await Idle();

            var menu = await Open(Require<Button>(view, "share-current-list"), "share-icon-panel");
            Check(Actions(menu).Count == 6 && Actions(menu).All(m => m.Tag as string == "round6-chip" && m.Header is string { Length: > 0 }),
                "Share opens six coloured icons with names");
            await Close(menu);
            menu = await Open(Require<Button>(view, "workspace-sort"), "sort-icon-panel");
            Choose(Action(menu, "sort-task-name"));
            await Close(menu);
            menu = await Open(Require<Button>(view, "workspace-sort"), "sort-icon-panel");
            Check(Action(menu, "sort-task-name").IsChecked && Action(menu, "sort-task-name").Tag as string == "round6-chip"
                && SameBrush(Action(menu, "sort-task-name").Background, Ui.Res("AccentBrush")),
                "Sort fills the chosen named icon");
            await Close(menu);
            menu = await Open(Require<Button>(view, "workspace-filter"), "filter-icon-panel");
            Choose(Action(menu, "filter-due-dated"));
            await Close(menu);
            menu = await Open(Require<Button>(view, "workspace-filter"), "filter-icon-panel");
            Check(Action(menu, "filter-due-dated").IsChecked && Action(menu, "filter-due-dated").Tag as string == "round6-chip"
                && SameBrush(Action(menu, "filter-due-dated").Background, Ui.Res("AccentBrush")),
                "Filter fills the chosen named icon");
            Choose(Action(menu, "filter-clear"));
            await Close(menu);

            Click(Require<Button>(view, $"task-delete-{task.Id}"));
            await Idle();
            Check(state.Item(task.Id)?.DeletedAt != null && Find<Button>(view, $"edit-task-{task.Id}") == null,
                "the Delete icon moves the task to the Bin");
            Click(Require<Button>(view, "message-undo"));
            await Idle();
            Check(state.Item(task.Id)?.DeletedAt == null && Find<Button>(view, $"edit-task-{task.Id}") != null,
                "Undo restores the deleted task");
            Click(Require<Button>(view, $"task-done-{task.Id}"));
            await Idle();
            Check(DoneFlow.IsPending(DoneFlow.Key(task)) && Find<Button>(view, $"task-done-{task.Id}") == null
                && Find<Button>(view, $"task-delete-{task.Id}") == null,
                "Moving to Done gives Undo the row and removes its action icons");
            Click(Require<Button>(view, $"done-undo-item-{task.Id}"));
            await Idle();
            Check(!state.Item(task.Id)!.Done && !DoneFlow.IsBusy(DoneFlow.Key(task)), "countdown Undo keeps the task Active");

            // ── 2.43 (round 8, approved 19 Dec 2026): Today's Pending holds references; Un-grouped; Copy, Remove, Move ──
            Check(Require<CheckBox>(view, "quick-task-also-pending") is { IsVisible: true, IsEnabled: true, IsChecked: true },
                "beside quick add, Also add to Today's Pending starts ticked and can be changed inside a list");
            // The box is forced on only while Today's Pending is open; the user's own choice comes back afterwards.
            Require<CheckBox>(view, "quick-task-also-pending").IsChecked = false;
            view.OpenTaskList(pendingId);
            await Idle();
            Check(Require<CheckBox>(view, "quick-task-also-pending") is { IsChecked: true, IsEnabled: false },
                "inside Today's Pending the box is ticked and cannot be changed");
            view.OpenTaskList(list.Id);
            await Idle();
            Check(Require<CheckBox>(view, "quick-task-also-pending") is { IsChecked: false, IsEnabled: true },
                "leaving Today's Pending gives the box back as the user left it");
            Require<CheckBox>(view, "quick-task-also-pending").IsChecked = true;
            Click(Require<Button>(view, $"task-topending-{undated.Id}"));
            await Idle();
            Check(state.Item(undated.Id) is { InPending: true } copied && copied.ListId == list.Id
                && Find<Button>(view, $"task-offpending-{undated.Id}") != null && Find<Button>(view, $"task-topending-{undated.Id}") == null
                && Find<Border>(view, $"task-pending-tag-{undated.Id}") != null,
                "Copy to Today's Pending adds a reference: the task stays in its list and its row says In Today's Pending");
            view.OpenTaskList(pendingId);
            await Idle();
            Check(Find<Button>(view, $"edit-task-{undated.Id}") != null && Find<Button>(view, $"task-list-badge-{undated.Id}") != null
                && Require<CheckBox>(view, "quick-task-also-pending") is { IsEnabled: false, IsChecked: true },
                "Today's Pending shows the copied task with the list it lives in, and a task added there is always shown there");
            Click(Require<Button>(view, $"task-offpending-{undated.Id}"));
            await Idle();
            Check(state.Item(undated.Id) is { InPending: false, DeletedAt: null } removed && removed.ListId == list.Id
                && Find<Button>(view, $"edit-task-{undated.Id}") == null,
                "Remove from Today's Pending takes only the reference away: the task stays in its list");
            Click(Require<Button>(view, "message-undo"));
            await Idle();
            Check(state.Item(undated.Id)?.InPending == true && Find<Button>(view, $"edit-task-{undated.Id}") != null, "Undo puts the reference back");
            ItemsView.SetPending(state.Item(undated.Id)!, false);
            view.OpenTaskList(list.Id);
            await Idle();
            Click(Require<Button>(view, $"task-move-{undated.Id}"));
            await Idle();
            var move = Application.Current.Windows.OfType<MoveTaskWindow>().Single();
            Check(Require<RadioButton>(move, $"move-task-to-{list.Id}").IsChecked == true && Find<RadioButton>(move, $"move-task-to-{pendingId}") == null,
                "Move shows the lists with the task's own list chosen; Today's Pending is not a place to move to");
            Require<RadioButton>(move, "move-task-to-0").IsChecked = true;
            Click(Require<Button>(move, "editor-save"));
            await Idle();
            Check(!move.IsVisible && state.Item(undated.Id) is { ListId: null, Group: null }, "Move to Un-grouped takes the task out of its list");
            view.OpenTaskList(TaskLists.UngroupedId);
            await Idle();
            Check(Find<Button>(view, $"edit-task-{undated.Id}") != null && Find<Button>(view, $"edit-task-{loose.Id}") != null,
                "the moved task is in Un-grouped with the other tasks that have no list");
            state.Upsert(state.Item(undated.Id)! with { ListId = list.Id, Group = list.Name, InPending = false });
            view.OpenTaskList(list.Id);
            await Idle();
            Click(Require<Button>(view, "workspace-new"));
            await Idle();
            var newTask = Application.Current.Windows.OfType<ItemEditor>().Single();
            var newTaskList = Require<ComboBox>(newTask, "task-editor-list");
            Check(Require<CheckBox>(newTask, "task-editor-also-pending").IsChecked == true && newTaskList.Text.Contains(list.Name)
                && (newTaskList.Items[0]?.ToString() ?? "").Contains(TaskLists.UngroupedName)
                && newTaskList.Items.Cast<object>().All(c => !(c.ToString() ?? "").Contains(TaskLists.PendingName)),
                "New task has the Also add to Today's Pending box, ticked to start with, and Un-grouped as the first list choice");
            Require<TextBox>(newTask, "task-editor-title").Text = "R8 Not in pending";
            Require<CheckBox>(newTask, "task-editor-also-pending").IsChecked = false;
            Click(Require<Button>(newTask, "editor-save"));
            await Idle();
            var quiet = state.LiveItems(Tab.TASKS).FirstOrDefault(i => i.Title == "R8 Not in pending");
            Check(!newTask.IsVisible && quiet is { InPending: false } && quiet.ListId == list.Id
                && !TaskLists.Members(state.Data.Items, pendingId, state.Settings.TaskLists).Any(i => i.Id == quiet.Id),
                "with the box unticked the task is saved in its list only");
            if (quiet != null) state.DeleteForever(quiet);
            view.ShowTaskLists();
            Require<TextBox>(view, "workspace-search").Clear();
            await Idle();
            Check(Find<TextBlock>(view, "lists-standing-heading") != null && Find<Button>(view, "open-task-list-0") != null
                && Find<Button>(view, $"open-task-list-{pendingId}") != null && Find<TextBlock>(view, "task-list-ungrouped-tag") != null,
                "the Lists page keeps Today's Pending and Un-grouped under Always here");

            // ── 2.44 (round 8 part 2, approved 19 Dec 2026): lists inside lists ──
            Click(Require<Button>(view, $"list-sub-{list.Id}"));
            await Idle();
            var insideEditor = Application.Current.Windows.OfType<TaskListEditor>().Last();
            Check(Find<TextBlock>(insideEditor, "task-list-inside")?.Text.Contains(list.Name) == true,
                "New list inside says which list the new list is made inside");
            Require<TextBox>(insideEditor, "task-list-name").Text = "R8 Inside";
            Click(Require<Button>(insideEditor, "editor-save"));
            await Idle();
            var inner = TaskLists.Named(state.Settings.TaskLists, "R8 Inside");
            Check(!insideEditor.IsVisible && inner?.ParentId == list.Id, "the new list is saved inside the list it was made from");
            long innerId = inner?.Id ?? 0;
            Check(Find<Button>(view, $"task-list-toggle-{list.Id}") != null && Find<Button>(view, $"open-task-list-{innerId}") != null
                && Find<TextBlock>(view, $"task-list-inside-{list.Id}")?.Text.Contains("1 list inside") == true,
                "the Tasks page shows the new list under its list, with an arrow and the count of lists inside");
            Click(Require<Button>(view, $"task-list-toggle-{list.Id}"));
            await Idle();
            Check(Find<Button>(view, $"open-task-list-{innerId}") == null && Find<Button>(view, $"task-list-toggle-{list.Id}") != null,
                "the arrow hides the lists inside");
            Click(Require<Button>(view, $"task-list-toggle-{list.Id}"));
            await Idle();
            Check(Find<Button>(view, $"open-task-list-{innerId}") != null, "the arrow shows the lists inside again");
            ItemsView.AddQuick(Tab.TASKS, "R8 Deep task", innerId, false);
            var deep = state.LiveItems(Tab.TASKS).FirstOrDefault(i => i.Title == "R8 Deep task");
            view.OpenTaskList(list.Id);
            await Idle();
            Check(Find<TextBlock>(view, "lists-inside-heading") != null && Find<Button>(view, $"open-task-list-{innerId}") != null
                && deep != null && Find<Button>(view, $"edit-task-{deep.Id}") == null
                && Find<Button>(view, $"edit-task-{undated.Id}") != null,
                "an open list shows the lists inside it above its own tasks; a task of a list inside is not listed as its own");
            view.OpenTaskList(innerId);
            await Idle();
            Check(Find<Button>(view, $"crumb-list-{list.Id}") != null && deep != null && Find<Button>(view, $"edit-task-{deep.Id}") != null
                && Find<TextBlock>(view, "lists-inside-heading") == null,
                "inside the inner list the path names the list it is inside, and its task is shown");
            Click(Require<Button>(view, "current-list-move"));
            await Idle();
            var moveList = Application.Current.Windows.OfType<MoveListWindow>().Last();
            Check(Require<RadioButton>(moveList, $"move-list-to-{list.Id}").IsChecked == true
                && !Require<RadioButton>(moveList, $"move-list-to-{innerId}").IsEnabled
                && Find<RadioButton>(moveList, $"move-list-to-{pendingId}") == null && Find<RadioButton>(moveList, "move-list-to-0") != null,
                "Move list shows the tree with the place it is in chosen; itself cannot be picked and Today's Pending is not offered");
            Require<RadioButton>(moveList, "move-list-to-0").IsChecked = true;
            Click(Require<Button>(moveList, "editor-save"));
            await Idle();
            Check(!moveList.IsVisible && TaskLists.Live(state.Settings.TaskLists).First(l => l.Id == innerId).ParentId == null
                && deep != null && state.Item(deep.Id)?.ListId == innerId,
                "Move to the top level changes only the list's place; its task stays in it");
            Click(Require<Button>(view, "message-undo"));
            await Idle();
            Check(TaskLists.Live(state.Settings.TaskLists).First(l => l.Id == innerId).ParentId == list.Id, "Undo puts the list back inside its list");
            MoveListWindow.Open(TaskLists.Live(state.Settings.TaskLists).First(l => l.Id == list.Id));
            await Idle();
            var moveOuter = Application.Current.Windows.OfType<MoveListWindow>().Last();
            Check(!Require<RadioButton>(moveOuter, $"move-list-to-{innerId}").IsEnabled && !Require<RadioButton>(moveOuter, $"move-list-to-{list.Id}").IsEnabled
                && Require<RadioButton>(moveOuter, "move-list-to-0").IsChecked == true,
                "a list cannot be moved inside itself or a list under it");
            moveOuter.Close();
            await Idle();
            // Deleting a list sends the lists and tasks inside it to the Bin as one row; Restore brings all of it back.
            long stampOuter = state.Now;
            var outer = new TaskList { Id = Ids.Next(), Name = "R8 Outer", CreatedAt = stampOuter, UpdatedAt = stampOuter };
            var nested = new TaskList { Id = Ids.Next(), Name = "R8 Nested", CreatedAt = stampOuter, UpdatedAt = stampOuter, ParentId = outer.Id };
            state.UpdateSettings(x => TaskLists.Mirror(x with { TaskLists = TaskLists.Merge(x.TaskLists, new[] { outer, nested }) }));
            ItemsView.AddQuick(Tab.TASKS, "R8 Nested task", nested.Id, false);
            var nestedTask = state.LiveItems(Tab.TASKS).FirstOrDefault(i => i.Title == "R8 Nested task");
            var goneOuter = state.DeleteTaskList(outer.Id);
            var binRow = state.BinLists.FirstOrDefault(l => l.Id == outer.Id);
            Check(goneOuter is { Inside: 1 } && binRow != null && state.BinLists.All(l => l.Id != nested.Id)
                && state.BinListsInside(binRow).Select(l => l.Id).SequenceEqual(new[] { nested.Id })
                && nestedTask != null && state.BinTasksInside(binRow).Any(i => i.Id == nestedTask.Id)
                && state.BinItems.All(i => i.Id != nestedTask.Id) && TaskLists.Live(state.Settings.TaskLists).All(l => l.Id != nested.Id),
                "deleting a list sends the list inside it and that list's task to the Bin as one row");
            if (binRow != null) state.RestoreBin(new[] { binRow }, Array.Empty<Item>(), Array.Empty<CallReminder>());
            Check(TaskLists.Live(state.Settings.TaskLists).FirstOrDefault(l => l.Id == nested.Id)?.ParentId == outer.Id
                && TaskLists.Live(state.Settings.TaskLists).Any(l => l.Id == outer.Id)
                && nestedTask != null && state.Item(nestedTask.Id) is { DeletedAt: null } restoredDeep && restoredDeep.ListId == nested.Id,
                "Restore brings the list back with the list inside it and its task, in the same place");
            // Clean up, so the checks below see the lists as before.
            foreach (long id in new[] { outer.Id, innerId })
            {
                state.DeleteTaskList(id);
                state.DeleteTaskListForever(id);
            }
            view.ShowTaskLists();
            await Idle();
            Check(Find<Button>(view, $"task-list-toggle-{list.Id}") == null && Find<Button>(view, $"open-task-list-{innerId}") == null,
                "a list with nothing inside has no arrow");

            // ── 2.45 (round 8 part 3, approved 19 Dec 2026): the Today's Pending alarm ──
            var alarmBefore = state.Settings.PendingAlarm;
            Check(Find<TextBlock>(view, "task-list-alarm-tag")?.Text.Contains(PendingAlarm.Head(alarmBefore, state.Now)) == true,
                "the Today's Pending card says what the alarm does");
            ItemsView.SetPending(state.Item(undated.Id)!, true);
            view.OpenTaskList(pendingId);
            await Idle();
            Check(Require<Border>(view, "pending-alarm-strip").IsVisible
                && Require<TextBlock>(view, "pending-alarm-head").Text == PendingAlarm.Head(state.Settings.PendingAlarm, state.Now)
                && Require<TextBlock>(view, "pending-alarm-sub").Text == PendingAlarm.Sub(state.Settings.PendingAlarm, state.Now)
                && Find<Button>(view, "pending-alarm-change") != null,
                "Today's Pending shows the alarm strip: the gap, the next ring and Change");
            state.ChangePendingAlarm(s => PendingAlarm.Resume(s, state.Now) with { On = true, GapMin = 45 });
            await Idle();
            Check(Require<TextBlock>(view, "pending-alarm-head").Text == "Alarm every 45 min"
                && AutomationProperties.GetName(Require<Button>(view, "pending-alarm-pause")) == "Pause for today",
                "a change to the alarm shows on the strip at once");
            Click(Require<Button>(view, "pending-alarm-pause"));
            await Idle();
            Check(PendingAlarm.Stopped(state.Settings.PendingAlarm, state.Now) && Require<TextBlock>(view, "pending-alarm-head").Text == "Alarm paused for today"
                && AutomationProperties.GetName(Require<Button>(view, "pending-alarm-pause")) == "Resume",
                "Pause for today stops the alarm for today and offers Resume");
            Click(Require<Button>(view, "pending-alarm-pause"));
            await Idle();
            Check(!PendingAlarm.Stopped(state.Settings.PendingAlarm, state.Now) && Require<TextBlock>(view, "pending-alarm-head").Text == "Alarm every 45 min",
                "Resume turns the alarm on again for today");
            Click(Require<Button>(view, "pending-alarm-show"));
            await Idle();
            var alarmCard = Application.Current.Windows.OfType<PendingAlarmWindow>().Last();
            Check(Require<TextBlock>(alarmCard, "pending-alarm-title").Text.Contains("still pending")
                && Descendants(alarmCard).OfType<Button>().Any(b => AutomationProperties.GetAutomationId(b).StartsWith("pending-alarm-done-"))
                && Require<TextBlock>(alarmCard, "pending-alarm-note").Text.StartsWith("Next ring:")
                && Find<Button>(alarmCard, "pending-alarm-dismiss") != null && Find<Button>(alarmCard, "pending-alarm-open") != null,
                "the alarm card lists the pending tasks, each with Done, and has Dismiss and Open Today's Pending");
            Click(Require<Button>(alarmCard, "pending-alarm-stop"));
            await Idle();
            Check(!alarmCard.IsVisible && PendingAlarm.Stopped(state.Settings.PendingAlarm, state.Now)
                && Require<TextBlock>(view, "pending-alarm-head").Text == "Alarm paused for today",
                "Stop for today closes the card and stops the alarm for today");
            state.ChangePendingAlarm(s => s with { On = false, StoppedDay = null });
            await Idle();
            Check(Require<TextBlock>(view, "pending-alarm-head").Text == "Alarm is off" && !Require<Button>(view, "pending-alarm-pause").IsVisible,
                "with the alarm off the strip says so and offers only Change");
            Click(Require<Button>(view, "pending-alarm-change"));
            await Idle();
            Check(Find<CheckBox>(main, "settings-pending-alarm-on") is { IsChecked: false, IsVisible: true }
                && Find<RadioButton>(main, "settings-pending-alarm-gap-45") is { IsChecked: true }
                && Find<TextBox>(main, "settings-pending-alarm-from")?.Text == PendingAlarm.TimeText(state.Settings.PendingAlarm.FromMin),
                "Change opens Settings on the Alerts tab with the alarm card: on or off, the fourteen gaps and the hours");
            Check(PendingAlarm.Gaps.All(g => Find<RadioButton>(main, $"settings-pending-alarm-gap-{g}") != null), "all fourteen gaps are offered");
            // A Settings switch saves on a click, as a person would do it; setting the tick alone saves nothing.
            var alarmSwitch = Require<CheckBox>(main, "settings-pending-alarm-on");
            alarmSwitch.IsChecked = true;
            alarmSwitch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Require<RadioButton>(main, "settings-pending-alarm-gap-120").IsChecked = true;
            await Idle();
            Check(state.Settings.PendingAlarm is { On: true, GapMin: 120 } changedAlarm && changedAlarm.UpdatedAt > 0
                && Require<TextBlock>(main, "settings-pending-alarm-next").Text == "Next ring: " + PendingAlarm.NextText(state.Settings.PendingAlarm, state.Now),
                "a change in Settings is saved with its time of change and the next ring is shown");
            // Back as it was, for the checks below.
            state.UpdateSettings(s => s with { PendingAlarm = alarmBefore });
            ItemsView.SetPending(state.Item(undated.Id)!, false);
            main.Go(main.TasksTab);
            await Idle();
            view = (ItemsView)main.Page.Content;
            view.OpenTaskList(list.Id);
            await Idle();

            main.Go(main.SettingsTab);
            await Idle();
            await OpenSettingsTab(main, SettingsTabs.Appearance);
            Require<RadioButton>(main, "settings-action-icons-on_hover").IsChecked = true;
            Check(state.Settings.ActionIcons == ActionIconModes.OnHover, "the row-hover choice is saved from Appearance");
            main.Go(main.TasksTab);
            await Idle();
            view = (ItemsView)main.Page.Content;
            view.OpenTaskList(list.Id);
            await Idle();
            card = Require<Border>(view, $"task-card-{task.Id}");
            row = Require<StackPanel>(view, $"task-row-actions-{task.Id}");
            Require<TextBox>(view, "workspace-search").Focus();
            await Idle();
            Check(row.Opacity == (card.IsMouseOver ? 1 : 0) && row.IsHitTestVisible == card.IsMouseOver,
                "point-at-row mode hides actions when pointer and keyboard focus are away");
            var more = Require<Button>(view, $"task-done-{task.Id}");
            Check(more.Focusable && more.IsTabStop && more.Visibility == Visibility.Visible,
                "hidden action icons retain their keyboard tab stops");
            more.Focus();
            await Idle();
            Check(card.IsKeyboardFocusWithin && row.Opacity == 1 && row.IsHitTestVisible,
                "keyboard focus reveals the task icons");
            capture(main, "r6-fluent-colourful-icons");
            view.ShowTaskLists();
            Require<TextBox>(view, "workspace-search").Text = "R6 Icon actions";
            await Idle();
            var listIcons = Require<StackPanel>(view, $"task-list-icons-{list.Id}");
            var listShare = Require<Button>(view, $"list-share-{list.Id}");
            var listCard = Ancestors(listIcons).OfType<Border>().First();
            Require<TextBox>(view, "workspace-search").Focus();
            await Idle();
            Check(listIcons.Opacity == (listCard.IsMouseOver ? 1 : 0), "point-at-row mode also applies to list cards");
            listShare.Focus();
            await Idle();
            Check(listIcons.Opacity == 1 && listIcons.IsHitTestVisible && listShare.IsTabStop,
                "keyboard focus reveals the list-card icons");

            foreach (var design in new[] { Designs.Board, Designs.Command, Designs.Hub })
            {
                ItemsView.CommandView = ItemsView.AllView;
                main.ChooseDesign(design);
                main.Go(main.TasksTab);
                await Idle();
                view = (ItemsView)main.Page.Content;
                view.OpenTaskList(list.Id);
                await Idle();
                more = Require<Button>(view, $"task-menu-{task.Id}");
                Check(more.Opacity == 1 && Ancestors(Require<Button>(view, $"edit-task-{task.Id}")).OfType<FrameworkElement>().Any(e => e.ContextMenu != null),
                    design + " keeps its visible actions and right-click task menu");
                Check(ItemsView.ItemMenu(task).Tag as string != "round6-icon-panel"
                    && ItemsView.ListMenu(list, list.Id).Tag as string != "round6-icon-panel",
                    design + " keeps its existing text menus");
                main.Go(main.SettingsTab);
                await Idle();
                Check(Find<FrameworkElement>(main, "settings-action-icons") == null, design + " Appearance remains unchanged");
            }
        }
        finally
        {
            if (WorkspaceUi.ActiveMenu is { } menu) menu.IsOpen = false;
            DoneFlow.CancelAll();
            state.UpdateSettings(s => s with { ActionIcons = oldIcons, Phone = oldPhone });
            ItemsView.ResetSortAndFilter();
            main.ChooseDesign(Designs.Fluent);
            main.Go(main.TasksTab);
            await Idle();
        }
    }

    private static async Task<bool> Until(Func<bool> condition, int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (condition()) return true;
            await Idle();
        }
        return condition();
    }

    /// <summary>Opens a tab of the Settings page by choosing its button, as a click does (2.39).</summary>
    private static async Task OpenSettingsTab(MainWindow main, string code)
    {
        Require<RadioButton>(main, "settings-tab-" + code.ToLowerInvariant()).IsChecked = true;
        await Idle();
    }

    /// <summary>
    /// 2.39 (option A): Settings in tabs on top — five in design A, seven in B, C and D, which keep the Bin and About
    /// inside Settings. Only the open tab's sections show, the title and tabs stay while the tab scrolls, and Settings
    /// opens on the tab used last.
    /// </summary>
    private static async Task SettingsInTabs(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        var state = AppState.Current;
        string oldTab = state.Settings.SettingsTab;
        bool Shown(string id) => Find<FrameworkElement>(main, id) is { IsVisible: true };
        SettingsView Page() => (SettingsView)main.Page.Content;
        string[] Labels() => Require<WrapPanel>(main, "settings-tabs").Children.OfType<RadioButton>().Select(b => (string)b.Content).ToArray();
        int OpenPanels() => Descendants(Page()).OfType<StackPanel>().Count(x => AutomationProperties.GetAutomationId(x).StartsWith("settings-panel-") && x.IsVisible);
        bool Open(string code) => Page().CurrentTab == code && OpenPanels() == 1 && Shown("settings-panel-" + code.ToLowerInvariant())
            && Require<RadioButton>(main, "settings-tab-" + code.ToLowerInvariant()).IsChecked == true;
        try
        {
            foreach (var design in Designs.All)
            {
                bool own = Designs.OwnPages(design.Code);
                string p = "Tabs " + design.Letter + ": ";
                ItemsView.CommandView = ItemsView.AllView;
                main.ChooseDesign(design.Code);
                main.Go(main.SettingsTab);
                await Idle();
                // Design A has Typing before Account & sync since the check before adding (approved 19 Dec 2026).
                check(Labels().SequenceEqual(SettingsTabs.For(design.Code).Select(t => t.Label)) && Labels().Length == (own ? 6 : 7)
                        && Labels().Where(l => l != "Typing").Take(5).SequenceEqual(new[] { "General", "Appearance", "Tasks & lists", "Alerts", "Account & sync" })
                        && Labels().Contains("Typing") == own,
                    p + (own ? "Settings has six tabs: General, Appearance, Tasks & lists, Alerts, Typing, Account & sync"
                             : "Settings has the five tabs and then Bin and About & updates"));
                var tabs = Require<WrapPanel>(main, "settings-tabs");
                check(tabs.IsVisible && !Ancestors(tabs).TakeWhile(x => !ReferenceEquals(x, Page())).OfType<ScrollViewer>().Any()
                        && Ancestors(Require<StackPanel>(main, "settings-panel-general")).TakeWhile(x => !ReferenceEquals(x, Page())).OfType<ScrollViewer>().Any(),
                    p + "the title and the tabs stay in place; only the open tab scrolls");

                await OpenSettingsTab(main, SettingsTabs.General);
                check(Open(SettingsTabs.General) && Shown("settings-phone") && !Shown("settings-task-share") && !Shown("settings-popup-layout") && !Shown("settings-profiles"),
                    p + "General shows General and Follows your phone, and nothing of the other tabs");
                await OpenSettingsTab(main, SettingsTabs.Appearance);
                check(Open(SettingsTabs.Appearance) && Shown("settings-action-icons") == own && !Shown("settings-phone"), p + "Appearance shows the designs only");
                await OpenSettingsTab(main, SettingsTabs.Tasks);
                check(Open(SettingsTabs.Tasks) && Shown("settings-task-share") && Shown("settings-task-share-status") && !Shown("settings-phone"),
                    p + "Tasks & lists shows Sharing a list");
                await OpenSettingsTab(main, SettingsTabs.Alerts);
                check(Open(SettingsTabs.Alerts) && Shown("settings-popup-layout") && Shown("settings-startup-popups") && !Shown("settings-task-share"),
                    p + "Alerts shows Reminder popups");
                await OpenSettingsTab(main, SettingsTabs.Account);
                check(Open(SettingsTabs.Account) && Shown("settings-profiles") && !Shown("settings-popup-layout"), p + "Account & sync shows the account, Profiles and Backup");
                if (own)
                {
                    check(Find<RadioButton>(main, "settings-tab-bin") == null && Find<RadioButton>(main, "settings-tab-about") == null
                            && !Shown("bin-actions") && !Shown("updates-check"),
                        p + "there is no Bin or About tab: both are pages in the menu");
                    capture(main, "settings-tabs-a");
                }
                else
                {
                    await OpenSettingsTab(main, SettingsTabs.Bin);
                    check(Open(SettingsTabs.Bin) && Shown("bin-actions") && !Shown("updates-check") && !Shown("settings-profiles"), p + "Bin shows the Bin only");
                    await OpenSettingsTab(main, SettingsTabs.About);
                    check(Open(SettingsTabs.About) && Shown("updates-check") && !Shown("bin-actions"), p + "About & updates shows the update controls and About");
                    if (design.Code == Designs.Board) capture(main, "settings-tabs-b");
                }
            }

            // Settings opens on the tab used last.
            main.ChooseDesign(Designs.Fluent);
            main.Go(main.SettingsTab);
            await Idle();
            await OpenSettingsTab(main, SettingsTabs.Alerts);
            check(state.Settings.SettingsTab == SettingsTabs.Alerts, "Tabs: the open tab is saved on this PC");
            main.Go(main.TasksTab);
            await Idle();
            main.Go(main.SettingsTab);
            await Idle();
            check(Open(SettingsTabs.Alerts) && Shown("settings-popup-layout"), "Tabs: Settings opens on the tab used last");
            main.ChooseDesign(Designs.Board);
            main.Go(main.SettingsTab);
            await Idle();
            check(Open(SettingsTabs.Alerts), "Tabs: the tab used last is kept when the design changes");
            await OpenSettingsTab(main, SettingsTabs.Bin);
            main.ChooseDesign(Designs.Fluent);
            main.Go(main.SettingsTab);
            await Idle();
            check(Open(SettingsTabs.General) && Shown("settings-phone") && state.Settings.SettingsTab == SettingsTabs.Bin,
                "Tabs: a tab design A does not have opens General there");

            // Manage profiles lands on Account & sync.
            main.OpenProfileSettings();
            await Idle();
            check(Open(SettingsTabs.Account) && Shown("settings-profiles"), "Tabs: Manage profiles opens the Account & sync tab at Profiles");
        }
        finally
        {
            state.UpdateSettingsQuiet(s => s with { SettingsTab = oldTab });
            ItemsView.CommandView = ItemsView.AllView;
            main.ChooseDesign(Designs.Fluent);
            main.Go(main.TasksTab);
            await Idle();
        }
    }

    /// <summary>Goes to Settings and opens one of its tabs (2.39), whatever page was open.</summary>
    private static async Task OpenSettings(MainWindow main, string tab)
    {
        main.Go(main.SettingsTab);
        await Idle();
        await OpenSettingsTab(main, tab);
    }

    /// <summary>
    /// Round 3, step 6 (approved 12 Dec 2026), on the tabs of 2.39: a search in Settings (related words, AND / OR /
    /// NOT), the buttons side, the text size for the whole app, text styles for each part, the default sorts, and the
    /// two switches Coloured text and Show the day a task was added. Design A; B, C and D keep their Settings.
    /// </summary>
    private static async Task SettingsSearchAndText(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        var state = AppState.Current;
        var before = state.Settings;
        bool Shown(string id) => Find<FrameworkElement>(main, id) is { IsVisible: true };
        void Toggle(CheckBox box, bool on) { box.IsChecked = on; box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        Task OpenTab(string code) => OpenSettingsTab(main, code);
        async Task Search(string words)
        {
            Require<TextBox>(main, "settings-search").Text = words;
            await Idle();
        }
        async Task Pick(string boxId, Func<ComboBoxItem, bool> which)
        {
            var box = Require<ComboBox>(main, boxId);
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().First(which);
            await Idle(); await Idle();
        }
        long now = state.Now;
        var list = new TaskList { Id = Ids.Next(), Name = "S6 Styles", CreatedAt = now, UpdatedAt = now, Color = "#C2410C" };
        state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = TaskLists.Merge(s.TaskLists, new[] { list }) }));
        var task = state.NewItem(Tab.TASKS, "S6 style task") with { ListId = list.Id, Group = list.Name };
        state.Upsert(task);
        TextBlock NameOf(DependencyObject root) =>
            Descendants(Require<Button>(root, $"edit-task-{task.Id}")).OfType<TextBlock>().First(t => t.Text == task.Title);
        async Task<ItemsView> OpenList()
        {
            main.Go(main.TasksTab);
            await Idle();
            var page = (ItemsView)main.Page.Content;
            page.OpenTaskList(list.Id);
            await Idle();
            return page;
        }
        try
        {
            foreach (var design in Designs.All.Where(d => !Designs.TextStyles(d.Code)))
            {
                string q = "S6 " + design.Letter + ": ";
                state.UpdateSettingsQuiet(s => s with
                {
                    ButtonsSide = ButtonSides.Right, TextScale = 150,
                    TextStyles = TextStyleRules.With(null, TextStyleRules.TaskName, new TextStyle { Size = 20 }),
                });
                main.ChooseDesign(design.Code);
                await OpenSettings(main, SettingsTabs.Appearance);
                bool plainLook = Shown("settings-tabs") && !Shown("settings-search") && !Shown("settings-buttons-side") && !Shown("settings-coloured-text")
                    && !Shown("text-styles-table");
                await OpenTab(SettingsTabs.Tasks);
                check(plainLook && Shown("settings-task-share") && !Shown("settings-pending-list") && !Shown("settings-default-list-sort-box"),
                    q + "Settings keeps its tabs of 2.39, without the search, buttons side, text styles or default sorts");
                check(!WorkspaceUi.ButtonsRight && !TextLook.Active && TextLook.Size(15, TextStyleRules.TaskName) == 15 && main.FontSize == 14,
                    q + "the buttons side and the text styles of design A do not reach this design");
                state.UpdateSettingsQuiet(s => s with { ButtonsSide = before.ButtonsSide, TextScale = before.TextScale, TextStyles = new() });
            }

            const string p = "S6 A: ";
            ItemsView.ResetSortAndFilter();
            main.ChooseDesign(Designs.Fluent);
            await OpenSettings(main, SettingsTabs.General);

            // ── tabs ──
            var searchBox = Require<TextBox>(main, "settings-search");
            var tabRow = Require<WrapPanel>(main, "settings-tabs");
            check(Shown("settings-search") && Shown("settings-search-help") && Shown("settings-tabs")
                && searchBox.TranslatePoint(new Point(0, 0), main).Y < tabRow.TranslatePoint(new Point(0, 0), main).Y
                && !Ancestors(searchBox).TakeWhile(x => !ReferenceEquals(x, main.Page.Content)).OfType<ScrollViewer>().Any(),
                p + "the search sits above the tabs and stays in place with them");
            check(Shown("settings-close-to-tray") && Shown("settings-phone") && !Shown("settings-design") && !Shown("bin-actions"),
                p + "General holds the tray switch and Follows your phone");
            await OpenTab(SettingsTabs.Appearance);
            check(Shown("settings-design") && Shown("settings-buttons-side") && Shown("settings-action-icons") && Shown("settings-coloured-text")
                && Shown("settings-text-scale") && Shown("text-styles-table") && !Shown("settings-phone"),
                p + "Appearance holds Design, Buttons side, Action icons, Coloured text and Text");
            check(TextStyleRules.Parts.All(part => Shown($"text-style-{part.Code.ToLowerInvariant()}-font") && Shown($"text-style-{part.Code.ToLowerInvariant()}-size")
                    && Shown($"text-style-{part.Code.ToLowerInvariant()}-colour") && Shown($"text-style-{part.Code.ToLowerInvariant()}-bold")
                    && Require<TextBlock>(main, $"text-style-{part.Code.ToLowerInvariant()}-preview").Text == part.Sample),
                p + "Text styles has font, size, colour, bold and a preview for all ten parts");
            check(Require<RadioButton>(main, "settings-buttons-side-left").IsChecked == true && !Require<Button>(main, "text-styles-reset").IsEnabled,
                p + "a new PC starts with buttons on the left and all text at default");
            // The smallest window cannot hold the table's six columns: it must scroll sideways instead of cutting them off.
            var sideways = Require<ScrollViewer>(main, "text-styles-scroll");
            var (stateWas, widthWas) = (main.WindowState, main.Width);
            main.WindowState = WindowState.Normal;
            main.Width = main.MinWidth;
            await Idle(); await Idle();
            check(sideways.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && sideways.ExtentWidth >= 880
                && sideways.ViewportWidth < sideways.ExtentWidth && sideways.ScrollableWidth > 0,
                p + $"in the smallest window ({main.ActualWidth:0} px) the Text styles table scrolls sideways, so every column can be reached");
            main.Width = widthWas;
            main.WindowState = stateWas;
            await Idle();
            capture(main, "s6-a-settings-appearance");
            await OpenTab(SettingsTabs.Tasks);
            check(Shown("settings-pending-list") && Shown("settings-show-added") && Shown("settings-default-list-sort-box")
                && Shown("settings-default-task-sort-box") && Shown("settings-task-share-status") && !Shown("settings-design")
                && Shown("settings-add-to-pending") && Shown("settings-pending-done-box"),
                p + "Tasks & lists holds Un-grouped, the two Today's Pending choices, the added day, the default sorts and Sharing a list");
            await OpenTab(SettingsTabs.Alerts);
            check(Shown("settings-popup-layout") && Shown("settings-startup-popups-on") && !Shown("settings-task-share"), p + "Alerts holds the reminder popups");
            await OpenTab(SettingsTabs.Account);
            check(Shown("settings-account") && Shown("settings-profiles") && Shown("settings-backup") && !Shown("settings-popup-layout"),
                p + "Account & sync holds the account, Profiles and Backup");

            // ── search: a related word, AND, OR, NOT ──
            await Search("theme");
            check(!Shown("settings-tabs") && Shown("settings-result-design") && Descendants(main).OfType<Button>().Count(b =>
                    AutomationProperties.GetAutomationId(b).StartsWith("settings-result-", StringComparison.Ordinal)) == 1
                && Require<TextBlock>(main, "settings-search-count").Text == "1 setting for “theme”"
                && Descendants(Require<Border>(main, "settings-result-why-design")).OfType<TextBlock>().Any(t => t.Text == "Related word: theme"),
                p + "the search finds Design by the related word “theme” and says why");
            capture(main, "s6-a-settings-search");
            Click(Require<Button>(main, "settings-result-design"));
            await Idle();
            check(Require<TextBox>(main, "settings-search").Text.Length == 0 && Shown("settings-tabs")
                && Require<RadioButton>(main, "settings-tab-appearance").IsChecked == true && Shown("settings-design")
                && Equals(Require<TextBlock>(main, "settings-design").Background, Ui.Res("AccentSoftBrush")),
                p + "a result opens its tab, with the setting in view and marked");
            await Search("font AND size");
            check(Shown("settings-result-textstyles") && Shown("settings-result-scale") && !Shown("settings-result-design"), p + "AND needs both words");
            await Search("ring or trash");
            check(Shown("settings-result-phone") && Shown("settings-result-bin"), p + "OR takes either word");
            await Search("popup");
            bool both = Shown("settings-result-popup") && Shown("settings-result-popstart");
            await Search("popup NOT startup");
            check(both && Shown("settings-result-popup") && !Shown("settings-result-popstart"), p + "NOT takes results away");
            await Search("zz-no-such-setting");
            check(Shown("settings-search-empty") && !Shown("settings-search-results"), p + "no result says so");
            Click(Require<Button>(main, "settings-search-clear"));
            await Idle();
            check(Shown("settings-tabs") && !Shown("settings-search-count") && !Require<Button>(main, "settings-search-clear").IsVisible,
                p + "Clear returns to the tabs");
            await Search("trash");
            Click(Require<Button>(main, "settings-result-bin"));
            await Idle();
            check(ReferenceEquals(main.SelectedTab, main.BinTab) && Shown("bin-actions"), p + "the Bin is found by “trash” and opens as its own page");
            await OpenSettings(main, SettingsTabs.General);
            await Search("downgrade");
            Click(Require<Button>(main, "settings-result-about"));
            await Idle();
            check(ReferenceEquals(main.SelectedTab, main.AboutTab), p + "About is found by “downgrade” and opens as its own page");

            // ── buttons side ──
            var view = await OpenList();
            var bar = Require<WrapPanel>(view, "workspace-actions");
            var card = Require<Border>(view, $"task-card-{task.Id}");
            var actions = Require<StackPanel>(view, $"task-row-actions-{task.Id}");
            check(bar.HorizontalAlignment == HorizontalAlignment.Left && SameRow<WrapPanel>(NameOf(view), actions),
                p + "Left: the buttons are on the left and a task's actions sit beside its name");
            // An unfinished draft and the open list must survive the rebuild of every page.
            Require<TextBox>(view, "quick-task-title").Text = "S6 unfinished draft";
            Require<CheckBox>(view, "quick-task-also-pending").IsChecked = !state.Settings.AddToPendingDefault;   // not the Settings default
            var pageBefore = view;
            await OpenSettings(main, SettingsTabs.Appearance);
            Require<RadioButton>(main, "settings-buttons-side-right").IsChecked = true;
            await Idle(); await Idle();
            check(state.Settings.ButtonsSide == ButtonSides.Right && main.Page.Content is SettingsView
                && Require<RadioButton>(main, "settings-tab-appearance").IsChecked == true
                && Require<RadioButton>(main, "settings-buttons-side-right").IsChecked == true,
                p + "Right is saved, and Settings stays on Appearance while every page is rebuilt");
            // Two more changes before going back to Tasks: the place must outlive rebuilds in which Tasks was never opened.
            await Pick("settings-text-scale-box", i => Equals(i.Tag, 115));
            await Pick("settings-text-scale-box", i => Equals(i.Tag, 100));
            main.Go(main.TasksTab);
            await Idle();
            view = (ItemsView)main.Page.Content;
            check(state.Settings.TextScale == 100 && !ReferenceEquals(view, pageBefore) && view.CurrentLocation.ListId == list.Id
                && Require<TextBox>(view, "quick-task-title").Text == "S6 unfinished draft",
                p + "the rebuilt Tasks page is still inside the same list, with the unfinished draft");
            check(Require<CheckBox>(view, "quick-task-also-pending").IsChecked == !state.Settings.AddToPendingDefault,
                p + "the rebuilt page keeps the draft's Also add to Today's Pending choice");
            Require<CheckBox>(view, "quick-task-also-pending").IsChecked = state.Settings.AddToPendingDefault;
            Require<TextBox>(view, "quick-task-title").Text = "";
            Click(Require<Button>(view, "task-back"));
            await Idle();
            check(view.CurrentLocation.IsOverview, p + "Back on the rebuilt page returns to the lists it came from");
            view = await OpenList();
            bar = Require<WrapPanel>(view, "workspace-actions");
            card = Require<Border>(view, $"task-card-{task.Id}");
            actions = Require<StackPanel>(view, $"task-row-actions-{task.Id}");
            double rightEdge = actions.TranslatePoint(new Point(actions.ActualWidth, 0), card).X;
            check(bar.HorizontalAlignment == HorizontalAlignment.Right && !SameRow<WrapPanel>(NameOf(view), actions) && rightEdge > card.ActualWidth - 40
                && Require<StackPanel>(view, "current-list-icons").IsVisible,
                p + "Right: the buttons and a task's actions line up at the right edge");
            view.ShowTaskLists();
            await Idle();
            var listCard = Require<StackPanel>(view, $"task-list-icons-{list.Id}");
            var listName = Require<Button>(view, $"edit-task-list-{list.Id}");
            check(!SameRow<WrapPanel>(listName, listCard), p + "Right: a list's icons leave the name and go to the right edge of its card");
            capture(main, "s6-a-buttons-right");
            await OpenSettings(main, SettingsTabs.Appearance);
            Require<RadioButton>(main, "settings-buttons-side-left").IsChecked = true;
            await Idle(); await Idle();
            view = await OpenList();
            check(state.Settings.ButtonsSide == ButtonSides.Left && Require<WrapPanel>(view, "workspace-actions").HorizontalAlignment == HorizontalAlignment.Left
                && SameRow<WrapPanel>(NameOf(view), Require<StackPanel>(view, $"task-row-actions-{task.Id}")), p + "Left again puts everything back");

            // ── text styles and the size for the whole app ──
            double drawn = NameOf(view).FontSize, detail = Require<TextBlock>(view, $"task-added-{task.Id}").FontSize;
            var designFont = ((FontFamily)Application.Current.Resources["AppFont"]).Source;
            await OpenSettings(main, SettingsTabs.Appearance);
            await Pick("text-style-task-size", i => Equals(i.Tag, 20));
            await Pick("text-style-task-colour", i => Equals(i.Tag, "RED"));
            check(state.Settings.TextStyles.TryGetValue(TextStyleRules.TaskName, out var chosen) && chosen is { Size: 20, Colour: "RED" }
                && Require<TextBlock>(main, "text-style-task-preview").FontSize == 20 && Require<Button>(main, "text-styles-reset").IsEnabled
                && Require<TextBlock>(main, "text-styles-summary").Text.Contains("1 changed"),
                p + "a size and a colour for Task names are saved and shown in the preview");
            view = await OpenList();
            check(NameOf(view).FontSize == 20 && NameOf(view).Foreground is SolidColorBrush { Color: var red } && red == (Color)ColorConverter.ConvertFromString("#B42318")
                && Require<TextBlock>(view, $"task-added-{task.Id}").FontSize == detail, p + "the task's name is drawn 20 px and red; other text is unchanged");
            await OpenSettings(main, SettingsTabs.Appearance);
            await Pick("settings-text-scale-box", i => Equals(i.Tag, 150));
            view = await OpenList();
            check(state.Settings.TextScale == 150 && NameOf(view).FontSize == 30 && Math.Abs(Require<TextBlock>(view, $"task-added-{task.Id}").FontSize - detail * 1.5) < 0.01
                && Math.Abs(main.FontSize - 21) < 0.01, p + "150% for the whole app scales the styled name and all other text");
            capture(main, "s6-a-text-styles");
            await OpenSettings(main, SettingsTabs.Appearance);
            var fonts = Require<ComboBox>(main, "text-style-base-font");
            string wanted = fonts.Items.OfType<string>().FirstOrDefault(f => f == "Georgia") ?? fonts.Items.OfType<string>().Skip(1).First();
            fonts.SelectedItem = wanted;
            await Idle(); await Idle();
            check(state.Settings.TextStyles[TextStyleRules.Base].Font == wanted
                && ((FontFamily)Application.Current.Resources["AppFont"]).Source.StartsWith(wanted, StringComparison.Ordinal),
                p + "a font for Everything replaces the design's font");
            await Pick("text-style-title-colour", i => Equals(i.Tag, TextStyleRules.ListColour));
            view = await OpenList();
            check(Descendants(view).OfType<TextBlock>().Any(t => t.Text == list.Name && t.Foreground is SolidColorBrush { Color: var c } && c == (Color)ColorConverter.ConvertFromString("#C2410C")),
                p + "“The list's colour” for Page titles draws the open list's name in its colour");
            await OpenSettings(main, SettingsTabs.Appearance);
            Click(Require<Button>(main, "text-styles-reset"));
            await Idle(); await Idle();
            view = await OpenList();
            check(state.Settings.TextStyles.Count == 0 && state.Settings.TextScale == 100 && NameOf(view).FontSize == drawn && main.FontSize == 14
                && ((FontFamily)Application.Current.Resources["AppFont"]).Source == designFont,
                p + "Reset all text to default restores the design's own look");

            // ── text built later inside a reminder popup keeps the popup's style ──
            state.UpdateSettingsQuiet(s => s with { TextStyles = TextStyleRules.With(null, TextStyleRules.Alert, new TextStyle { Size = 24, Colour = "TEAL" }) });
            var probe = new Window { Width = 220, Height = 120, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.ToolWindow };
            Theme.Dress(probe, ground: false, part: TextStyleRules.Alert);
            var first = Ui.Text("built with the window", 12);
            await Idle();
            var later = Ui.Text("built later", 12);          // the window's first turn is over, as after a button in the popup
            var onPage = Ui.Text("on a page", 12);
            probe.Content = Ui.Stack(first, later);
            probe.Show();
            await Idle();
            bool Teal(TextBlock t) => t.Foreground is SolidColorBrush { Color: var k } && k == (Color)ColorConverter.ConvertFromString("#0F766E");
            check(Math.Abs(first.FontSize - 18) < 0.01 && Math.Abs(later.FontSize - 18) < 0.01 && Teal(first) && Teal(later)
                && onPage.FontSize == 12 && !Teal(onPage) && Math.Abs(Ui.Text("page again", 12).FontSize - 12) < 0.01,
                p + "text added to a reminder popup after it opened takes the popup's size and colour; page text does not");
            probe.Close();
            state.UpdateSettingsQuiet(s => s with { TextStyles = new() });

            // ── coloured text and the day added ──
            check(ItemsView.ListBrush(list) != null && Shown($"task-added-{task.Id}"), p + "by default list names are coloured and the added day is shown");
            await OpenSettings(main, SettingsTabs.Appearance);
            Toggle(Require<CheckBox>(main, "settings-coloured-text"), false);
            await Idle(); await Idle();
            await OpenSettings(main, SettingsTabs.Tasks);
            Toggle(Require<CheckBox>(main, "settings-show-added"), false);
            await Idle();
            view = await OpenList();
            check(!state.Settings.ColouredText && !state.Settings.ShowAddedDay && ItemsView.ListBrush(list) == null && !Shown($"task-added-{task.Id}"),
                p + "Coloured text off draws list names plain; Show the day a task was added off hides it");
            state.UpdateSettingsQuiet(s => s with { ColouredText = true, ShowAddedDay = true });

            // ── default sorts ──
            await OpenSettings(main, SettingsTabs.Tasks);
            await Pick("settings-default-list-sort-box", i => Equals(i.Tag, TaskFind.ListProgress));
            await Pick("settings-default-task-sort-box", i => Equals(i.Tag, TaskFind.TaskName));
            main.Go(main.TasksTab);
            await Idle();
            view = (ItemsView)main.Page.Content;
            view.ShowTaskLists();
            await Idle();
            bool listsStart = Require<Button>(view, "workspace-sort").Content.ToString()!.Contains("Progress");
            view.OpenTaskList(list.Id);
            await Idle();
            check(state.Settings.DefaultListSort == TaskFind.ListProgress && state.Settings.DefaultTaskSort == TaskFind.TaskName && listsStart
                && Require<Button>(view, "workspace-sort").Content.ToString()!.Contains("Name"), p + "the Tasks page starts with the default sorts from Settings");
        }
        finally
        {
            state.UpdateSettingsQuiet(s => s with
            {
                ButtonsSide = before.ButtonsSide, ColouredText = before.ColouredText, ShowAddedDay = before.ShowAddedDay, TextScale = before.TextScale,
                TextStyles = before.TextStyles, DefaultListSort = before.DefaultListSort, DefaultTaskSort = before.DefaultTaskSort,
                SettingsTab = before.SettingsTab,
            });
            state.DeleteTaskList(list.Id);
            state.DeleteTaskListForever(list.Id);
            ItemsView.ResetSortAndFilter();
            ItemsView.CommandView = ItemsView.AllView;
            main.ChooseDesign(Designs.Fluent);
            main.Go(main.TasksTab);
            await Idle();
        }
    }

    private static async Task CardLayouts(MainWindow main, Action<bool, string> check, Action<Window, string> capture)
    {
        static bool AlignedRows(Border card, string dataId, string actionsId)
        {
            var data = Require<StackPanel>(card, dataId);
            var actions = Require<StackPanel>(card, actionsId);
            var top = data.TranslatePoint(new Point(), card);
            var below = actions.TranslatePoint(new Point(), card);
            return data.Orientation == Orientation.Horizontal && actions.Orientation == Orientation.Horizontal
                && Math.Abs(top.X - below.X) <= 1 && Math.Abs(top.X - card.Padding.Left - card.BorderThickness.Left) <= 2
                && below.Y >= top.Y + data.ActualHeight - 1 && actions.IsVisible && actions.Opacity == 1;
        }

        static void Select(CheckBox box)
        {
            box.IsChecked = true;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        var state = AppState.Current;
        var snapshot = state.TakeSnapshot();
        long now = state.Now;
        var project = new TaskList { Id = Ids.Next(), Name = "Card layout project", Pinned = true, CreatedAt = now, UpdatedAt = now };
        var child = new TaskList { Id = Ids.Next(), Name = "Inside project", ParentId = project.Id, CreatedAt = now, UpdatedAt = now };
        try
        {
            ItemsView.CommandView = ItemsView.AllView;
            ItemsView.ResetSortAndFilter();
            main.ChooseDesign(Designs.Fluent);
            state.UpdateSettings(s => TaskLists.Mirror(s with { TaskLists = s.TaskLists.Append(project).Append(child).ToList() }));
            long pending = ItemsView.PendingListId();
            var task = state.NewItem(Tab.TASKS, "Check card layouts") with
            {
                ListId = project.Id, Group = project.Name, InPending = true, DueAt = now + 86400000,
                Notes = "Keep the original task and date when opening a reference.", AlertType = "OFF",
            };
            var done = state.NewItem(Tab.TASKS, "Completed sample") with
            { ListId = project.Id, Group = project.Name, Done = true, DoneAt = now, AlertType = "OFF" };
            state.Upsert(task);
            state.Upsert(done);
            foreach (string code in new[] { TaskCardLayouts.Split, TaskCardLayouts.Gallery, TaskCardLayouts.Compact, TaskCardLayouts.Board })
            {
                await OpenSettings(main, SettingsTabs.Tasks);
                Require<RadioButton>(main, "settings-task-card-layout-" + code).IsChecked = true;
                check(state.Settings.TaskCardLayout == code, $"Deck {code}: Settings selects the layout");
                var colourful = Require<CheckBox>(main, "settings-split-gallery");
                check(colourful.IsEnabled == (code == TaskCardLayouts.Split), $"Deck {code}: tile option applies to Split only");
                if (code == TaskCardLayouts.Split)
                {
                    colourful.IsChecked = true;
                    colourful.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    check(state.Settings.SplitGalleryCards, "Split view accepts Gallery list cards");
                }
                main.Go(main.TasksTab);
                await Idle();
                var view = (ItemsView)main.Page.Content;
                Require<TextBox>(view, "workspace-search").Clear();
                view.ShowTaskLists();
                await Idle();
                check(Require<FrameworkElement>(view, "task-deck-" + code).IsVisible, $"Deck {code}: overview rendered");
                var listCard = Require<Border>(view, $"deck-list-{project.Id}");
                check(AlignedRows(listCard, $"deck-list-data-{project.Id}", $"deck-list-actions-{project.Id}"),
                    $"Deck {code}: list details and visible actions occupy separate left-aligned rows");
                if (code == TaskCardLayouts.Board)
                {
                    check(Find<Border>(view, $"deck-lane-{project.Id}") != null && Find<Button>(view, $"deck-add-{project.Id}") != null,
                        "Board: list column and scoped add action");
                    capture(main, "deck-board");
                }
                Click(Require<Button>(view, $"open-task-list-{project.Id}"));
                await Idle();
                check(view.CurrentLocation.ListId == project.Id && Find<Border>(view, $"task-card-{task.Id}") != null &&
                    Find<Button>(view, $"edit-task-{task.Id}") != null, $"Deck {code}: real list and task editor action");
                var card = Require<Border>(view, $"task-card-{task.Id}");
                var actions = Require<StackPanel>(card, $"task-row-actions-{task.Id}");
                check(AlignedRows(card, $"task-data-{task.Id}", $"task-row-actions-{task.Id}")
                    && Require<Button>(actions, $"task-done-{task.Id}").IsEnabled
                    && Require<Button>(actions, $"task-pencil-{task.Id}").IsEnabled
                    && Find<CheckBox>(card, $"complete-task-{task.Id}") == null,
                    $"Deck {code}: task details sit above always-visible Done and Edit actions");
                var before = state.Item(task.Id);
                var beforeDone = state.Item(done.Id);
                Select(Require<CheckBox>(card, $"select-task-{task.Id}"));
                await Idle();
                check(Require<TextBlock>(view, "deck-selected-count").Text == "1 selected"
                    && state.Item(task.Id) == before && !DoneFlow.IsBusy(DoneFlow.Key(task)),
                    $"Deck {code}: checking a task selects it without starting completion or changing its data");
                if (code != TaskCardLayouts.Board)
                {
                    var fold = Require<Expander>(view, $"deck-done-{project.Id}");
                    fold.IsExpanded = true;
                    await Idle();
                    check(Find<Border>(view, $"task-card-{done.Id}") != null, $"Deck {code}: expanding Completed reveals the task");
                    Select(Require<CheckBox>(view, $"select-task-{done.Id}"));
                    await Idle();
                    check(Require<TextBlock>(view, "deck-selected-count").Text == "2 selected"
                        && Require<CheckBox>(view, "deck-select-all").IsChecked == true
                        && AutomationProperties.GetName(Require<Button>(view, "deck-bulk-done")) == "Done (1)"
                        && AutomationProperties.GetName(Require<Button>(view, "deck-bulk-reopen")) == "Reopen (1)"
                        && state.Item(done.Id) == beforeDone && !DoneFlow.IsBusy(DoneFlow.Key(done)),
                        $"Deck {code}: a mixed selection offers Done and Reopen for one eligible task each");
                    capture(main, "deck-" + code);
                    Require<Expander>(view, $"deck-done-{project.Id}").IsExpanded = false;
                    await Idle();
                    check(Require<TextBlock>(view, "deck-selected-count").Text == "1 selected"
                        && Require<CheckBox>(view, $"select-task-{task.Id}").IsChecked == true,
                        $"Deck {code}: collapsing Completed drops its hidden selection");
                }
                Click(Require<Button>(view, "deck-bulk-clear"));
                await Idle();
                check(Require<CheckBox>(view, $"select-task-{task.Id}").IsChecked == false
                    && !view.HandleWorkspaceShortcut(Key.A, ModifierKeys.Control, Require<TextBox>(view, "workspace-search"))
                    && view.HandleWorkspaceShortcut(Key.A, ModifierKeys.Control, view),
                    $"Deck {code}: Clear removes selection and Ctrl+A leaves text editing alone");
                await Idle();
                check(Require<TextBlock>(view, "deck-selected-count").Text == "1 selected"
                    && Require<CheckBox>(view, $"select-task-{task.Id}").IsChecked == true
                    && Require<CheckBox>(view, "deck-select-all").IsChecked == true,
                    $"Deck {code}: Ctrl+A selects only visible tasks");
                Click(Require<Button>(view, "deck-bulk-clear"));
                await Idle();
                if (code == TaskCardLayouts.Compact)
                {
                    Click(Require<Button>(view, $"open-task-list-{project.Id}"));
                    await Idle();
                    check(view.CurrentLocation.IsOverview && Find<StackPanel>(view, $"deck-tasks-{project.Id}") == null,
                        "Compact: a second click collapses the list");
                    Click(Require<Button>(view, $"task-list-toggle-{project.Id}"));
                    await Idle();
                    Click(Require<Button>(view, $"open-task-list-{child.Id}"));
                    await Idle();
                    check(view.CurrentLocation.ListId == child.Id && Find<Button>(view, $"deck-add-{child.Id}") != null,
                        "Compact: a nested empty list has its own add action");
                }
                view.OpenTaskList(pending);
                await Idle();
                check(Find<Button>(view, $"task-list-badge-{task.Id}") != null &&
                    state.Item(task.Id)?.DueAt == task.DueAt && state.Item(task.Id)?.ListId == project.Id,
                    $"Deck {code}: a pending reference retains its home and due time");
            }
            await OpenSettings(main, SettingsTabs.Tasks);
            Require<RadioButton>(main, "settings-task-card-layout-classic").IsChecked = true;
            main.Go(main.TasksTab);
            await Idle();
            var original = (ItemsView)main.Page.Content;
            original.ShowTaskLists();
            await Idle();
            check(Find<Button>(original, $"open-task-list-{project.Id}") != null && Find<Border>(original, $"deck-list-{project.Id}") == null,
                "Classic restores the original cards");
        }
        finally
        {
            state.Restore(snapshot);
            ItemsView.ResetSortAndFilter();
            ItemsView.CommandView = ItemsView.AllView;
            main.ChooseDesign(Designs.Fluent);
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static T Require<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == id)
        ?? throw new InvalidOperationException($"R1 control not found: {id}");
    private static T? Find<T>(DependencyObject root, string id) where T : FrameworkElement =>
        Descendants(root).OfType<T>().FirstOrDefault(e => AutomationProperties.GetAutomationId(e) == id);
    /// <summary>True when <paramref name="b"/> lies inside the nearest row panel around <paramref name="a"/> (rows end at the page's scroll area).</summary>
    private static bool SameRow<TPanel>(DependencyObject a, DependencyObject b) where TPanel : Panel
    {
        var row = Ancestors(a).TakeWhile(x => x is not ScrollViewer).OfType<TPanel>().FirstOrDefault();
        return row != null && Ancestors(b).Contains(row);
    }
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject node)
    {
        for (var x = VisualTreeHelper.GetParent(node); x != null; x = VisualTreeHelper.GetParent(x)) yield return x;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static async Task Idle() { await Task.Delay(100); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); }
}
