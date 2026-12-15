using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>Opt-in workspace controls. Existing shopping and settings card gestures stay unchanged.</summary>
internal static class WorkspaceUi
{
    /// <summary>
    /// Round 3 (approved 12 Dec 2026): buttons, Undo and row actions line up on the left. Design A only for now;
    /// B, C and D keep their layout until their own drawings are approved.
    /// </summary>
    public static bool ButtonsLeft => Designs.ButtonsLeft(Theme.Design);

    /// <summary>
    /// Step 6 (design A): Settings → Appearance → Buttons side is Right. The round-3 layout stays as it is; its
    /// buttons, Undo and row actions line up at the right edge instead of the left.
    /// </summary>
    public static bool ButtonsRight => ButtonSides.IsRight(Theme.Design, AppState.Current.Settings.ButtonsSide);

    /// <summary>The side the buttons line up on in design A.</summary>
    public static HorizontalAlignment Side => ButtonsRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public static T Identify<T>(T element, string id, string name) where T : FrameworkElement
    {
        AutomationProperties.SetAutomationId(element, id);
        AutomationProperties.SetName(element, name);
        if (element is Control control) control.FocusVisualStyle = FocusStyle();
        return element;
    }

    private static Style FocusStyle()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(FrameworkElement.MarginProperty, new Thickness(2));
        var style = new Style(typeof(Control));
        style.Setters.Add(new Setter(Control.TemplateProperty,
            new ControlTemplate(typeof(Control)) { VisualTree = border }));
        return style;
    }

    public static Button Action(string id, string name, object content, Action action)
    {
        var button = Identify(Ui.Plain(content, action, name), id, name);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Cursor = Cursors.Hand;
        // A name/pencil/menu click must not also activate the containing row.
        button.Click += (_, e) => e.Handled = true;
        return button;
    }

    /// <summary>A name that opens its editor when clicked. <paramref name="pencil"/> adds the small edit icon after it.</summary>
    /// <param name="part">Step 6: the part of Text styles this name belongs to (list names, task names).</param>
    public static Button Link(string id, string name, string text, Action action, double size = 14, bool done = false,
        bool pencil = false, Brush? color = null, string? part = null, string? listHex = null)
    {
        var label = Ui.Text(text, size, FontWeights.SemiBold, color, wrap: true);
        if (done) { label.TextDecorations = TextDecorations.Strikethrough; label.Foreground = Ui.Res("InkSubtleBrush"); }
        if (part != null) TextLook.Apply(label, part, size, listHex, keepColour: done);
        object content = label;
        if (pencil)
        {
            var icon = Ui.Glyph(Glyphs.Edit, Math.Max(10, size - 3), Ui.Res("InkHintBrush"));
            icon.Margin = new Thickness(6, 0, 0, 0);
            content = Ui.Columns("*,Auto", label, icon);
        }
        var button = Action(id, name, content, action);
        button.Padding = new Thickness(2);
        button.MouseEnter += (_, _) => { if (!done) label.TextDecorations = TextDecorations.Underline; };
        button.MouseLeave += (_, _) => { if (!done) label.TextDecorations = null; };
        return button;
    }

    public static RadioButton Segment(string id, string text, string group, Action select)
    {
        var button = Identify(Ui.Chip(text, group, false, select), id, text);
        var style = new Style(typeof(RadioButton), (Style)Application.Current.Resources["Chip"]);
        var selected = new Trigger { Property = RadioButton.IsCheckedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        selected.Setters.Add(new Setter(Control.BorderBrushProperty, Ui.Res("AccentBrush")));
        selected.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 2)));
        style.Triggers.Add(selected);
        button.Style = style;
        return button;
    }

    /// <summary>A small icon button that sits beside a name (round 3 row actions).</summary>
    public static Button RowIcon(string id, string name, string glyph, Action action, string tone = "neutral", bool? round = null)
    {
        var button = Action(id, name, Ui.Glyph(glyph, 14), action);
        if (round ?? ButtonsLeft)
        {
            RoundButton(button, tone);
            return button;
        }
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Padding = new Thickness(7, 3, 7, 3);
        button.MinWidth = 30;
        return button;
    }

    public static Button More(string id, string name, Func<ContextMenu> menu, bool? round = null)
    {
        Button? button = null;
        bool icons = round ?? ButtonsLeft;
        button = Action(id, name, "⋯", () =>
        {
            var popup = menu();
            if (icons) ShowMenu(button!, popup);
            else
            {
                popup.PlacementTarget = button;
                popup.Placement = PlacementMode.Bottom;
                popup.IsOpen = true;
            }
        });
        button.MinWidth = 34;
        button.FontSize = 20;
        if (icons) RoundButton(button, "neutral");
        return button;
    }

    /// <summary>Round 6 colours use white glyphs with enough contrast on every filled circle.</summary>
    internal static Brush ActionBrush(string tone) => Ui.Hex(tone switch
    {
        "blue" => "#2563EB", "teal" => "#0F766E", "amber" => "#B45309", "violet" => "#7C3AED",
        "red" => "#DC2626", "green" => "#15803D", "indigo" => "#4F46E5", "orange" => "#C2410C",
        "sky" => "#0369A1", _ => "#475569",
    });

    private static void RoundButton(Button button, string tone) => RoundButton(button, ActionBrush(tone));

    private static void RoundButton(Button button, Brush colour)
    {
        button.Width = button.Height = 32;
        button.MinWidth = 32;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(3, 0, 3, 0);
        button.Background = colour;
        button.Foreground = Brushes.White;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        if (button.Content is TextBlock glyph) glyph.Foreground = Brushes.White;
        var border = new FrameworkElementFactory(typeof(Border), "RoundChrome");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.82, "RoundChrome"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.38, "RoundChrome"));
        template.Triggers.Add(disabled);
        button.Template = template;
    }

    /// <summary>
    /// 2.38 (Round 6, option A as approved): the actions of an icon panel as round buttons that sit directly beside
    /// a name — no ⋯ and no popup to open. The panel's items stay the one definition, so order, colours, names and
    /// availability are the same wherever the actions are shown. <paramref name="buttonId"/> names each button from
    /// its action's id.
    /// </summary>
    internal static StackPanel InlineIcons(string id, string name, ContextMenu panel, Func<string, string> buttonId)
    {
        var row = Identify(Ui.Row(), id, name);
        FillInlineIcons(row, panel, buttonId);
        return row;
    }

    internal static void FillInlineIcons(StackPanel row, ContextMenu panel, Func<string, string> buttonId)
    {
        row.Children.Clear();
        foreach (var entry in panel.Items.OfType<MenuItem>())
        {
            string action = AutomationProperties.GetAutomationId(entry) ?? "";
            if (action.Length == 0 || entry.Icon is not Border { Child: TextBlock glyph } circle) continue;
            string label = entry.Header as string ?? action;
            var button = Action(buttonId(action), label, Ui.Glyph(glyph.Text, 14),
                () => entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
            RoundButton(button, circle.Background);
            // Delete keeps its gap from the other icons.
            if (entry.Margin.Left > 8) button.Margin = new Thickness(14, 0, 3, 0);
            button.IsEnabled = entry.IsEnabled;
            ToolTipService.SetShowOnDisabled(button, true);
            row.Children.Add(button);
        }
    }

    /// <summary>A left-anchored action panel opened by a button, never installed as a card's right-click menu.</summary>
    internal static ContextMenu RoundMenu(string id, double? width = null)
    {
        var panel = new FrameworkElementFactory(typeof(WrapPanel));
        panel.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        var menu = Identify(new ContextMenu
        {
            Tag = "round6-icon-panel", ItemsPanel = new ItemsPanelTemplate(panel),
            Padding = new Thickness(8), Background = Ui.Res("CardBrush"), Foreground = Ui.Res("InkBrush"),
            BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Left,
        }, id, "Actions");
        if (width is double fixedWidth) menu.Width = fixedWidth;
        return menu;
    }

    internal static MenuItem MenuIconAction(string id, string name, string glyph, string tone, Action action,
        bool enabled = true, bool showName = false, bool selected = false, bool separated = false)
    {
        var circle = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = ActionBrush(tone),
            Child = Ui.Glyph(glyph, 14, Brushes.White), VerticalAlignment = VerticalAlignment.Center,
        };
        ((TextBlock)circle.Child).HorizontalAlignment = HorizontalAlignment.Center;
        var entry = Identify(new MenuItem
        {
            Header = name, Icon = circle, IsEnabled = enabled, IsChecked = selected, ToolTip = name,
            Tag = showName ? "round6-chip" : "round6-icon", MaxWidth = showName ? 344 : 42,
            Padding = showName ? new Thickness(8, 5, 10, 5) : new Thickness(4),
            Margin = new Thickness(separated ? 14 : 2, 2, 2, 2),
            Background = selected ? Ui.Res("AccentBrush") : showName ? Ui.Res("SurfaceBrush") : Brushes.Transparent,
            Foreground = selected ? Brushes.White : Ui.Res("InkBrush"),
            BorderBrush = selected ? Ui.Res("AccentBrush") : Brushes.Transparent,
            BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Left,
        }, id, name);
        AutomationProperties.SetHelpText(entry, name);
        ToolTipService.SetShowOnDisabled(entry, true);

        var chrome = new FrameworkElementFactory(typeof(Border), "ActionChrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(showName ? 14 : 21));
        foreach (var (property, path) in new[]
        {
            (Border.BackgroundProperty, "Background"), (Border.BorderBrushProperty, "BorderBrush"),
            (Border.BorderThicknessProperty, "BorderThickness"), (Border.PaddingProperty, "Padding"),
        }) chrome.SetBinding(property, new Binding(path) { RelativeSource = RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(DockPanel));
        var icon = new FrameworkElementFactory(typeof(ContentPresenter));
        icon.SetValue(ContentPresenter.ContentSourceProperty, "Icon");
        icon.SetValue(DockPanel.DockProperty, Dock.Left);
        if (showName) icon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 7, 0));
        content.AppendChild(icon);
        if (showName)
        {
            var words = new FrameworkElementFactory(typeof(StackPanel));
            words.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, new Binding("Header") { RelativeSource = RelativeSource.TemplatedParent });
            label.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            label.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            label.SetValue(TextBlock.FontSizeProperty, 12.5);
            words.AppendChild(label);
            var hint = new FrameworkElementFactory(typeof(TextBlock));
            hint.SetBinding(TextBlock.TextProperty, new Binding("InputGestureText") { RelativeSource = RelativeSource.TemplatedParent });
            hint.SetValue(TextBlock.FontSizeProperty, 10.5);
            hint.SetValue(UIElement.OpacityProperty, 0.78);
            hint.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            words.AppendChild(hint);
            content.AppendChild(words);
        }
        chrome.AppendChild(content);
        var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = chrome };
        var highlighted = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        highlighted.Setters.Add(new Setter(Border.BorderBrushProperty, ActionBrush(tone), "ActionChrome"));
        template.Triggers.Add(highlighted);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.38, "ActionChrome"));
        template.Triggers.Add(disabled);
        entry.Template = template;
        entry.Click += (_, e) =>
        {
            e.Handled = true;
            if (!entry.IsEnabled) return;
            if (ItemsControl.ItemsControlFromItemContainer(entry) is ContextMenu parent) parent.IsOpen = false;
            action();
        };
        return entry;
    }

    internal static MenuItem MenuHeading(string text, double width = 340)
    {
        var entry = new MenuItem
        {
            Header = text, Width = width, IsEnabled = false, Focusable = false, IsTabStop = false,
            Tag = "round6-heading", Padding = new Thickness(5, 5, 5, 3), Foreground = Ui.Res("InkSubtleBrush"),
        };
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetBinding(TextBlock.TextProperty, new Binding("Header") { RelativeSource = RelativeSource.TemplatedParent });
        label.SetValue(TextBlock.FontSizeProperty, 11.5);
        label.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        label.SetValue(FrameworkElement.MarginProperty, new Thickness(5, 5, 5, 3));
        entry.Template = new ControlTemplate(typeof(MenuItem)) { VisualTree = label };
        return entry;
    }

    internal static ContextMenu? ActiveMenu { get; private set; }

    internal static void ShowMenu(Button owner, ContextMenu menu)
    {
        if (ActiveMenu is { IsOpen: true } old) old.IsOpen = false;
        var tracker = owner.GetValue(ActionVisibilityTrackerProperty) as ActionVisibilityTracker;
        bool escape = false;
        bool icons = menu.Tag as string == "round6-icon-panel";
        menu.PlacementTarget = owner;
        menu.Placement = PlacementMode.Bottom;
        menu.HorizontalOffset = 0;
        menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                escape = true;
                if (icons) { e.Handled = true; menu.IsOpen = false; }
                return;
            }
            if (!icons || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End or Key.Tab)) return;
            var actions = menu.Items.OfType<MenuItem>().Where(item => item.IsEnabled && item.Focusable).ToArray();
            if (actions.Length == 0) return;
            int at = Array.FindIndex(actions, item => item.IsKeyboardFocusWithin);
            int next = e.Key switch
            {
                Key.Home => 0,
                Key.End => actions.Length - 1,
                Key.Left => at < 0 ? actions.Length - 1 : (at + actions.Length - 1) % actions.Length,
                Key.Tab when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) => at < 0 ? actions.Length - 1 : (at + actions.Length - 1) % actions.Length,
                _ => (at + 1) % actions.Length,
            };
            e.Handled = true;
            actions[next].Focus();
        };
        if (icons) menu.Opened += (_, _) => menu.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
            new Action(() => { if (menu.IsOpen) menu.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsEnabled && item.Focusable)?.Focus(); }));
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(ActiveMenu, menu)) ActiveMenu = null;
            if (tracker != null) { tracker.MenuOpen = false; tracker.Update(); }
            // An action may open an editor or navigate; only Escape returns focus to the trigger.
            if (escape) owner.Dispatcher.BeginInvoke(() => { if (owner.IsVisible && owner.IsEnabled) owner.Focus(); });
        };
        ActiveMenu = menu;
        if (tracker != null) { tracker.MenuOpen = true; tracker.Update(); }
        menu.IsOpen = true;
    }

    private static readonly DependencyProperty ActionVisibilityTrackerProperty = DependencyProperty.RegisterAttached(
        "ActionVisibilityTracker", typeof(ActionVisibilityTracker), typeof(WorkspaceUi),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    private sealed class ActionVisibilityTracker(FrameworkElement owner, FrameworkElement actions)
    {
        internal bool MenuOpen;
        internal void Update()
        {
            bool show = ActionIconModes.Show(Theme.Design, AppState.Current.Settings.ActionIcons,
                owner.IsMouseOver, owner.IsKeyboardFocusWithin || MenuOpen);
            // Keep the controls in the Tab sequence and reserve their space so rows never jump on hover.
            actions.Opacity = show ? 1 : 0;
            actions.IsHitTestVisible = show;
        }
    }

    internal static void WatchActionVisibility(FrameworkElement owner, FrameworkElement actions)
    {
        if (!ButtonsLeft) return;
        var tracker = new ActionVisibilityTracker(owner, actions);
        actions.SetValue(ActionVisibilityTrackerProperty, tracker);
        owner.MouseEnter += (_, _) => tracker.Update();
        owner.MouseLeave += (_, _) => tracker.Update();
        owner.IsKeyboardFocusWithinChanged += (_, _) => tracker.Update();
        owner.Loaded += (_, _) => tracker.Update();
        tracker.Update();
    }
}

/// <summary>A replaceable placeholder without accumulating TextChanged handlers on every refresh.</summary>
internal sealed class WorkspaceSearchBox : TextBox
{
    private string _hint = "Search";
    public string Hint
    {
        get => _hint;
        set { if (_hint == value) return; _hint = value; ToolTip = value; AutomationProperties.SetName(this, value); PaintHint(); }
    }

    public WorkspaceSearchBox()
    {
        MinWidth = 180;
        Width = 240;
        TextChanged += (_, _) => PaintHint();
        PaintHint();
    }

    private void PaintHint()
    {
        if (Text.Length > 0) { Background = Ui.Res("InputBrush"); return; }
        Background = new VisualBrush(new Border
        {
            Background = Ui.Res("InputBrush"),
            Child = new TextBlock
            {
                Text = _hint, Foreground = Ui.Res("InkHintBrush"), Margin = new Thickness(8, 0, 0, 0),
                FontSize = 13, FontFamily = (FontFamily)Application.Current.Resources["AppFont"],
            },
        }) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Center };
    }
}
