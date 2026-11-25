using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Cheque.Data;
using Cheque.Security;

namespace Cheque.App;

public partial class ChangePasswordWindow : Window
{
    public ChangePasswordWindow()
    {
        InitializeComponent();
        WhoText.Text = $"Signed in as {Session.UserName}. Choose a new password that only you know.";
        Loaded += (_, _) => { OldPw.FocusInput(); Validate(); };
    }

    private bool Validate()
    {
        var longEnough = Pw1.Password.Length >= 10;
        var match = Pw1.Password.Length > 0 && Pw1.Password == Pw2.Password;
        var different = Pw1.Password.Length > 0 && Pw1.Password != OldPw.Password;
        UiHelpers.SetRule(RuleLength, longEnough, "At least 10 characters");
        UiHelpers.SetRule(RuleMatch, match, "The two new passwords match");
        UiHelpers.SetRule(RuleDifferent, different, "Different from the current password");
        return OldPw.Password.Length > 0 && longEnough && match && different;
    }

    private void Field_Changed(object? sender, EventArgs e)
    {
        if (SaveButton != null) SaveButton.IsEnabled = Validate();
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "\u26A0  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void SetBusy(bool busy)
    {
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        SaveButton.Content = busy ? "Changing\u2026" : "Change password";
        SaveButton.IsEnabled = !busy && Validate();
        CancelButton.IsEnabled = !busy;
        OldPw.IsEnabled = !busy; Pw1.IsEnabled = !busy; Pw2.IsEnabled = !busy;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        var user = Session.UserName;
        var current = OldPw.Password;
        var next = Pw1.Password;

        SetBusy(true);
        try
        {
            var ok = await Task.Run(() =>
            {
                if (!KeyVault.ChangePassword(AppPaths.KeyFile, user, current, next)) return false;
                DatabaseSetup.Audit(AppPaths.DbFile, Session.KeyHex, user, "PASSWORD_CHANGED");
                return true;
            });

            if (!ok)
            {
                ShowError("The current password is not correct.");
                return;
            }

            MessageBox.Show(this, "Your password has been changed. Use the new one next time you sign in.",
                            "Cheque System", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex) { ShowError("Could not change the password: " + ex.Message); }
        finally { SetBusy(false); }
    }
}