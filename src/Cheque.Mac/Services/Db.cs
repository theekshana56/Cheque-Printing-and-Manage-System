using System.Data;
using Cheque.Data;

namespace Cheque.Mac;

// The company's data for the screens (like AppDb in the Windows version). The same services as on Windows.
public static class Db
{
    public static IDbConnection Open() => new DbConnectionFactory(MacPaths.DbFile).Open(Session.KeyHex);

    private static Cheque.Security.FieldCipher Cipher
        => Session.Cipher ?? throw new InvalidOperationException("Please sign in again.");

    public static PayeeService Payees() => new(Open, Session.UserName);
    public static ActivityLogService ActivityLog() => new(Open);
    public static BankAccountService BankAccounts() => new(Open, Session.UserName, Cipher);
    public static ChequeService Cheques() => new(Open, Session.UserName);
    public static TemplateService Templates() => new(Open, Session.UserName);
    public static CalendarService Calendar() => new(Open, Session.UserName);
    public static NotificationService Notifications() => new(Open, Session.UserName);
    public static ProfileService Profiles() => new(Open, Session.UserName);
}
