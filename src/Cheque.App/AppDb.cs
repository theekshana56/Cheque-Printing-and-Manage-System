using System.Data;
using Cheque.Data;

namespace Cheque.App;

public static class AppDb
{
    public static IDbConnection Open()
        => new DbConnectionFactory(AppPaths.DbFile).Open(Session.KeyHex);

    public static PayeeService Payees() => new(Open, Session.UserName);
    public static ActivityLogService ActivityLog() => new(Open);

    public static BankAccountService BankAccounts()
    => new(Open, Session.UserName, Convert.FromHexString(Session.KeyHex));

    public static ChequeService Cheques() => new(Open, Session.UserName);

    public static TemplateService Templates() => new(Open, Session.UserName);

    public static CalendarService Calendar() => new(Open, Session.UserName);

    public static NotificationService Notifications() => new(Open, Session.UserName);

    public static ProfileService Profiles() => new(Open, Session.UserName);

    public static EmailService Email() => new(Open, Session.UserName, Session.MasterKey);
}