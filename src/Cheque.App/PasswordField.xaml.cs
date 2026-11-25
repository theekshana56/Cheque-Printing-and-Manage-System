using System.Windows;
using System.Windows.Controls;

namespace Cheque.App;

public partial class PasswordField : UserControl
{
    private bool _syncing;
    public event EventHandler? PasswordChanged;

    public PasswordField() { InitializeComponent(); }

    public string Password
    {
        get => Hidden.Password;
        set => Hidden.Password = value;
    }

    public void Clear() { Hidden.Clear(); Visible.Clear(); }

    public void FocusInput()
    {
        if (Visible.Visibility == Visibility.Visible) Visible.Focus(); else Hidden.Focus();
    }

    private void Hidden_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true; Visible.Text = Hidden.Password; _syncing = false;
        PasswordChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Visible_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true; Hidden.Password = Visible.Text; _syncing = false;
        PasswordChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowHide_Click(object sender, RoutedEventArgs e)
    {
        var show = Visible.Visibility != Visibility.Visible;
        Visible.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Hidden.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ShowHideButton.Content = show ? "Hide" : "Show";
        FocusInput();
    }
}