using System.Data;
using Cheque.Data;

namespace Cheque.Mac;

// The company's data for the screens (like AppDb in the Windows version). The same services as on Windows.
public static class Db
{
    // A company on the main PC: every command goes to its server; otherwise this Mac's own company file
    public static IDbConnection Open()
        => ServerConnection.IsOn ? ServerConnection.Open() : new DbConnectionFactory(MacPaths.DbFile).Open(Session.KeyHex);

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
    public static RoleService Roles() => new(Open, Session.UserName);
    public static PhotoReadingService PhotoReading() => new(Open, Session.UserName, Session.Cipher);
    public static SettingsService Settings() => new(Open, Session.UserName);
    public static EmailService Email() => new(Open, Session.UserName, Session.Cipher);

    // One line in the activity log, under the person signed in
    public static void Audit(string action, string? details = null)
    {
        using var c = Open();
        new AuditWriter(c).Write(Session.UserName, action, details);
    }
}
