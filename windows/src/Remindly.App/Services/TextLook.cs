using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>
/// Round 3, step 6 (design A): applies Settings → Appearance → Text styles and the text size for the whole app.
/// Every method changes nothing while no choice was made, so the design's own look stays as drawn. The screens
/// are built in code and rebuilt after a change (<see cref="MainWindow.ApplyDesign"/>), so one call per text is enough.
/// </summary>
public static class TextLook
{
    /// <summary>Text styles are drawn for design A first; B, C and D keep their own type until step 7.</summary>
    public static bool Active => Designs.TextStyles(Theme.Design) && AppState.Current is not null;

    private static AppSettings S => AppState.Current.Settings;

    /// <summary>
    /// The part of the window being built: "Popups and forms" while an editor or dialog builds its content, "Reminder
    /// popup" while the reminder card does. Plain text built meanwhile follows that part. It ends by itself as soon as
    /// the window's constructor has returned and the app handles its next message.
    /// </summary>
    private static string? _window;

    private static string Whole => _window ?? TextStyleRules.Base;

    /// <summary>True when text is not drawn in the design's own size (a size for everything, or a size for the whole app).</summary>
    public static bool Resized => Active && Math.Abs(TextStyleRules.WindowFactor(Whole, S.TextStyles, S.TextScale) - 1) > 0.001;

    /// <summary>The size to draw a text in: its own part's size when one is chosen, else the drawn size scaled with everything.</summary>
    public static double Size(double drawn, string part = TextStyleRules.Base)
    {
        if (!Active) return drawn;
        return part == TextStyleRules.Base
            ? drawn * TextStyleRules.WindowFactor(Whole, S.TextStyles, S.TextScale)
            : TextStyleRules.SizeOf(drawn, part, S.TextStyles, S.TextScale);
    }

    /// <summary>The weight of plain text: bold only when "Everything" (or the window's own part) was set to bold.</summary>
    public static FontWeight BaseWeight =>
        Active && TextStyleRules.BoldOf(Whole, S.TextStyles) == true ? FontWeights.SemiBold : FontWeights.Normal;

    /// <summary>The part a window was dressed as (<see cref="Window"/>), so text built in it later can find it.</summary>
    private static readonly DependencyProperty PartProperty =
        DependencyProperty.RegisterAttached("TextPart", typeof(string), typeof(TextLook), new PropertyMetadata(null));

    /// <summary>True when "Popups and forms" or "Reminder popup" has a style of its own; only then can a window's text differ from the page's.</summary>
    private static bool WindowStyled =>
        !TextStyleRules.Of(S.TextStyles, TextStyleRules.Dialog).IsDefault || !TextStyleRules.Of(S.TextStyles, TextStyleRules.Alert).IsDefault;

    /// <summary>
    /// Plain text (<see cref="Ui.Text"/>) inside an editor or the reminder card takes that part's size, font, colour
    /// and weight. While the window builds its first content the part is known at once. Text built later — a row
    /// redrawn after a button, the next step of a wizard — finds its window when it is shown, and is styled then.
    /// </summary>
    public static void Plain(TextBlock text, double drawn, bool ownColour, bool ownWeight)
    {
        if (!Active) return;
        if (_window is { } part) { Dress(text, part, drawn, ownColour, ownWeight, sized: true); return; }
        if (!WindowStyled) return;
        text.Loaded += (_, _) =>
        {
            if (!Active || System.Windows.Window.GetWindow(text)?.GetValue(PartProperty) is not string shown || shown == TextStyleRules.Base) return;
            Dress(text, shown, drawn, ownColour, ownWeight, sized: false);
        };
    }

    private static void Dress(TextBlock text, string part, double drawn, bool ownColour, bool ownWeight, bool sized)
    {
        var style = TextStyleRules.Of(S.TextStyles, part);
        if (!sized) text.FontSize = drawn * TextStyleRules.WindowFactor(part, S.TextStyles, S.TextScale);
        if (!sized && !ownWeight && TextStyleRules.BoldOf(part, S.TextStyles) == true) text.FontWeight = FontWeights.SemiBold;
        if (!string.IsNullOrWhiteSpace(style.Font) && Font(part) is { } font) text.FontFamily = font;
        if (!ownColour && style.Colour is { Length: > 0 } && Colour(part) is { } colour) text.Foreground = colour;
    }

    public static FontFamily? Font(string part)
    {
        if (!Active || TextStyleRules.FontOf(part, S.TextStyles) is not { } name) return null;
        try { return new FontFamily(name + ", Segoe UI"); }
        catch (Exception ex) { Log.Error("Text styles: the font " + name + " could not be used", ex); return null; }
    }

    public static Brush? Colour(string part, string? listHex = null) =>
        Active && TextStyleRules.ColourOf(part, S.TextStyles, listHex) is { } hex ? Theme.Brush(hex) : null;

    /// <summary>The colour chosen for this part itself (not the one it follows from "Everything"), or null.</summary>
    public static Brush? OwnColour(string part, string? listHex = null) =>
        Active && TextStyleRules.Of(S.TextStyles, part).Colour is { Length: > 0 } ? Colour(part, listHex) : null;

    /// <summary>
    /// Styles one text as a part of the app. <paramref name="drawn"/> is the size the design draws it in;
    /// <paramref name="keepColour"/> leaves the colour alone (a done task stays grey and struck through).
    /// </summary>
    public static T Apply<T>(T text, string part, double drawn, string? listHex = null, bool keepColour = false) where T : TextBlock
    {
        if (!Active) return text;
        double size = Size(drawn, part);
        if (Math.Abs(size - text.FontSize) > 0.001) text.FontSize = size;
        if (Font(part) is { } font) text.FontFamily = font;
        if (TextStyleRules.BoldOf(part, S.TextStyles) is bool bold) text.FontWeight = bold ? FontWeights.Bold : FontWeights.Normal;
        if (!keepColour && TextStyleRules.Of(S.TextStyles, part).Colour is { Length: > 0 } && Colour(part, listHex) is { } colour)
            text.Foreground = colour;
        return text;
    }

    /// <summary>
    /// Styles a button's words (the Buttons part). A filled button keeps its own colour, so its words stay readable.
    /// Nothing is set while no choice was made: the button then follows its window.
    /// </summary>
    public static void Button(Control button, bool colour)
    {
        if (!Active) return;
        var style = TextStyleRules.Of(S.TextStyles, TextStyleRules.Button);
        if (style.Size is int size) button.FontSize = size * TextStyleRules.NormalizeScale(S.TextScale) / 100.0;
        if (!string.IsNullOrWhiteSpace(style.Font) && Font(TextStyleRules.Button) is { } font) button.FontFamily = font;
        if (style.Bold is bool bold) button.FontWeight = bold ? FontWeights.Bold : FontWeights.Normal;
        if (colour && style.Colour is { Length: > 0 } && Colour(TextStyleRules.Button) is { } brush) button.Foreground = brush;
    }

    /// <summary>
    /// Gives a window its part's text: the main window is "Everything", editors and dialogs are "Popups and forms",
    /// the reminder card is "Reminder popup". <paramref name="drawn"/> is the window's own text size.
    /// </summary>
    public static void Window(Window window, string part, double drawn)
    {
        if (!Active) return;
        window.FontSize = drawn * TextStyleRules.WindowFactor(part, S.TextStyles, S.TextScale);
        window.SetValue(PartProperty, part);
        if (part == TextStyleRules.Base) return;   // the design's font and ink already carry "Everything"
        _window = part;
        window.Dispatcher.BeginInvoke(() => { if (_window == part) _window = null; });
        var style = TextStyleRules.Of(S.TextStyles, part);
        if (!string.IsNullOrWhiteSpace(style.Font) && Font(part) is { } font) window.FontFamily = font;
        if (style.Bold is bool bold) window.FontWeight = bold ? FontWeights.Bold : FontWeights.Normal;
        if (style.Colour is { Length: > 0 } && Colour(part) is { } colour) window.Foreground = colour;
    }

    /// <summary>
    /// Called by <see cref="Theme.Apply"/> after the design's resources are set: the font and the colour chosen for
    /// "Everything" replace the design's font and ink, so every text that follows them changes at once.
    /// </summary>
    public static void ApplyResources(ResourceDictionary resources)
    {
        if (!Active) return;
        if (Font(TextStyleRules.Base) is { } font) resources["AppFont"] = font;
        if (TextStyleRules.ColourOf(TextStyleRules.Base, S.TextStyles) is { } hex) resources["InkBrush"] = Theme.Brush(hex);
    }

    /// <summary>A colour that carries meaning (a list's colour, red for overdue, green for the day added), or the plain one when Coloured text is off.</summary>
    public static Brush? Meaning(Brush? coloured, Brush? plain = null) =>
        Designs.TextStyles(Theme.Design) && AppState.Current is { } state && !state.Settings.ColouredText ? plain : coloured;

    /// <summary>The fonts for the Text styles table: a few known ones first, then every font installed on this PC.</summary>
    public static List<string> InstalledFonts()
    {
        var names = new List<string>();
        try
        {
            var installed = Fonts.SystemFontFamilies.Select(f => f.Source).Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            names.AddRange(TextStyleRules.SuggestedFonts.Where(s => installed.Contains(s, StringComparer.OrdinalIgnoreCase)));
            names.AddRange(installed.Where(n => !names.Contains(n, StringComparer.OrdinalIgnoreCase)));
        }
        catch (Exception ex) { Log.Error("Text styles: the installed fonts could not be listed", ex); }
        if (names.Count == 0) names.AddRange(TextStyleRules.SuggestedFonts);
        return names;
    }
}
