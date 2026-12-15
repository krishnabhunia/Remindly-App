using System.Windows;
using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;
using Remindly.Core.Updates;

namespace Remindly.App.Views;

/// <summary>
/// Design A: About as its own page in the navigation (round 3, step 5) — the version, the update controls that
/// were in Settings → Updates, the release notes, the Info window and the GitHub page.
/// </summary>
public sealed class AboutView : ScrollViewer, IPage
{
    public const string Description = "The Windows companion of the Remindly Android app: Tasks · Learn · Calls ⇄ Buy (lists) · Shops · Products. " +
        "Geofenced arrivals, call-log detection and maps stay on the phone; Account & Sync is available on Windows.";

    private readonly StackPanel _root = new() { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly UpdatesPanel _updates = new();

    public AboutView()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = _root;
    }

    /// <summary>The top-right "Update to vx.y.z" button lands here.</summary>
    public Task OpenVersionPickerAsync() => _updates.OpenVersionPickerAsync();

    public void Refresh()
    {
        var main = App.Current.Main;
        if (_updates.Parent is Border holder) holder.Child = null;
        _root.Children.Clear();
        _root.Children.Add(Ui.H1("About"));
        var sub = Ui.Sub("Version, updates and release notes.");
        sub.Margin = new Thickness(0, 2, 0, 12);
        _root.Children.Add(sub);

        var name = Ui.Row(Ui.Text("Remindly for Windows", 17, FontWeights.SemiBold, wrap: false), Shells.BetaChip(main));
        var version = WorkspaceUi.Identify(Ui.Text(main.VersionLabel, 13.5), "about-version", "Installed version");
        var words = Ui.Stack(name, version, Ui.Sub(Description));
        words.Margin = new Thickness(14, 0, 0, 0);
        _root.Children.Add(Card(Ui.Columns("Auto,*", Shells.Logo(46), words)));

        _root.Children.Add(Caption("Updates"));
        _updates.Rebuild(heading: false);
        _root.Children.Add(Card(_updates));

        _root.Children.Add(Caption("This app"));
        var app = new StackPanel();
        app.Children.Add(Line("about-app-info", "Open app info", () => main.OpenInfo(),
            "App info", "This build, what is implemented, what is new and what is under the hood (F1)"));
        app.Children.Add(Line("about-github", "Open GitHub", () => InstallInfo.OpenUrl(UpdateLogic.RepoUrl),
            "Source and issues", UpdateLogic.RepoUrl.Replace("https://", "")));
        app.Children.Add(Line("about-log", "Open log file", () => InstallInfo.OpenUrl(AppPaths.LogFile),
            "Log file", AppPaths.LogFile));
        app.Children.Add(Ui.Sub($"{InstallInfo.ModeLabel} copy · {InstallInfo.ExePath}"));
        _root.Children.Add(Card(app));
    }

    private static TextBlock Caption(string text)
    {
        var t = Ui.Text(text, 16, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 18, 0, 0);
        return t;
    }

    /// <summary>A button on the left with what it opens beside it, so every button of the page starts on one line.</summary>
    private static Grid Line(string id, string button, Action open, string title, string detail)
    {
        var b = WorkspaceUi.Identify(Ui.Btn(button, open), id, button);
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.VerticalAlignment = VerticalAlignment.Center;
        var words = Ui.Stack(Ui.Text(title, 14, FontWeights.SemiBold), Ui.Sub(detail));
        words.Margin = new Thickness(14, 0, 0, 0);
        var row = Ui.Columns("170,*", b, words);
        row.Margin = new Thickness(0, 0, 0, 10);
        return row;
    }

    private static Border Card(UIElement child)
    {
        var c = Ui.Card(child);
        c.Padding = new Thickness(16, 12, 16, 14);
        c.Margin = new Thickness(0, 10, 0, 0);
        return c;
    }
}
