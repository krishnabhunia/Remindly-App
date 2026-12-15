namespace Remindly.Core;

/// <summary>
/// One part's text style (round 3, step 6). Every field is optional: an empty field keeps what the design gives,
/// so a PC where nothing was chosen looks exactly as before.
/// </summary>
public sealed record TextStyle
{
    /// <summary>A font family name installed on this PC; empty = the design's font.</summary>
    public string? Font { get; init; }
    /// <summary>The size in pixels, one of <see cref="TextStyleRules.Sizes"/>; null = the design's size.</summary>
    public int? Size { get; init; }
    /// <summary>One of <see cref="TextStyleRules.Colours"/>; empty = Auto (by meaning).</summary>
    public string? Colour { get; init; }
    /// <summary>Bold on or off; null = as the design draws it.</summary>
    public bool? Bold { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDefault => string.IsNullOrEmpty(Font) && Size == null && string.IsNullOrEmpty(Colour) && Bold == null;
}

/// <summary>A part of the app whose text can be styled, with the size and weight the design draws it in.</summary>
public sealed record TextPart(string Code, string Label, string Sample, int Size, bool Bold);

/// <summary>Where the buttons, Undo and the row actions line up in design A (round 3, step 6).</summary>
public static class ButtonSides
{
    public const string Left = "LEFT", Right = "RIGHT", Default = Left;
    public static readonly (string Code, string Label)[] All = { (Left, "Left"), (Right, "Right") };
    public static string Normalize(string? side) => (side ?? "").Trim().ToUpperInvariant() == Right ? Right : Left;

    /// <summary>True when the buttons go to the right: only where the design lines them up at all, and only when chosen.</summary>
    public static bool IsRight(string? design, string? side) => Designs.ButtonsLeft(design) && Normalize(side) == Right;
}

/// <summary>
/// Round 3, step 6 (approved 12 Dec 2026): font type, size, colour and bold for each part of the app, and one
/// size for the whole app. Pure rules; the Windows app applies them (design A first). Kept on this PC only.
/// </summary>
public static class TextStyleRules
{
    public const string Base = "BASE", Nav = "NAV", Title = "TITLE", ListName = "LIST", TaskName = "TASK",
        TaskMeta = "META", Button = "BUTTON", Tag = "TAG", Dialog = "DIALOG", Alert = "ALERT";

    public static readonly TextPart[] Parts =
    {
        new(Base, "Everything (base text)", "Remindly keeps your day in order", 14, false),
        new(Nav, "Navigation", "Tasks · Learn · Calls · Bin", 14, false),
        new(Title, "Page titles", "Daily Task", 24, true),
        new(ListName, "List names", "Projects", 16, true),
        new(TaskName, "Task names", "Read 20 pages", 15, true),
        new(TaskMeta, "Task details (due, added)", "Due Today, 21:00 · Added Tue 8 Dec", 13, false),
        new(Button, "Buttons", "New task", 14, false),
        new(Tag, "Tags and counts", "Daily · 3 active · 2 done", 12, true),
        new(Dialog, "Popups and forms", "Edit task — Title, List, Due", 14, false),
        new(Alert, "Reminder popup", "Time to: Read 20 pages", 16, true),
    };

    public static readonly int[] Sizes = { 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28 };

    /// <summary>Text size for the whole app, in percent.</summary>
    public static readonly int[] Scales = { 85, 100, 115, 130, 150 };
    public const int DefaultScale = 100;
    public static string ScaleLabel(int scale) => scale == DefaultScale ? "100% (default)" : scale + "%";

    public const string Auto = "", ListColour = "LIST", Ink = "INK";
    /// <summary>Auto keeps the colour the app gives by meaning (red when overdue, green for the day added).</summary>
    public static readonly (string Code, string Label, string? Hex)[] Colours =
    {
        (Auto, "Auto (by meaning)", null), (ListColour, "The list's colour", null), (Ink, "Black", "#1B1B1F"),
        ("INDIGO", "Indigo", "#4338CA"), ("TEAL", "Teal", "#0F766E"), ("GREEN", "Green", "#15803D"),
        ("RED", "Red", "#B42318"), ("PURPLE", "Purple", "#7E22CE"), ("SLATE", "Slate", "#475569"),
    };

    /// <summary>Offered first in the font list; the fonts installed on the PC follow.</summary>
    public static readonly string[] SuggestedFonts = { "Segoe UI Variable Text", "Segoe UI", "Calibri", "Verdana", "Georgia", "Consolas" };

    public static TextPart Part(string? code) => Parts.FirstOrDefault(p => p.Code == code) ?? Parts[0];

    public static int NormalizeScale(int scale) => Scales.Contains(scale) ? scale : DefaultScale;

    public static string NormalizeColour(string? colour)
    {
        var c = (colour ?? "").Trim().ToUpperInvariant();
        return Colours.Any(x => x.Code == c) ? c : Auto;
    }

    /// <summary>Only known parts, valid values and real choices are kept; a part left at its defaults is not stored.</summary>
    public static Dictionary<string, TextStyle> Normalize(IReadOnlyDictionary<string, TextStyle>? styles)
    {
        var result = new Dictionary<string, TextStyle>();
        if (styles == null) return result;
        foreach (var part in Parts)
        {
            if (!styles.TryGetValue(part.Code, out var style) || style == null) continue;
            string font = (style.Font ?? "").Trim();
            if (font.Length > 80 || font.Any(char.IsControl)) font = "";
            string colour = NormalizeColour(style.Colour);
            var clean = new TextStyle
            {
                Font = font.Length == 0 ? null : font,
                Size = style.Size is int size && Sizes.Contains(size) ? size : null,
                Colour = colour.Length == 0 ? null : colour,
                Bold = style.Bold,
            };
            if (!clean.IsDefault) result[part.Code] = clean;
        }
        return result;
    }

    public static TextStyle Of(IReadOnlyDictionary<string, TextStyle>? styles, string part) =>
        styles != null && styles.TryGetValue(part, out var style) && style != null ? style : new TextStyle();

    /// <summary>The styles with one part changed. A part set back to its defaults leaves the table.</summary>
    public static Dictionary<string, TextStyle> With(IReadOnlyDictionary<string, TextStyle>? styles, string part, TextStyle style)
    {
        var next = styles == null ? new Dictionary<string, TextStyle>() : new Dictionary<string, TextStyle>(styles);
        next[Part(part).Code] = style;
        return Normalize(next);
    }

    /// <summary>
    /// How much plain text grows or shrinks: the size chosen for "Everything" against the design's 14, times the
    /// size for the whole app. 1 when nothing was chosen.
    /// </summary>
    public static double Factor(IReadOnlyDictionary<string, TextStyle>? styles, int scale) =>
        (Of(styles, Base).Size ?? Part(Base).Size) / (double)Part(Base).Size * NormalizeScale(scale) / 100.0;

    /// <summary>
    /// How much the text of a window grows or shrinks. An editor ("Popups and forms") or the reminder card
    /// ("Reminder popup") with a size of its own scales against the size the design draws that part in; without
    /// one it follows "Everything". Both follow the size for the whole app.
    /// </summary>
    public static double WindowFactor(string part, IReadOnlyDictionary<string, TextStyle>? styles, int scale) =>
        part != Base && Of(styles, part).Size is int own
            ? own / (double)Part(part).Size * NormalizeScale(scale) / 100.0
            : Factor(styles, scale);

    /// <summary>
    /// The size a text is drawn in. A part with its own size uses it; any other text follows "Everything".
    /// Both follow the size for the whole app.
    /// </summary>
    public static double SizeOf(double drawn, string part, IReadOnlyDictionary<string, TextStyle>? styles, int scale)
    {
        double whole = NormalizeScale(scale) / 100.0;
        if (part != Base && Of(styles, part).Size is int own) return own * whole;
        return drawn * Factor(styles, scale);
    }

    /// <summary>
    /// The colour of a part as "#RRGGBB", or null to keep the colour the app gives. A part without a choice follows
    /// "Everything"; "The list's colour" needs a list that has one.
    /// </summary>
    public static string? ColourOf(string part, IReadOnlyDictionary<string, TextStyle>? styles, string? listHex = null)
    {
        string code = NormalizeColour(Of(styles, part).Colour);
        if (code == Auto && part != Base) code = NormalizeColour(Of(styles, Base).Colour);
        if (code == Auto) return null;
        if (code == ListColour) return TaskListCycle.CleanColor(listHex);
        return Colours.First(c => c.Code == code).Hex;
    }

    /// <summary>The font of a part, or null to keep the design's. A part without a choice follows "Everything".</summary>
    public static string? FontOf(string part, IReadOnlyDictionary<string, TextStyle>? styles)
    {
        var own = Of(styles, part).Font;
        if (!string.IsNullOrWhiteSpace(own)) return own;
        var whole = part == Base ? null : Of(styles, Base).Font;
        return string.IsNullOrWhiteSpace(whole) ? null : whole;
    }

    /// <summary>Bold on, off, or null to keep what the design draws. A part without a choice follows "Everything" only when that is on.</summary>
    public static bool? BoldOf(string part, IReadOnlyDictionary<string, TextStyle>? styles)
    {
        if (Of(styles, part).Bold is bool own) return own;
        return part != Base && Of(styles, Base).Bold == true ? true : null;
    }

    /// <summary>The tick the Bold box shows for a part.</summary>
    public static bool BoldShown(string part, IReadOnlyDictionary<string, TextStyle>? styles) =>
        Of(styles, part).Bold ?? Part(part).Bold;

    public static string SizeLabel(int? size, string part) => size is int s ? s + " px" : $"Default · {Part(part).Size} px";

    public static string Summary(IReadOnlyDictionary<string, TextStyle>? styles)
    {
        int changed = Normalize(styles).Count;
        return changed == 0 ? $"{Parts.Length} parts · all default" : $"{Parts.Length} parts · {changed} changed";
    }
}
