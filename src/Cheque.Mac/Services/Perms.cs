using Avalonia.Controls;
using Cheque.Core;

namespace Cheque.Mac;

// What the person signed in may do, from their user role. The Admin may always do everything.
public static class Perms
{
    public static bool Can(string permission) => Session.IsAdmin || Session.Access.Allows(permission);

    // True when allowed; otherwise says why (and who to ask) and returns false
    public static bool Allowed(string permission, Window? owner)
    {
        if (Can(permission)) return true;
        _ = Dialogs.Info(owner, UserAccess.NotAllowed(Session.Access.RoleName, permission), "Not allowed");
        return false;
    }

    // The name shown for the person signed in: Admin, or their role
    public static string RoleName => Session.IsAdmin ? "Admin" : Session.Access.RoleName;
}
