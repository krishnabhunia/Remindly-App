using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>Shared editor chrome. Draft protection is explicitly enabled by task/list editors.</summary>
public abstract class EditorWindow : Window
{
    protected readonly StackPanel Form = new() { Margin = new Thickness(20, 12, 20, 12) };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 8, 14, 14) };
    // Round 3 (design A): every button is here, as Save · Cancel · Delete. In the other designs it is empty
    // except in the editors that keep Cancel on the left edge (AddButtonsCancelLeft).
    private readonly StackPanel _leftButtons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(20, 8, 0, 14) };
    protected readonly TextBlock Warning = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 0, 20, 0), Visibility = Visibility.Collapsed };
    // The check before saving (design A, Tasks): shown above the buttons, with its own buttons in their place.
    private readonly Border _checkHost = new() { Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 4, 20, 14) };
    private readonly Grid _footer = new();
    private TextCheckPanel? _check;
    private bool _guard, _accepted;
    private string? _initialForm;
    internal Func<MessageBoxResult>? UnsavedDecisionForTest { get; set; }
    internal bool HasUnsavedChanges => _guard && _initialForm != null && CaptureForm() != _initialForm;

    protected EditorWindow(string title, double width = 520)
    {
        Title = title; Width = width; SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false; FontSize = 14; Theme.Dress(this);
        Warning.SetResourceReference(TextBlock.ForegroundProperty, "AmberBrush");
        if (Application.Current.MainWindow is { IsVisible: true } owner && owner != this) Owner = owner;
        var root = new DockPanel();
        var head = new Border { Background = Ui.Res("AccentSoftBrush"), Padding = new Thickness(20, 12, 20, 12), Child = Ui.Text(title, 17, FontWeights.SemiBold, Ui.Res("AccentInkBrush")) };
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        var footer = _footer;
        footer.Children.Add(_leftButtons); footer.Children.Add(_buttons);
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        _checkHost.BorderBrush = Ui.Res("BorderBrush");
        DockPanel.SetDock(_checkHost, Dock.Bottom); root.Children.Add(_checkHost);
        DockPanel.SetDock(Warning, Dock.Bottom); root.Children.Add(Warning);
        // While the check is shown its keys win: Enter corrects, Shift+Enter keeps the typed words, Esc goes back.
        PreviewKeyDown += (_, e) => { if (_check != null && _check.HandleKey(e.Key, Keyboard.Modifiers)) e.Handled = true; };
        root.Children.Add(Ui.Scroll(Form)); Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { TrySave(); e.Handled = true; }
        };
        ContentRendered += (_, _) => _initialForm ??= CaptureForm();
        Closing += CheckUnsavedDraft;
    }

    protected void EnableUnsavedGuard() => _guard = true;
    protected void AcceptAndClose() { _accepted = true; Close(); }

    private void CheckUnsavedDraft(object? sender, CancelEventArgs e)
    {
        if (_accepted || !HasUnsavedChanges) return;
        var answer = App.IsSmokeTest && UnsavedDecisionForTest != null ? UnsavedDecisionForTest()
            : MessageBox.Show(this, "Save your changes before closing?\n\nYes: Save changes\nNo: Discard changes\nCancel: Keep editing",
                "Unsaved changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.Cancel || answer == MessageBoxResult.None) { e.Cancel = true; return; }
        if (answer == MessageBoxResult.Yes && !Save()) { e.Cancel = true; return; }
        _accepted = true;
    }

    // Read logical input controls, not rendered templates. Collapsed repeat fields remain part of the draft.
    private string CaptureForm()
    {
        var values = new List<string>();
        void Visit(DependencyObject node)
        {
            switch (node)
            {
                case ComboBox combo: values.Add("combo:" + combo.SelectedIndex + ":" + combo.Text); return;
                case DatePicker date: values.Add("date:" + date.SelectedDate?.ToString("O", CultureInfo.InvariantCulture)); return;
                case TextBox text: values.Add("text:" + text.Text); return;
                case ToggleButton toggle: values.Add("toggle:" + toggle.IsChecked); return;
                case RangeBase range: values.Add("range:" + range.Value.ToString(CultureInfo.InvariantCulture)); return;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Visit(child);
        }
        Visit(Form);
        return JsonSerializer.Serialize(values);
    }

    protected void AddButtons(string saveText = "Save", params Button[] extra)
    {
        var cancel = WorkspaceUi.Identify(Ui.Btn("Cancel", Close), "editor-cancel", "Cancel editing");
        var save = WorkspaceUi.Identify(Ui.Primary(saveText, TrySave, "Save (Ctrl+Enter)"), "editor-save", "Save changes");
        PlaceButtons(save, cancel, extra, cancelOnLeftEdge: false);
    }

    /// <summary>Round 3 (design A): all on the left as Save · Cancel · Delete. Otherwise on the right as extras · Cancel · Save.</summary>
    private void PlaceButtons(Button save, Button cancel, Button[] extra, bool cancelOnLeftEdge)
    {
        save.IsDefault = false;
        bool left = WorkspaceUi.ButtonsLeft;
        // Step 6: Buttons side Right keeps design A's order (Save · Cancel · Delete) and moves the row to the right edge.
        var row = left && !WorkspaceUi.ButtonsRight ? _leftButtons : _buttons;
        foreach (var part in TaskWorkspaceRules.PopupOrder(left))
        {
            switch (part)
            {
                case TaskWorkspaceRules.PopupSave: row.Children.Add(save); break;
                case TaskWorkspaceRules.PopupCancel: (cancelOnLeftEdge ? _leftButtons : row).Children.Add(cancel); break;
                default:
                    if (left && extra.Length > 0) row.Children.Add(new Border { Width = 10 });   // a gap before Delete
                    foreach (var button in extra) row.Children.Add(button);
                    break;
            }
        }
        if (!left) save.Margin = new Thickness(0);   // the last button on the right edge
        else if (WorkspaceUi.ButtonsRight && row.Children.Count > 0 && row.Children[^1] is FrameworkElement last) last.Margin = new Thickness(0);
    }
    /// <summary>
    /// Cancel on the left edge, the extra actions and the primary action on the right (the task Share window,
    /// design remindly-2.22.0.D1). Returns the primary button so the window can disable it.
    /// </summary>
    protected Button AddButtonsCancelLeft(string saveText, string saveTip, params Button[] extra)
    {
        var cancel = WorkspaceUi.Identify(Ui.Btn("Cancel", Close), "editor-cancel", "Cancel");
        var save = WorkspaceUi.Identify(Ui.Primary(saveText, TrySave, saveTip), "editor-save", saveText);
        PlaceButtons(save, cancel, extra, cancelOnLeftEdge: true);
        return save;
    }
    private void TrySave() { if (Save()) AcceptAndClose(); }
    protected void SaveAndClose() => TrySave();

    /// <summary>True while the check before saving is shown inside this popup.</summary>
    internal bool CheckShowing => _check != null;

    /// <summary>Shows the check above the buttons, which it replaces with its own; null puts Save · Cancel back.</summary>
    protected void ShowCheck(TextCheckPanel? panel)
    {
        _check = panel;
        _checkHost.Child = panel == null ? null : new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 380 };
        _checkHost.Visibility = panel == null ? Visibility.Collapsed : Visibility.Visible;
        _footer.Visibility = panel == null ? Visibility.Visible : Visibility.Collapsed;
        // The words being asked about cannot change under the question.
        Form.IsEnabled = panel == null;
        if (panel != null) Dispatcher.BeginInvoke(panel.FocusPrimary, System.Windows.Threading.DispatcherPriority.Input);
    }
    protected abstract bool Save();
    protected void Field(string label, UIElement control)
    {
        Form.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.Resources["FieldLabel"] });
        Form.Children.Add(control);
    }
    protected void Section(string title) => Form.Children.Add(Ui.H2(title));
    protected static ComboBox Combo(IEnumerable<string> items, string? selected, bool editable = false)
    {
        var combo = new ComboBox { IsEditable = editable, IsTextSearchEnabled = true };
        foreach (var item in items) combo.Items.Add(item);
        if (editable) combo.Text = selected ?? "";
        else combo.SelectedItem = selected != null && combo.Items.Contains(selected) ? selected : (combo.Items.Count > 0 ? combo.Items[0] : null);
        return combo;
    }
    protected static Grid TwoColumns(UIElement a, UIElement b) => Ui.Columns("*,12,*", a, new Border(), b);
    protected static StackPanel Labeled(string label, UIElement control) =>
        Ui.Stack(new TextBlock { Text = label, Style = (Style)Application.Current.Resources["FieldLabel"] }, control);
    protected void ShowWarning(string? text)
    {
        Warning.Text = text ?? ""; Warning.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
    public void Open() { if (App.IsSmokeTest) Show(); else ShowDialog(); }
}
