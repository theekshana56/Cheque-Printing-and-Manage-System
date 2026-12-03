using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.Mac.Views;

// The Admin makes and changes user roles (like "Set Up Users and Roles" in QuickBooks). Built in code: a plain form.
public class RolesWindow : Window
{
    private readonly RoleService _service = Db.Roles();
    private readonly Dictionary<string, CheckBox> _boxes = new();
    private readonly ListBox _list = new();
    private readonly TextBox _name = new() { MaxLength = 40 };
    private readonly TextBox _description = new() { MaxLength = 200, TextWrapping = TextWrapping.Wrap, Height = 56 };
    private readonly TextBox _limit = new() { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Watermark = "No limit" };
    private readonly TextBlock _fixedNote = new()
    {
        TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 0, 0, 8),
        Text = "This is the standard role: every new user gets it. You can change what it allows (it applies to everyone who has it), but it cannot be deleted."
    };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#B42318"), IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _save = new() { Content = "Save role" };
    private readonly Button _delete = new() { Content = "Delete role", Foreground = Brush.Parse("#B42318") };

    private List<UserRole> _roles = new();
    private UserRole? _current;
    private bool _loading;

    public RolesWindow()
    {
        Title = "User roles";
        Width = 980;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _fixedNote.Classes.Add("hint");
        _save.Classes.Add("primary");
        _delete.Classes.Add("link");
        _save.Click += Save_Click;
        _delete.Click += Delete_Click;

        // Left: the roles
        _list.ItemTemplate = new FuncDataTemplate<UserRole>((r, _) => new StackPanel
        {
            Margin = new Thickness(4, 6),
            Children =
            {
                new TextBlock { Text = r?.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = r?.UsersText, FontSize = 12, Opacity = 0.7 }
            }
        });
        _list.SelectionChanged += (_, _) =>
        {
            if (!_loading && _list.SelectedItem is UserRole role && role != _current) Show(role);
        };

        var newButton = new Button { Content = "+ New role" };
        newButton.Classes.Add("secondary");
        newButton.Click += (_, _) => { _list.SelectedItem = null; Show(new UserRole()); _name.Focus(); };
        var copyButton = new Button { Content = "Copy this role" };
        copyButton.Classes.Add("secondary");
        copyButton.Click += Copy_Click;

        var title = new TextBlock { Text = "User roles" };
        title.Classes.Add("title");
        var hint = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12),
            Text = "A role says what a person may do. Give each user a role on the Users page. The Admin can always do everything."
        };
        hint.Classes.Add("hint");

        var left = new DockPanel();
        var top = new StackPanel { Children = { title, hint } };
        DockPanel.SetDock(top, Dock.Top);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0), Children = { newButton, copyButton } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        left.Children.Add(top);
        left.Children.Add(buttons);
        left.Children.Add(_list);

        // Right: the chosen role
        var form = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        form.Children.Add(_fixedNote);
        form.Children.Add(Label("Role name"));
        form.Children.Add(_name);
        form.Children.Add(Label("What it is for (optional)"));
        form.Children.Add(_description);
        form.Children.Add(new TextBlock { Text = "What this role may do", FontWeight = FontWeight.SemiBold, FontSize = 14, Margin = new Thickness(0, 18, 0, 4) });
        var permHint = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "Everyone can look at the cheques, payees and bank accounts. Tick what this role may also do. Deleting drafts, changing cheque numbers, users, settings and restoring backups stay with the Admin."
        };
        permHint.Classes.Add("hint");
        form.Children.Add(permHint);
        foreach (var area in Permissions.Areas)
        {
            form.Children.Add(new TextBlock { Text = area, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 2) });
            foreach (var p in Permissions.All.Where(p => p.Area == area))
            {
                var box = new CheckBox
                {
                    Margin = new Thickness(0, 2, 0, 0),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = p.Label },
                            new TextBlock { Text = p.Detail, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap }
                        }
                    }
                };
                _boxes[p.Key] = box;
                form.Children.Add(box);
            }
        }
        form.Children.Add(new TextBlock { Text = "Largest cheque this role may write", FontWeight = FontWeight.SemiBold, FontSize = 14, Margin = new Thickness(0, 18, 0, 4) });
        form.Children.Add(_limit);
        var limitHint = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            Text = "For example 500,000.00. Leave it empty for no limit. Cheques above the approval limit still need approving."
        };
        limitHint.Classes.Add("hint");
        form.Children.Add(limitHint);

        var close = new Button { Content = "Close" };
        close.Classes.Add("secondary");
        close.Click += (_, _) => Close();
        var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_delete, Dock.Left);
        DockPanel.SetDock(_save, Dock.Right);
        DockPanel.SetDock(close, Dock.Right);
        close.Margin = new Thickness(0, 0, 10, 0);
        bottom.Children.Add(_delete);
        bottom.Children.Add(_save);
        bottom.Children.Add(close);

        var right = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(_error, Dock.Bottom);
        right.Children.Add(bottom);
        right.Children.Add(_error);
        right.Children.Add(new ScrollViewer { Content = form });

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("300,24,*"), Margin = new Thickness(24) };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;

        Reload(null);
    }

    private static TextBlock Label(string text)
    {
        var t = new TextBlock { Text = text };
        t.Classes.Add("label");
        return t;
    }

    private void ShowError(string message)
    {
        _error.Text = "\u26A0  " + message;
        _error.IsVisible = true;
    }

    private void Reload(long? select)
    {
        try { _roles = _service.List(); }
        catch (Exception ex) { ShowError("Could not read the roles: " + ex.Message); return; }
        _loading = true;
        _list.ItemsSource = _roles;
        var pick = _roles.FirstOrDefault(r => r.Id == select) ?? _roles.FirstOrDefault();
        _list.SelectedItem = pick;
        _loading = false;
        Show(pick);
    }

    private void Show(UserRole? role)
    {
        _current = role;
        _error.IsVisible = false;
        var standard = role?.IsAccountant == true;      // new users get this one; it can be changed, not deleted
        var editable = role != null;
        _name.Text = role?.Name ?? "";
        _description.Text = role?.Description ?? "";
        _limit.Text = role?.MaxAmountCents is long c ? Money.Format(c) : "";
        foreach (var (key, box) in _boxes)
        {
            box.IsChecked = role?.Permissions.Contains(key) == true;
            box.IsEnabled = editable;
        }
        _name.IsEnabled = _description.IsEnabled = _limit.IsEnabled = _save.IsEnabled = editable;
        _fixedNote.IsVisible = standard;
        _delete.IsVisible = role != null && role.Id != 0 && !role.IsBuiltIn;
    }

    private void Copy_Click(object? sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        var name = _current.Name + " (copy)";
        var copy = new UserRole
        {
            Name = name.Length <= RoleService.MaxNameLength ? name : "",
            Description = _current.Description,
            Permissions = _current.Permissions.ToHashSet(),
            MaxAmountCents = _current.MaxAmountCents
        };
        _list.SelectedItem = null;
        Show(copy);
        _name.Focus();
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        _error.IsVisible = false;
        if (_current == null) return;

        long? limit = null;
        if ((_limit.Text ?? "").Trim().Length > 0)
        {
            if (!Money.TryParseCents(_limit.Text ?? "", out var cents))
            {
                ShowError("Type the largest amount like 500,000.00, or leave it empty for no limit.");
                return;
            }
            limit = cents;
        }
        var role = new UserRole
        {
            Id = _current.Id,
            Name = _name.Text ?? "",
            Description = _description.Text,
            Permissions = _boxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key).ToHashSet(),
            MaxAmountCents = limit
        };
        try { Reload(_service.Save(role)); }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not save the role: " + ex.Message); }
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (_current is not { Id: > 0, IsBuiltIn: false } role) return;
        if (!await Dialogs.YesNo(this, $"Delete the role \"{role.Name}\"?", "User roles")) return;
        try
        {
            _service.Delete(role.Id);
            Reload(null);
        }
        catch (InvalidOperationException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError("Could not delete the role: " + ex.Message); }
    }
}
