using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cheque.App;

public static class UiHelpers
{
    public static void SetRule(TextBlock tb, bool ok, string text)
    {
        tb.Text = (ok ? "✓  " : "○  ") + text;
        tb.Foreground = (Brush)Application.Current.FindResource(ok ? "SuccessBrush" : "TextMutedBrush");
    }
}