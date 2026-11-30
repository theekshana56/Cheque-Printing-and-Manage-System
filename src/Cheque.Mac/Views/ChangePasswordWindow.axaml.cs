using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Security;

namespace Cheque.Mac.Views;

// A person changes their own password (the current one must be right)
public partial class ChangePasswordWindow : Window
{
    public bool Changed { get; private set; }

    public ChangePasswordWindow()
    {
        InitializeComponent();
        WhoText.Text = $"Signed in as {Session.DisplayName} ({Session.UserName}). Choose a new password that only you know.";
        Opened += (_, _) => { OldPw.Focus(); Validate(); };
    }

    private string Old => OldPw.Text ?? "";
    private string New1 => Pw1.Text ?? "";
    private string New2 => Pw2.Text ?? "";

    private bool Validate()
    {
        var longEnough = New1.Length >= 10;
        var match = New1.Length > 0 && New1 == New2;
        var different = New1.Length > 0 && New1 != Old;
        PasswordRules.Set(RuleLength, longEnough, "At least 10 characters");
        PasswordRules.Set(RuleMatch, match, "The two new passwords match");
        PasswordRules.Set(RuleDifferent, different, "Different from the current password");
        return Old.Length > 0 && longEnough && match && different;
    }

    private void Field_Changed(object? sender, TextChangedEventArgs e) => SaveButton.IsEnabled = Validate();

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (!Validate()) return;
        ErrorBanner.IsVisible = false;
        var (current, next) = (Old, New1);

        SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        SaveButton.Content = "Changing…";
        try
        {
            var ok = await Task.Run(() =>
            {
                if (!Accounts.ChangeOwnPassword(current, next)) return false;
                Db.Audit("PASSWORD_CHANGED");
                return true;
            });
            if (!ok)
            {
                ShowError("The current password is not correct.");
                OldPw.Text = "";
                OldPw.Focus();
                return;
            }
            Changed = true;
            await Dialogs.Info(this, "Your password has been changed. Use the new one next time you sign in.");
            Close();
        }
        catch (Exception ex) { ShowError("Could not change the password: " + ex.Message); }
        finally
        {
            SaveButton.Content = "Change password";
            CancelButton.IsEnabled = true;
            SaveButton.IsEnabled = Validate();
        }
    }
}
