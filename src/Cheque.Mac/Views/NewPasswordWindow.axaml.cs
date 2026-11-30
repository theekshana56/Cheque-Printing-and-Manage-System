using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Cheque.Mac.Views;

public partial class NewPasswordWindow : Window
{
    // The chosen password, or null when cancelled
    public string? NewPassword { get; private set; }

    public NewPasswordWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Pw1.Focus();
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        var a = Pw1.Text ?? "";
        var b = Pw2.Text ?? "";
        string? problem = a.Length < 10 ? "Use at least 10 characters."
                        : a != b ? "The two passwords are not the same."
                        : null;
        if (problem != null)
        {
            ErrorText.Text = problem;
            ErrorText.IsVisible = true;
            return;
        }
        NewPassword = a;
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
