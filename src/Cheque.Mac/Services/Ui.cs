using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Cheque.Mac;

public static class Ui
{
    // Shows a window on its own (no owner) and waits until it is closed
    public static Task ShowAsync(Window window)
    {
        var done = new TaskCompletionSource();
        window.Closed += (_, _) => done.TrySetResult();
        window.Show();
        window.Activate();
        return done.Task;
    }

    public static string Version
        => typeof(Ui).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";
}

// A simple message window (Avalonia has no built-in message box). Returns true for OK / Yes.
public static class Dialogs
{
    public static Task<bool> Info(Window? owner, string text, string title = "Cheque System")
        => Show(owner, text, title, "OK", null, false);

    public static Task<bool> Warn(Window? owner, string text, string title = "Cheque System")
        => Show(owner, text, title, "OK", null, true);

    public static Task<bool> YesNo(Window? owner, string text, string title = "Cheque System", bool warning = false)
        => Show(owner, text, title, "Yes", "No", warning);

    public static async Task<bool> Show(Window? owner, string text, string title, string okText, string? cancelText, bool warning)
    {
        var result = false;
        var window = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = owner == null
        };

        var ok = new Button { Content = okText, IsDefault = true, MinWidth = 90 };
        ok.Classes.Add("primary");
        ok.Click += (_, _) => { result = true; window.Close(); };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        if (cancelText != null)
        {
            var cancel = new Button { Content = cancelText, IsCancel = true, MinWidth = 90 };
            cancel.Classes.Add("secondary");
            cancel.Click += (_, _) => window.Close();
            buttons.Children.Add(cancel);
            // The safe answer comes first for a warning: "No" gets the Return key
            if (warning) { ok.IsDefault = false; cancel.IsDefault = true; }
        }
        buttons.Children.Add(ok);

        window.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 20,
            Children =
            {
                new TextBlock
                {
                    Text = text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = warning ? (IBrush)Brush.Parse("#93370D") : (IBrush)Brush.Parse("#1D2939")
                },
                buttons
            }
        };

        if (owner != null) await window.ShowDialog(owner);
        else await Ui.ShowAsync(window);
        return result;
    }
}
