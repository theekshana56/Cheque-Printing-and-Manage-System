using System.Data;
using Cheque.Data;

namespace Cheque.App;

public static class AppDb
{
    // On a PC connected to the server every command goes there; otherwise this PC's own database is used
    public static IDbConnection Open()
        => ServerConnection.IsOn ? ServerConnection.Open() : new DbConnectionFactory(AppPaths.DbFile).Open(Session.KeyHex);

    private static Cheque.Security.FieldCipher Cipher
        => Session.Cipher ?? throw new InvalidOperationException("Please sign in again.");

    public static PayeeService Payees() => new(Open, Session.UserName);
    public static ActivityLogService ActivityLog() => new(Open);

    public static BankAccountService BankAccounts()
    => new(Open, Session.UserName, Cipher);

    public static ChequeService Cheques() => new(Open, Session.UserName);

    public static TemplateService Templates() => new(Open, Session.UserName);

    public static CalendarService Calendar() => new(Open, Session.UserName);

    public static NotificationService Notifications() => new(Open, Session.UserName);

    public static ProfileService Profiles() => new(Open, Session.UserName);

    public static RoleService Roles() => new(Open, Session.UserName);

    public static PhotoReadingService PhotoReading() => new(Open, Session.UserName, Session.Cipher);

    public static EmailService Email() => new(Open, Session.UserName, Session.Cipher);
}