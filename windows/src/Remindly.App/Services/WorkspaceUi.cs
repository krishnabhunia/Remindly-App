using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
    public static Button Link(string id, string name, string text, Action action, double size = 14, bool done = false,
        bool pencil = false, Brush? color = null)
    {
        var label = Ui.Text(text, size, FontWeights.SemiBold, color, wrap: true);
        if (done) { label.TextDecorations = TextDecorations.Strikethrough; label.Foreground = Ui.Res("InkSubtleBrush"); }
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
    public static Button RowIcon(string id, string name, string glyph, Action action)
    {
        var button = Action(id, name, Ui.Glyph(glyph, 14), action);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Padding = new Thickness(7, 3, 7, 3);
        button.MinWidth = 30;
        return button;
    }

    public static Button More(string id, string name, Func<ContextMenu> menu)
    {
        Button? button = null;
        button = Action(id, name, "⋯", () =>
        {
            var popup = menu();
            popup.PlacementTarget = button;
            popup.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            popup.IsOpen = true;
        });
        button.MinWidth = 34;
        button.FontSize = 20;
        return button;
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
