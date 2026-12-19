using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// 2.45 (round 8, screen 2): the Today's Pending alarm. One card, stacked with the reminder popups: the tasks still
/// pending, each with its own Done, and Dismiss · Open Today's Pending · Stop for today. A ring while the card is
/// already open refreshes that card instead of opening a second one.
/// </summary>
public sealed class PendingAlarmWindow : Window, IStackedAlert
{
    private const int MaxRows = 8;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _heading = Ui.Text("", 16, FontWeights.SemiBold);
    private readonly TextBlock _tag = Ui.Sub("");
    private readonly TextBlock _note = Ui.Sub("");
    private long _slot;
    private readonly bool _sample;

    /// <param name="sample">"Show the alarm" from the page: the card as it rings, for the tasks pending now.</param>
    public PendingAlarmWindow(long slot, double usedBelow, bool sample = false)
    {
        _slot = slot;
        _sample = sample;
        Title = "Today's Pending alarm";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = true;
        ShowActivated = false;
        Theme.Dress(this, ground: false, part: TextStyleRules.Alert);
        System.Windows.Automation.AutomationProperties.SetAutomationId(this, "pending-alarm");

        var body = new StackPanel();
        body.Children.Add(Ui.Columns("*,Auto", Ui.Row(Ui.Glyph(Glyphs.Bell, 16, Ui.Res("AccentBrush")), new Border { Width = 8 }, WorkspaceUi.Identify(_heading, "pending-alarm-title", "Today's Pending alarm")),
            AlertParts.CloseButton(Close)));
        if (AlertParts.Identity() is UIElement id) body.Children.Add(id);
        body.Children.Add(WorkspaceUi.Identify(_tag, "pending-alarm-tag", "Ring time and gap"));
        _rows.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(new ScrollViewer
        {
            Content = _rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(160, SystemParameters.WorkArea.Height - 280),
        });
        _note.TextWrapping = TextWrapping.Wrap;
        _note.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(WorkspaceUi.Identify(_note, "pending-alarm-note", "Next ring"));

        var dismiss = WorkspaceUi.Identify(Ui.Primary("Dismiss", Close, "Close this card. Nothing is marked done; the alarm rings again at the next time."),
            "pending-alarm-dismiss", "Dismiss");
        var open = WorkspaceUi.Identify(Ui.Btn("Open Today's Pending", () => { Try(() => { App.Current.ShowMain(); App.Current.Main.OpenPending(); }); Close(); }),
            "pending-alarm-open", "Open Today's Pending");
        var stop = WorkspaceUi.Identify(Ui.Btn("Stop for today", () =>
        {
            Try(() =>
            {
                var state = AppState.Current;
                state.ChangePendingAlarm(s => PendingAlarm.Stop(s, state.Now));
                App.Current.Main.Snack(PendingAlarm.StoppedMessage(state.Settings.PendingAlarm));
            });
            Close();
        }, "No more rings today, on this PC and on the phone. It starts again tomorrow."), "pending-alarm-stop", "Stop for today");
        body.Children.Add(AlertParts.Actions(AppState.Current.Settings.PopupLayout, new[] { dismiss }, new[] { open, stop }));

        Content = AlertParts.Frame(body);
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } };
        Rebuild();
        Loaded += (_, _) => { PlaceAt(usedBelow); Ring(); };
    }

    /// <summary>The next ring came while the card was still open: the same card shows the tasks as they are now.</summary>
    public void RingAgain(long slot)
    {
        _slot = slot;
        Rebuild();
        App.Reminders?.Restack();
        Ring();
    }

    private void Ring()
    {
        if (App.IsSmokeTest || _sample || !AppState.Current.Settings.PendingAlarm.Sound) return;
        try { SystemSounds.Exclamation.Play(); } catch { }
    }

    private void Rebuild()
    {
        var state = AppState.Current;
        var settings = state.Settings.PendingAlarm;
        var lists = state.Settings.TaskLists;
        // "Show the alarm" lists every task pending now; a real ring lists the tasks the alarm rings for.
        var tasks = _sample
            ? TaskLists.Members(state.Data.Items, ItemsView.PendingListId(), lists, state.Now, state.Settings.PendingDoneLeaves).Where(i => !i.Done).ToList()
            : PendingAlarm.Ringing(state.Data.Items, lists, settings, state.Now, state.Settings.PendingDoneLeaves);
        _heading.Text = PendingAlarm.Title(tasks.Count);
        _tag.Text = PendingAlarm.Tag(settings, _slot);
        _note.Text = PendingAlarm.Note(settings, state.Now);
        _rows.Children.Clear();
        var tree = TaskTree.Of(lists);
        foreach (var each in tasks.Take(MaxRows))
        {
            var task = each;
            long home = TaskLists.HomeIdOf(task, lists) ?? TaskLists.UngroupedId;
            var text = new StackPanel();
            text.Children.Add(Ui.Text(task.Personal ? "Personal item" : task.Title, 13.5, FontWeights.SemiBold));
            text.Children.Add(Ui.Sub(home > 0 ? tree.PathText(home) : TaskLists.UngroupedName));
            var done = WorkspaceUi.Identify(Ui.Btn("✓ Done", () =>
            {
                Try(() => { if (state.Item(task.Id) is Item now && !now.Done) App.Current.Main.Snack(state.Complete(now)); });
                Rebuild();
                App.Reminders?.Restack();
            }, "Mark it done here and in its own list"), $"pending-alarm-done-{task.Id}", "Done " + task.Title);
            done.Margin = new Thickness(8, 0, 0, 0);
            _rows.Children.Add(new Border
            {
                BorderBrush = Ui.Res("BorderBrush"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 7, 0, 7),
                Child = Ui.Columns("*,Auto", text, done),
            });
        }
        if (tasks.Count > MaxRows) _rows.Children.Add(Ui.Sub($"+{tasks.Count - MaxRows} more — Open Today's Pending shows them."));
        if (tasks.Count == 0)
        {
            var quiet = Ui.Text(PendingAlarm.AllDone, 13, color: Ui.Res("AccentInkBrush"));
            quiet.TextWrapping = TextWrapping.Wrap;
            _rows.Children.Add(WorkspaceUi.Identify(quiet, "pending-alarm-all-done", "Everything is done"));
        }
    }

    private static void Try(Action a)
    {
        try { a(); } catch (Exception ex) { Log.Error("Today's Pending alarm action failed", ex); }
    }

    public double StackHeight { get { UpdateLayout(); return (ActualHeight > 0 ? ActualHeight : 260) + 4; } }

    public void PlaceAt(double usedBelow) => AlertParts.Place(this, usedBelow, 260);
}
