using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Security;

namespace Cheque.App;

// Adds an accountant, or gives an existing user a new temporary password
public partial class UserEditWindow : Window
{
    private readonly UserAccount? _user;      // null = add a new accountant
    private bool _signInTouched;              // the sign-in name was typed by hand, so it is not suggested any more

    public string? Result { get; private set; }   // the name of the person added

    public UserEditWindow(UserAccount? user)
    {
        InitializeComponent();
        _user = user;

        if (user != null)
        {
            Title = "Temporary password";
            HeadingText.Text = $"New temporary password for {user.DisplayName}";
            SubText.Text = "Use this when they forgot their password. They choose their own password the next time they sign in.";
            NamePanel.Visibility = Visibility.Collapsed;
            SaveButton.Content = "Save temporary password";
        }

        Loaded += (_, _) =>
        {
            if (user == null) DisplayBox.Focus(); else Pw1.FocusInput();
            Validate();
        };
    }

    // The sign-in name is suggested from the first name, until it is typed by hand
    private void Display_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_signInTouched)
        {
            var first = (DisplayBox.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")
                        .ToLowerInvariant();
            SignInBox.Text = new string(first.Where(char.IsAsciiLetterOrDigit).ToArray());
            _signInTouched = false;
        }
        Validate();
    }

    private void SignIn_Changed(object sender, TextChangedEventArgs e)
    {
        if (SignInBox.IsKeyboardFocusWithin) _signInTouched = true;
        Validate();
    }

    private void Field_Changed(object? sender, EventArgs e) => Validate();

    private bool Validate()
    {
        if (RuleLength == null || SaveButton == null) return false;
        var longEnough = Pw1.Password.Length >= 10;
        var match = Pw1.Password.Length > 0 && Pw1.Password == Pw2.Password;
        UiHelpers.SetRule(RuleLength, longEnough, "At least 10 characters");
        UiHelpers.SetRule(RuleMatch, match, "The two passwords match");

        var ok = longEnough && match && (_user != null || (DisplayBox.Text.Trim().Length > 0 && SignInBox.Text.Trim().Length > 0));
        SaveButton.IsEnabled = ok;
        return ok;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (!Validate()) return;
        var master = Session.MasterKey;
        if (master == null) { ShowError("Please sign in again."); return; }

        try
        {
            if (_user == null)
            {
                var added = KeyVault.AddAccountant(AppPaths.KeyFile, SignInBox.Text, DisplayBox.Text, Pw1.Password, master);
                UsersPage.Audit("USER_ADDED", $"{added.DisplayName} ({added.Name}) as accountant");
                Result = added.DisplayName;
            }
            else
            {
                KeyVault.ResetPassword(AppPaths.KeyFile, _user.Name, Pw1.Password, master);
                UsersPage.Audit("USER_PASSWORD_RESET", $"{_user.DisplayName} ({_user.Name})");
                Result = _user.DisplayName;
            }
            DialogResult = true;
        }
        catch (ArgumentException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
