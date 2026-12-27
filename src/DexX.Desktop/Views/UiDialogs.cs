using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DexX.Desktop.Views;

internal static class UiDialogs
{
    public static async Task ShowMessageAsync(Control owner, string title, string message)
    {
        var win = TopLevel.GetTopLevel(owner) as Window;
        var dlg = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Padding = new Thickness(18)
        };

        var okBtn = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 80 };
        okBtn.Classes.Add("primary");
        okBtn.Click += (_, _) => dlg.Close();

        dlg.Content = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                okBtn
            }
        };

        if (win is not null)
            await dlg.ShowDialog(win);
        else
            dlg.Show();
    }

    public static async Task<bool> ConfirmAsync(Control owner, string title, string message, string confirmLabel = "Continue")
    {
        var win = TopLevel.GetTopLevel(owner) as Window;
        var result = false;
        var dlg = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Padding = new Thickness(18)
        };

        var cancelBtn = new Button { Content = "Cancel", MinWidth = 80 };
        cancelBtn.Classes.Add("secondary");
        cancelBtn.Click += (_, _) => dlg.Close();

        var yesBtn = new Button { Content = confirmLabel, MinWidth = 90 };
        yesBtn.Classes.Add("danger");
        yesBtn.Click += (_, _) => { result = true; dlg.Close(); };

        dlg.Content = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancelBtn, yesBtn }
                }
            }
        };

        if (win is not null)
            await dlg.ShowDialog(win);
        return result;
    }
}
