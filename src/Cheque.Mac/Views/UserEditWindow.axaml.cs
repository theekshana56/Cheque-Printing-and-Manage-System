using Avalonia.Controls;
using Avalonia.Interactivity;
using Cheque.Security;

namespace Cheque.Mac.Views;

// Adds an accountant, or gives an existing user a new temporary password
public partial class UserEditWindow : Window
{
    private readonly UserAccount? _user;       // null = add a new accountant
    private bool _signInTouched;               // the sign-in name was typed by hand
    private bool _settingSignIn;

    public string? Result { get; private set; }

    public UserEditWindow() : this(null) { }

    public UserEditWindow(UserAccount? user)
    {
        InitializeComponent();
        _user = user;
        if (user != null)
        {
            Title = "Temporary password";
            HeadingText.Text = $"New temporary password for {user.DisplayName}";
            SubText.Text = "Use this when they forgot their password. They choose their own password the next time they sign in.";
            NamePanel.IsVisible = false;
            SaveButton.Content = "Save temporary password";
        }
        Opened += (_, _) =>
        {
            if (user == null) DisplayBox.Focus(); else Pw1.Focus();
            Validate();
        };
    }

    // The sign-in name is suggested from the first name, until it is typed by hand
    private void Display_Changed(object? sender, TextChangedEventArgs e)
    {
        if (!_signInTouched)
        {
            var first = ((DisplayBox.Text ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")
                        .ToLowerInvariant();
            _settingSignIn = true;
            SignInBox.Text = new string(first.Where(char.IsAsciiLetterOrDigit).ToArray());
            _settingSignIn = false;
        }
        Validate();
    }

    private void SignIn_Changed(object? sender, TextChangedEventArgs e)
    {
        if (!_settingSignIn && SignInBox.IsFocused) _signInTouched = true;
        Validate();
    }

    private void Field_Changed(object? sender, TextChangedEventArgs e) => Validate();

    private bool Validate()
    {
        var pw1 = Pw1.Text ?? "";
        var longEnough = pw1.Length >= 10;
        var match = pw1.Length > 0 && pw1 == (Pw2.Text ?? "");
        PasswordRules.Set(RuleLength, longEnough, "At least 10 characters");
        PasswordRules.Set(RuleMatch, match, "The two passwords match");
        var ok = longEnough && match &&
                 (_user != null || ((DisplayBox.Text ?? "").Trim().Length > 0 && (SignInBox.Text ?? "").Trim().Length > 0));
        SaveButton.IsEnabled = ok;
        return ok;
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "⚠  " + message;
        ErrorBanner.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        ErrorBanner.IsVisible = false;
        if (!Validate()) return;
        try
        {
            if (_user == null)
            {
                var added = Accounts.Add(SignInBox.Text ?? "", DisplayBox.Text ?? "", Pw1.Text ?? "");
                Db.Audit("USER_ADDED", $"{added.DisplayName} ({added.Name}) as accountant");
                Result = added.DisplayName;
            }
            else
            {
                Accounts.ResetPassword(_user.Name, Pw1.Text ?? "");
                Db.Audit("USER_PASSWORD_RESET", $"{_user.DisplayName} ({_user.Name})");
                Result = _user.DisplayName;
            }
            Close();
        }
        catch (Exception ex) when (ex is ArgumentException or Cheque.Data.Remote.ServerException) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save: " + ex.Message); }
    }
}
