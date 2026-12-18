using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>One transient command queue per profile window, never a process-wide cross-account undo stack.</summary>
internal sealed class VoiceWorkspace : IDisposable
{
    private static readonly ConditionalWeakTable<MainWindow, VoiceWorkspace> Windows = new();
    public static VoiceWorkspace For(MainWindow main) => Windows.GetValue(main, m => new VoiceWorkspace(m));
    private readonly MainWindow _main;
    private readonly Popup _popup;
    private readonly Border _frame;
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll;
    private readonly Button _last, _toggle, _all;
    private readonly Dictionary<long, (Border Row, TextBlock Label, Button Undo)> _controls = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _expanded = true, _disposed;
    private string _identity;
    public VoiceHistory History { get; } = new();
    private string Identity => AppPaths.ProfileId + "|" + AppState.Current.Settings.CloudLinkedUid + "|" +
        (App.Cloud?.SignedIn == true ? App.Cloud.Email : "signed-out");

    private VoiceWorkspace(MainWindow main)
    {
        _main = main; _identity = Identity;
        _last = WorkspaceUi.Identify(Ui.Btn("Undo last", () => History.UndoLast()), "voice-undo-last", "Undo last voice command");
        _toggle = WorkspaceUi.Identify(Ui.Btn("Collapse", () => { _expanded = !_expanded; Refresh(); }), "voice-undo-toggle", "Expand or collapse voice Undo");
        _all = WorkspaceUi.Identify(Ui.Btn("Undo all", () => History.UndoAll()), "voice-undo-all", "Undo all voice commands");
        var gear = WorkspaceUi.Identify(Ui.Btn("⚙", () => VoiceSettingsPanels.OpenOptions(main), "Voice popup corner and Undo time"), "voice-undo-options", "Voice Undo options");
        _scroll = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var body = Ui.Stack(Ui.Row(_last, _toggle, _all, gear), _scroll);
        _frame = WorkspaceUi.Identify(new Border { Child = body, Padding = new Thickness(10), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1) }, "voice-undo-popup", "Voice commands and countdowns");
        _frame.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        _frame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        _popup = new Popup { PlacementTarget = main.Page, Placement = PlacementMode.Custom, StaysOpen = true,
            AllowsTransparency = true, Child = _frame, CustomPopupPlacementCallback = Place };
        History.Changed += Refresh;
        History.Failed += ShowFailure;
        _timer.Tick += (_, _) =>
        {
            if (App.Exiting || !main.IsVisible) { Clear(); return; }
            CheckIdentity(); History.Tick();
        };
        main.Page.SizeChanged += OnSize;
        main.IsVisibleChanged += OnVisibility;
        main.Closing += OnClosing;
        main.Closed += OnClosed;
        AppState.Current.DataSetAside += OnDataSetAside;
        VoiceTypingStore.Changed += OnOptions;
        if (App.Cloud != null) App.Cloud.Changed += OnAccount;
    }

    public long? Submit(PreparedVoice plan)
    {
        if (_disposed || !VoiceTypingStore.Current.VoiceEnabled) throw new InvalidOperationException("Voice commands are turned off in Settings → Voice.");
        string identity = Identity;
        var id = History.Stage(plan.Preview, VoiceTypingStore.Current.UndoSeconds, plan.Held, () =>
        {
            if (_disposed || App.Exiting || !_main.IsVisible || identity != Identity)
                throw new InvalidOperationException("The window or account changed. The pending voice command was cancelled.");
            if (_main.OwnedWindows.Cast<Window>().Any(w => w.IsVisible))
                throw new InvalidOperationException("An editor or dialog is open. Finish it, then say the command again.");
            var undo = plan.Run();
            return undo == null ? null : () =>
            {
                if (identity != Identity) throw new InvalidOperationException("Undo cannot cross accounts.");
                undo();
            };
        });
        if (id is long queued && !plan.Held)
            // WPF renders the heard/intended preview before the command runs. No timer is restarted here.
            _main.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => History.Apply(queued)));
        return id;
    }

    public bool Contains(long id) => History.Rows.Any(row => row.Id == id && row.SecondsLeft > 0);

    private void Refresh()
    {
        if (_disposed) return;
        var rows = History.Rows;
        var ids = rows.Select(r => r.Id).ToHashSet();
        foreach (long id in _controls.Keys.Where(id => !ids.Contains(id)).ToArray())
        {
            var removed = _controls[id]; removed.Label.Text = ""; _rows.Children.Remove(removed.Row); _controls.Remove(id);
        }
        foreach (var entry in rows)
        {
            if (!_controls.TryGetValue(entry.Id, out var controls))
            {
                long id = entry.Id;
                var text = Ui.Text(entry.Summary, 12.5);
                var undo = WorkspaceUi.Identify(Ui.Btn("", () => History.Undo(id)), "voice-undo-" + id, "Undo or cancel this voice command");
                undo.Margin = new Thickness(8, 0, 0, 0);
                var row = new Border { Margin = new Thickness(0, 6, 0, 0), Child = Ui.Columns("*,Auto", text, undo) };
                _controls[id] = controls = (row, text, undo); _rows.Children.Add(row);
            }
            controls.Undo.Content = (entry.Held || !entry.Applied ? "Cancel" : "Undo") + $" ({entry.SecondsLeft}s)";
            controls.Undo.IsEnabled = entry.SecondsLeft > 0;
        }
        _last.Content = $"Undo last ({rows.Count})";
        _toggle.Content = _expanded ? "Collapse" : "Expand";
        _scroll.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        _all.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        SizePopup();
        _popup.IsOpen = rows.Count > 0 && _main.IsVisible && _main.Page.ActualWidth >= 160 && _main.Page.ActualHeight >= 72;
        if (rows.Count == 0) _timer.Stop(); else _timer.Start();
    }

    private CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        string corner = VoicePolicy.Corner(VoiceTypingStore.Current.PopupCorner);
        double x = corner.EndsWith("right", StringComparison.Ordinal) ? target.Width - popup.Width - 8 : 8;
        double y = corner.StartsWith("Bottom", StringComparison.Ordinal) ? target.Height - popup.Height - 8 : 8;
        return new[] { new CustomPopupPlacement(new Point(Math.Max(0, x), Math.Max(0, y)), PopupPrimaryAxis.None) };
    }

    private void SizePopup()
    {
        if (_main.Page.ActualWidth < 160 || _main.Page.ActualHeight < 72) return;
        _frame.Width = Math.Min(460, _main.Page.ActualWidth - 16);
        _frame.MaxHeight = Math.Max(48, _main.Page.ActualHeight - 16);
        _scroll.MaxHeight = Math.Max(0, _main.Page.ActualHeight - 86);
        // Changing the offset invalidates WPF's placement without closing the popup or stealing button focus.
        _popup.HorizontalOffset = _popup.HorizontalOffset == 0 ? 0.01 : 0;
    }

    private void OnSize(object sender, SizeChangedEventArgs e) => Refresh();
    private void OnVisibility(object sender, DependencyPropertyChangedEventArgs e) { if (!_main.IsVisible) Clear(); }
    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e) => Clear();
    private void OnClosed(object? sender, EventArgs e) => Dispose();
    private void ShowFailure(string message) => _main.Snack(message);
    private void OnOptions()
    {
        if (!VoiceTypingStore.Current.VoiceEnabled) { VoiceInput.Stop(); History.CancelPending(); }
        Refresh();
    }
    private void OnAccount()
    {
        if (_main.Dispatcher.CheckAccess()) CheckIdentity();
        else _main.Dispatcher.BeginInvoke(new Action(CheckIdentity));
    }
    private void CheckIdentity()
    {
        if (_identity == Identity) return;
        _identity = Identity; Clear(); TypingAssist.ClearTransient();
    }
    private void OnDataSetAside()
    {
        Clear(); TypingAssist.ClearTransient();
        try { VoiceTypingStore.ClearAccountWords(); }
        catch { _main.Snack("The old personal dictionary could not be cleared. Check Settings → Typing before entering another account's words."); }
    }
    public void Clear() { VoiceInput.Stop(); History.Clear(); _timer.Stop(); _popup.IsOpen = false; }

    public void Dispose()
    {
        if (_disposed) return;
        Clear(); _disposed = true;
        History.Changed -= Refresh; History.Failed -= ShowFailure;
        _main.Page.SizeChanged -= OnSize; _main.IsVisibleChanged -= OnVisibility;
        _main.Closing -= OnClosing; _main.Closed -= OnClosed;
        AppState.Current.DataSetAside -= OnDataSetAside; VoiceTypingStore.Changed -= OnOptions;
        if (App.Cloud != null) App.Cloud.Changed -= OnAccount;
        Windows.Remove(_main);
    }
}
