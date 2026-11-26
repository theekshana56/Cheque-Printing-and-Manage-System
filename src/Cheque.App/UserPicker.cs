using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Security;

namespace Cheque.App;

// The "Admin | Accountant" choice on the sign-in and forgot-password screens.
// With more than one accountant, a list of their names appears under it.
internal sealed class UserPicker
{
    private readonly RadioButton _admin;
    private readonly RadioButton _accountant;
    private readonly FrameworkElement _namePanel;
    private readonly ComboBox _names;
    private readonly UserAccount? _adminUser;
    private readonly List<UserAccount> _accountants;

    // last: the sign-in name used last time on this PC, or null to keep the screen's own default
    public UserPicker(RadioButton admin, RadioButton accountant, FrameworkElement namePanel, ComboBox names, string? last)
    {
        _admin = admin;
        _accountant = accountant;
        _namePanel = namePanel;
        _names = names;

        var users = KeyVault.ListUsers(AppPaths.KeyFile);
        _adminUser = users.FirstOrDefault(u => u.IsAdmin);
        _accountants = users.Where(u => !u.IsAdmin).ToList();
        _names.ItemsSource = _accountants;

        if (_accountants.Count == 0)
        {
            _accountant.IsEnabled = false;
            _accountant.ToolTip = "No accountants yet. The Admin adds them in Users.";
            _admin.IsChecked = true;
        }
        else
        {
            _names.SelectedItem = _accountants.FirstOrDefault(u => u.Name == last) ?? _accountants[0];
            if (last != null && last == _adminUser?.Name) _admin.IsChecked = true;
            else if (last != null && _accountants.Any(u => u.Name == last)) _accountant.IsChecked = true;
        }
        Refresh();
    }

    // The list of names shows only for an accountant, and only when there is more than one
    public void Refresh()
        => _namePanel.Visibility = _accountant.IsChecked == true && _accountants.Count > 1
            ? Visibility.Visible : Visibility.Collapsed;

    public UserAccount? Selected => _admin.IsChecked == true ? _adminUser : _names.SelectedItem as UserAccount;
}
