using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>Design 12.3 C: the keyboard shortcut sheet, opened with ? on the Tasks page.</summary>
public sealed class ShortcutSheetWindow : Window
{
    public static void Open()
    {
        // One sheet at a time: ? again brings the open one to the front.
        if (Application.Current.Windows.OfType<ShortcutSheetWindow>().FirstOrDefault() is { } open) { open.Activate(); return; }
        var sheet = new ShortcutSheetWindow();
        if (App.IsSmokeTest) sheet.Show(); else sheet.ShowDialog();
    }

    private ShortcutSheetWindow()
    {
        Title = TaskShortcuts.Title; Width = 460; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false; FontSize = 14; Theme.Dress(this);
        if (Application.Current.MainWindow is { IsVisible: true } owner && owner != this) Owner = owner;

        var head = new Border
        {
            Background = Ui.Res("AccentSoftBrush"), Padding = new Thickness(20, 12, 20, 12),
            Child = Ui.Text(TaskShortcuts.Title, 17, FontWeights.SemiBold, Ui.Res("AccentInkBrush")),
        };
        var grid = new Grid { Margin = new Thickness(20, 12, 20, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        foreach (var entry in TaskShortcuts.Sheet)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var keys = new Border
            {
                Background = Ui.Res("SurfaceBrush"), BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 3, 14, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = Ui.Text(entry.Keys, 13, FontWeights.Bold, wrap: false),
            };
            var what = Ui.Text(entry.What, 14);
            what.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(keys, row); Grid.SetRow(what, row);
            Grid.SetColumn(what, 1);
            grid.Children.Add(WorkspaceUi.Identify(keys, "shortcut-keys-" + row, entry.Keys));
            grid.Children.Add(what);
            row++;
        }
        var about = Ui.Sub(TaskShortcuts.About);
        about.TextWrapping = TextWrapping.Wrap;
        about.Margin = new Thickness(20, 6, 20, 8);
        var close = WorkspaceUi.Identify(Ui.Primary("Close", Close), "shortcut-sheet-close", "Close");
        close.Margin = new Thickness(20, 4, 20, 16);
        close.HorizontalAlignment = WorkspaceUi.Side;
        Content = Ui.Stack(head, grid, about, close);
        KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter) { Close(); e.Handled = true; } };
        WorkspaceUi.Identify(this, "shortcut-sheet", TaskShortcuts.Title);
    }
}
