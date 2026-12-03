using System.Windows;
using Cheque.Core;

namespace Cheque.App;

// What the person signed in may do, from their user role. The Admin may always do everything.
public static class Perms
{
    public static bool Can(string permission) => Session.IsAdmin || Session.Access.Allows(permission);

    public static Visibility Show(string permission) => Can(permission) ? Visibility.Visible : Visibility.Collapsed;

    // True when allowed; otherwise says why (and who to ask) and returns false
    public static bool Check(string permission, DependencyObject? from = null)
    {
        if (Can(permission)) return true;
        var owner = (from == null ? null : Window.GetWindow(from)) ?? Application.Current?.MainWindow;
        var text = UserAccess.NotAllowed(Session.Access.RoleName, permission);
        if (owner != null) MessageBox.Show(owner, text, "Not allowed", MessageBoxButton.OK, MessageBoxImage.Information);
        else MessageBox.Show(text, "Not allowed", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    // The role's amount limit for writing a cheque (null = fine)
    public static string? AmountProblem(long cents) => Session.IsAdmin ? null : Session.Access.AmountProblem(cents);

    // The name shown for the person signed in: Admin, or their role
    public static string RoleName => Session.IsAdmin ? "Admin" : Session.Access.RoleName;
}
