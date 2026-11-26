using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Cheque.App;

// One notice in the corner of the screen. It does not take the keyboard away from what the person is typing,
// and closes itself after a while unless the mouse is on it.
public partial class ToastWindow : Window
{
    private readonly Action? _action;
    private readonly DispatcherTimer _timer;

    public string? Key { get; }

    public ToastWindow(string icon, string title, string body, string? actionText, Action? action,
                       string? key = null, bool warning = false, int seconds = 20)
    {
        InitializeComponent();
        Key = key;
        _action = action;

        IconText.Text = icon;
        TitleText.Text = title;
        BodyText.Text = body;
        BodyText.Visibility = string.IsNullOrWhiteSpace(body) ? Visibility.Collapsed : Visibility.Visible;

        if (actionText == null)
        {
            ActionButton.Visibility = Visibility.Collapsed;
            LaterButton.Content = "OK";
            LaterButton.Margin = new Thickness(-8, 0, 0, 0);
        }
        else ActionButton.Content = actionText;

        if (warning)
        {
            IconCircle.Background = new SolidColorBrush(Color.FromRgb(0xFE, 0xF0, 0xC7));
            IconText.Foreground = new SolidColorBrush(Color.FromRgb(0xB5, 0x47, 0x08));
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _timer.Tick += (_, _) =>
        {
            if (IsMouseOver) return;          // still being read
            FadeOut();
        };

        Loaded += (_, _) =>
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            _timer.Start();
        };
        Closed += (_, _) => _timer.Stop();
    }

    private bool _closing;

    public void FadeOut()
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        FadeOut();
        try { _action?.Invoke(); }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Cheque System", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => FadeOut();
}
