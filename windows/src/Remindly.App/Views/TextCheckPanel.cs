using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>One text being checked ("Title", "Notes") with what the check found in it.</summary>
public sealed record CheckedField(string Label, TextCheckResult Result);

public enum CheckChoice { Corrected, AsTyped, KeepEditing }

/// <summary>The answer of the check: the choice, each field's text to use, and how many corrections were made.</summary>
public sealed record TextCheckOutcome(CheckChoice Choice, IReadOnlyList<string> Texts, int Corrected);

/// <summary>
/// The spelling and grammar check before a task is added (design A, approved 19 Dec 2026, option B). It shows what
/// was typed and what will be added, one row per finding with Correct or Keep mine, and for a word that is not in
/// the dictionary Add to my dictionary or Ignore once. Quick add shows it in a popup (<see cref="TextCheckWindow"/>);
/// the New task and edit popup shows it inside itself when Save is pressed. Nothing is added until a button here is
/// pressed.
/// </summary>
public sealed class TextCheckPanel : StackPanel
{
    private readonly IReadOnlyList<CheckedField> _fields;
    private readonly bool _saving;
    private readonly Action<TextCheckOutcome> _done;
    private readonly HashSet<(int Field, TextIssue Issue)> _kept = new();
    // A word answered here: "saved" (in the personal dictionary now) or "ignored" (this time only).
    private readonly Dictionary<string, string> _words = new(StringComparer.OrdinalIgnoreCase);
    private Button? _primary;

    public TextCheckPanel(IReadOnlyList<CheckedField> fields, bool saving, Action<TextCheckOutcome> done)
    {
        _fields = fields; _saving = saving; _done = done;
        WorkspaceUi.Identify(this, "text-check-panel", saving ? "Check before saving" : "Check before adding");
        Build();
    }

    /// <summary>Enter corrects, Shift+Enter keeps the typed words, Esc goes back to editing. True when the key was used.</summary>
    public bool HandleKey(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape && modifiers == ModifierKeys.None) { Finish(CheckChoice.KeepEditing); return true; }
        if (key != Key.Enter) return false;
        if (modifiers == ModifierKeys.Shift) { Finish(CheckChoice.AsTyped); return true; }
        if (modifiers == ModifierKeys.None) { Finish(CheckChoice.Corrected); return true; }
        return false;
    }

    public void FocusPrimary() => _primary?.Focus();

    private bool Used(int field, TextIssue issue) => issue.HasFix && !_kept.Contains((field, issue)) && !_words.ContainsKey(issue.Word);
    private int CorrectedCount => _fields.Select((f, n) => f.Result.Fixes.Count(i => Used(n, i))).Sum();

    private void Finish(CheckChoice choice)
    {
        var texts = _fields.Select((f, n) => choice == CheckChoice.Corrected ? f.Result.Apply(i => Used(n, i)) : f.Result.Text).ToList();
        _done(new TextCheckOutcome(choice, texts, choice == CheckChoice.Corrected ? CorrectedCount : 0));
    }

    private void Build()
    {
        Children.Clear();
        string title = _saving ? "Check before saving" : "Check before adding";
        var all = new TextCheckResult("", _fields.SelectMany(f => f.Result.Issues).ToList());
        var summary = Ui.Pill(TextCheck.Summary(all), Ui.Res("InkSubtleBrush"), Ui.Res("SurfaceBrush"), 12);
        WorkspaceUi.Identify(summary, "text-check-summary", TextCheck.Summary(all));
        summary.Margin = new Thickness(10, 0, 0, 0);
        Children.Add(Ui.Row(WorkspaceUi.Identify(Ui.Text(title, 16, FontWeights.SemiBold), "text-check-title", title), summary));

        for (int f = 0; f < _fields.Count; f++)
        {
            int field = f;
            var result = _fields[f].Result;
            string prefix = _fields.Count > 1 ? _fields[f].Label + " — " : "";
            Children.Add(Line(prefix + "You typed", Runs(result.TypedParts(), marks: true), $"text-check-typed-{f}"));
            Children.Add(Line(prefix + (_saving ? "Will be saved as" : "Will be added as"), Runs(result.ResultParts(i => Used(field, i)), marks: true), $"text-check-result-{f}"));
            int row = 0;
            foreach (var issue in result.Issues) Children.Add(Row(field, row++, issue));
        }

        int corrected = CorrectedCount;
        string primary = corrected > 0 ? (_saving ? "Correct and save" : "Correct and add") : _saving ? "Save" : "Add task";
        _primary = WorkspaceUi.Identify(Ui.Primary(primary, () => Finish(CheckChoice.Corrected), "Enter"), "text-check-correct", primary);
        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = WorkspaceUi.Side };
        buttons.Children.Add(_primary);
        if (corrected > 0)
        {
            string asTyped = _saving ? "Save as typed" : "Add as typed";
            buttons.Children.Add(Spaced(WorkspaceUi.Identify(Ui.Btn(asTyped, () => Finish(CheckChoice.AsTyped), "Shift+Enter"), "text-check-as-typed", asTyped)));
        }
        buttons.Children.Add(Spaced(WorkspaceUi.Identify(Ui.Btn("Keep editing", () => Finish(CheckChoice.KeepEditing), "Esc"), "text-check-keep-editing", "Keep editing")));
        Children.Add(buttons);
        var keys = Ui.Sub(corrected > 0 ? "Enter corrects · Shift+Enter keeps what you typed · Esc goes back to editing" : "Enter adds it as it is · Esc goes back to editing");
        keys.Margin = new Thickness(0, 6, 0, 0);
        Children.Add(keys);
    }

    private static FrameworkElement Spaced(FrameworkElement element) { element.Margin = new Thickness(8, 0, 0, 0); return element; }

    private static Grid Line(string label, TextBlock text, string id)
    {
        var name = Ui.Sub(label);
        name.Margin = new Thickness(0, 2, 12, 0);
        var line = Ui.Columns("150,*", name, WorkspaceUi.Identify(text, id, label));
        line.Margin = new Thickness(0, 8, 0, 0);
        return line;
    }

    /// <summary>The words in runs: a finding is underlined in its kind's colour, a correction sits on green.</summary>
    private static TextBlock Runs(IReadOnlyList<CheckedPart> parts, bool marks)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15 };
        foreach (var part in parts)
        {
            var run = new Run(part.Text);
            if (part.Changed)
            {
                run.Background = Ui.Res("SuccessSoftBrush");
                run.Foreground = Ui.Res("SuccessBrush");
                run.FontWeight = FontWeights.SemiBold;
            }
            else if (marks && part.Kind is { } kind) run.TextDecorations = Underline(kind);
            block.Inlines.Add(run);
        }
        return block;
    }

    internal static Brush KindBrush(IssueKind kind) => Ui.Res(kind switch
    {
        IssueKind.Spelling => "DangerBrush", IssueKind.Grammar => "BlueBrush", _ => "AmberBrush",
    });

    private static Brush KindSoft(IssueKind kind) => Ui.Res(kind switch
    {
        IssueKind.Spelling => "DangerSoftBrush", IssueKind.Grammar => "BlueSoftBrush", _ => "AmberSoftBrush",
    });

    /// <summary>Spelling: a thick line. Grammar: a dashed line. Not in the dictionary: a dotted line. Colour is not the only sign.</summary>
    private static TextDecorationCollection Underline(IssueKind kind)
    {
        var pen = new Pen(KindBrush(kind), kind == IssueKind.Spelling ? 2 : 1.6);
        if (kind == IssueKind.Grammar) pen.DashStyle = new DashStyle(new double[] { 4, 2 }, 0);
        if (kind == IssueKind.Unknown) pen.DashStyle = new DashStyle(new double[] { 1, 2 }, 0);
        return new TextDecorationCollection
        {
            new TextDecoration { Location = TextDecorationLocation.Underline, Pen = pen, PenThicknessUnit = TextDecorationUnit.Pixel, PenOffset = 2 },
        };
    }

    private Border Row(int field, int row, TextIssue issue)
    {
        string id = $"{field}-{row}";
        var line = new WrapPanel();
        void Add(FrameworkElement element)
        {
            element.Margin = new Thickness(0, 0, 8, 0);
            element.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(element);
        }
        Add(Ui.Pill(TextCheck.KindLabel(issue.Kind), KindBrush(issue.Kind), KindSoft(issue.Kind), 12));
        _words.TryGetValue(issue.Word.Length == 0 ? "\0" : issue.Word, out var answered);
        if (issue.HasFix)
        {
            var from = Ui.Text(issue.From, 14, color: Ui.Res("InkSubtleBrush"), wrap: false);
            from.TextDecorations = TextDecorations.Strikethrough;
            Add(from);
            Add(Ui.Text("→", 14, wrap: false));
            Add(Ui.Text(issue.To, 14, FontWeights.SemiBold, wrap: false));
        }
        else Add(Ui.Text(issue.Word, 14, FontWeights.SemiBold, wrap: false));

        if (answered != null)
        {
            string said = answered == "saved" ? "Saved to your personal dictionary" : "Ignored this time";
            Add(WorkspaceUi.Identify(Ui.Text(said, 13, FontWeights.SemiBold, Ui.Res(answered == "saved" ? "SuccessBrush" : "InkSubtleBrush"), wrap: false),
                $"text-check-word-state-{id}", said));
            Add(WorkspaceUi.Identify(Ui.Btn("Undo", () => Answer(issue.Word, null)), $"text-check-word-undo-{id}", "Undo for " + issue.Word));
        }
        else
        {
            if (issue.HasFix)
            {
                bool use = !_kept.Contains((field, issue));
                var correct = use ? Ui.Primary("Correct", () => { }) : Ui.Btn("Correct", () => { _kept.Remove((field, issue)); Build(); FocusPrimary(); });
                var keep = use ? Ui.Btn("Keep mine", () => { _kept.Add((field, issue)); Build(); FocusPrimary(); }) : Ui.Primary("Keep mine", () => { });
                Add(WorkspaceUi.Identify(correct, $"text-check-use-{id}", $"Correct {issue.From} to {issue.To}"));
                Add(WorkspaceUi.Identify(keep, $"text-check-keep-{id}", "Keep " + issue.From));
                System.Windows.Automation.AutomationProperties.SetHelpText(use ? correct : keep, "Selected");
            }
            if (issue.Word.Length > 0 && PersonalWords.IsValid(issue.Word))
                Add(WorkspaceUi.Identify(Ui.Btn("Add to my dictionary", () => Answer(issue.Word, "saved")), $"text-check-learn-{id}", $"Add {issue.Word} to my dictionary"));
            if (!issue.HasFix)
                Add(WorkspaceUi.Identify(Ui.Btn("Ignore once", () => Answer(issue.Word, "ignored")), $"text-check-ignore-{id}", "Ignore " + issue.Word + " once"));
            if (issue.HasFix && issue.Why is not (TextCheck.WhySpelling or TextCheck.WhyUnknown)) Add(Ui.Sub(issue.Why));
        }
        return WorkspaceUi.Identify(new Border
        {
            BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0), Child = line,
        }, $"text-check-row-{id}", TextCheck.KindLabel(issue.Kind) + ": " + issue.From);
    }

    /// <summary>Saves the word to the personal dictionary at once, ignores it this time, or takes either back.</summary>
    private void Answer(string word, string? answer)
    {
        var state = AppState.Current;
        bool wasSaved = _words.TryGetValue(word, out var before) && before == "saved";
        if (answer == null) _words.Remove(word); else _words[word] = answer;
        if (answer == "saved") state.UpdateSettingsQuiet(s => s with { PersonalDictionary = PersonalWords.Add(s.PersonalDictionary, word) });
        else if (wasSaved) state.UpdateSettingsQuiet(s => s with { PersonalDictionary = PersonalWords.Remove(s.PersonalDictionary, word) });
        Build();
        FocusPrimary();
    }
}

/// <summary>
/// The popup of the check for quick add. It is a popup every time: after Keep editing, Esc or the window's ✕ the
/// typed words stay in the quick-add box, and the next Add opens this popup again.
/// </summary>
public sealed class TextCheckWindow : Window
{
    private TextCheckOutcome? _outcome;

    private TextCheckWindow(TextCheckResult result, Action<TextCheckOutcome> done)
    {
        Title = "Check before adding";
        Width = 660; SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height - 80;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false; FontSize = 14; Theme.Dress(this);
        if (Application.Current.MainWindow is { IsVisible: true } owner && owner != this) Owner = owner;
        WorkspaceUi.Identify(this, "text-check-window", "Check before adding");
        var panel = new TextCheckPanel(new[] { new CheckedField("Task", result) }, saving: false, outcome => { _outcome = outcome; Close(); })
        { Margin = new Thickness(20, 16, 20, 18) };
        Check = panel;
        Content = Ui.Scroll(panel);
        PreviewKeyDown += (_, e) => { if (panel.HandleKey(e.Key, Keyboard.Modifiers)) e.Handled = true; };
        ContentRendered += (_, _) => panel.FocusPrimary();
        // Closing by ✕ or Alt+F4 is Keep editing: nothing is added.
        Closed += (_, _) => done(_outcome ?? new TextCheckOutcome(CheckChoice.KeepEditing, new[] { result.Text }, 0));
    }

    internal TextCheckPanel Check { get; }

    /// <summary>Opens the popup over the main window and reports the answer once, when it closes.</summary>
    public static void Open(TextCheckResult result, Action<TextCheckOutcome> done)
    {
        var window = new TextCheckWindow(result, done);
        if (App.IsSmokeTest) window.Show(); else window.ShowDialog();
    }
}
