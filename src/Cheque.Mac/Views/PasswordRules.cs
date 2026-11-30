using Avalonia.Controls;
using Avalonia.Media;

namespace Cheque.Mac.Views;

// The little ✓ / ○ lines under password boxes
public static class PasswordRules
{
    private static readonly IBrush Ok = new SolidColorBrush(Color.Parse("#027A48"));
    private static readonly IBrush Waiting = new SolidColorBrush(Color.Parse("#667085"));

    public static void Set(TextBlock line, bool ok, string text)
    {
        line.Text = (ok ? "✓  " : "○  ") + text;
        line.Foreground = ok ? Ok : Waiting;
    }
}
