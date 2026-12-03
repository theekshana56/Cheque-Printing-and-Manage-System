using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// The Admin makes and changes user roles (like "Set Up Users and Roles" in QuickBooks)
public partial class RolesWindow : Window
{
    private readonly RoleService _service = AppDb.Roles();
    private readonly Dictionary<string, CheckBox> _boxes = new();
    private List<UserRole> _roles = new();
    private UserRole? _current;           // the role shown on the right (Id 0 = a new one, not saved yet)
    private bool _loading;
    private bool _changed;

    public RolesWindow()
    {
        InitializeComponent();

        // One tick box per permission, grouped by area
        foreach (var area in Permissions.Areas)
        {
            PermissionPanel.Children.Add(new TextBlock
            {
                Text = area, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 2)
            });
            foreach (var p in Permissions.All.Where(p => p.Area == area))
            {
                var box = new CheckBox
                {
                    Margin = new Thickness(0, 4, 0, 0),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = p.Label },
                            new TextBlock { Text = p.Detail, FontSize = 12, Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush"), TextWrapping = TextWrapping.Wrap }
                        }
                    }
                };
                box.Checked += Edit_Changed;
                box.Unchecked += Edit_Changed;
                _boxes[p.Key] = box;
                PermissionPanel.Children.Add(box);
            }
        }
        Reload(null);
    }

    private void ShowError(string message)
    {
        ErrorMessage.Text = "\u26A0  " + message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void Reload(long? select)
    {
        try { _roles = _service.List(); }
        catch (Exception ex) { ShowError("Could not read the roles: " + ex.Message); return; }
        _loading = true;
        RoleList.ItemsSource = _roles;
        _loading = false;
        var pick = _roles.FirstOrDefault(r => r.Id == select) ?? _roles.FirstOrDefault();
        RoleList.SelectedItem = pick;
        Show(pick);
    }

    private void Show(UserRole? role)
    {
        _current = role;
        ErrorBanner.Visibility = Visibility.Collapsed;
        _loading = true;
        var standard = role?.IsAccountant == true;      // new users get this one; it can be changed, not deleted
        var fixedRole = false;
        NameBox.Text = role?.Name ?? "";
        DescriptionBox.Text = role?.Description ?? "";
        LimitBox.Text = role?.MaxAmountCents is long c ? Money.Format(c) : "";
        foreach (var (key, box) in _boxes)
        {
            box.IsChecked = role?.Permissions.Contains(key) == true;
            box.IsEnabled = role != null && !fixedRole;
        }
        NameBox.IsEnabled = DescriptionBox.IsEnabled = LimitBox.IsEnabled = role != null && !fixedRole;
        FixedNote.Visibility = standard ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = role != null && !fixedRole;
        DeleteButton.Visibility = role != null && role.Id != 0 && !role.IsBuiltIn ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        _changed = false;
    }

    private void Edit_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading) _changed = true;
    }

    // Leaving a role with changes not saved: ask first
    private bool MayLeave()
    {
        if (!_changed) return true;
        return MessageBox.Show(this, "The changes to this role are not saved. Leave them?", "User roles",
                               MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private void RoleList_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || RoleList.SelectedItem is not UserRole role || role == _current) return;
        if (!MayLeave())
        {
            _loading = true;
            RoleList.SelectedItem = _roles.FirstOrDefault(r => r.Id == _current?.Id);
            _loading = false;
            return;
        }
        Show(role);
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!MayLeave()) return;
        RoleList.SelectedItem = null;
        Show(new UserRole { Name = "" });
        NameBox.Focus();
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_current == null || !MayLeave()) return;
        var copy = new UserRole
        {
            Name = (_current.Name + " (copy)").Length <= RoleService.MaxNameLength ? _current.Name + " (copy)" : "",
            Description = _current.Description,
            Permissions = _current.Permissions.ToHashSet(),
            MaxAmountCents = _current.MaxAmountCents
        };
        RoleList.SelectedItem = null;
        Show(copy);
        _changed = true;
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        if (_current == null) return;

        long? limit = null;
        if (LimitBox.Text.Trim().Length > 0)
        {
            if (!Money.TryParseCents(LimitBox.Text, out var cents))
            {
                ShowError("Type the largest amount like 500,000.00, or leave it empty for no limit.");
                return;
            }
            limit = cents;
        }

        var role = new UserRole
        {
            Id = _current.Id,
            Name = NameBox.Text,
            Description = DescriptionBox.Text,
            Permissions = _boxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key).ToHashSet(),
            MaxAmountCents = limit
        };
        try
        {
            var id = _service.Save(role);
            _changed = false;
            Reload(id);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save the role: " + ex.Message); }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_current is not { Id: > 0, IsBuiltIn: false } role) return;
        if (MessageBox.Show(this, $"Delete the role \"{role.Name}\"?", "User roles", MessageBoxButton.YesNo,
                            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            _service.Delete(role.Id);
            _changed = false;
            Reload(null);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not delete the role: " + ex.Message); }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!MayLeave()) e.Cancel = true;
        base.OnClosing(e);
    }
}
