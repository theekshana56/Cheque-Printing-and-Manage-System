using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Cheque.Core;

// What a person may do in Cheque System, like the roles in QuickBooks. The Admin can always do everything
// and is the only one who manages users and roles. Each other user has one role: a ready-made one or one the Admin
// made. Every role can be changed by the Admin. New users get the "Accountant" role.
public static class Permissions
{
    // Cheques
    public const string ChequeWrite = "cheques.write";
    public const string ChequePrint = "cheques.print";
    public const string ChequeReprint = "cheques.reprint";
    public const string ChequeVoid = "cheques.void";
    public const string ChequeFiles = "cheques.files";
    public const string ChequeApprove = "cheques.approve";
    // At the bank
    public const string BankStatus = "bank.status";
    // Payees
    public const string PayeeEdit = "payees.edit";
    // Bank accounts
    public const string BankEdit = "banks.edit";
    public const string BankLayout = "banks.layout";
    // Payment calendar
    public const string CalendarEdit = "calendar.edit";
    // Backup
    public const string BackupMake = "backup.make";
    // Reports and the activity log (only to look at)
    public const string ReportsView = "reports.view";
    public const string ActivityView = "activity.view";

    public record Item(string Key, string Area, string Label, string Detail);

    // In the order the Admin sees them, grouped by area
    public static readonly Item[] All =
    {
        new(ChequeWrite, "Cheques", "Write cheques", "Write new cheques and change drafts"),
        new(ChequePrint, "Cheques", "Print cheques", "Print drafts on cheque leaves, and test prints on plain paper"),
        new(ChequeReprint, "Cheques", "Print a cheque again", "Reprint after a paper jam or a blank print (recorded)"),
        new(ChequeVoid, "Cheques", "Void cheques", "Void cheques and record spoiled cheque leaves"),
        new(ChequeFiles, "Cheques", "Invoice and files", "Fill in the invoice number and memo, and attach files"),
        new(ChequeApprove, "Cheques", "Approve large cheques", "Approve cheques above the approval limit, so they can be printed"),
        new(BankStatus, "At the bank", "Cleared and returned", "Mark cheques cleared or returned, and import bank statements"),
        new(PayeeEdit, "Payees", "Add and change payees", "Add, edit, deactivate and import payees"),
        new(BankEdit, "Bank accounts", "Bank accounts and cheque books", "Add and change bank accounts and cheque books"),
        new(BankLayout, "Bank accounts", "Cheque layout", "Change the cheque layout and the printer alignment"),
        new(CalendarEdit, "Payment calendar", "Plan payments", "Add, change and skip planned payments"),
        new(BackupMake, "Backup", "Make backups", "Make a backup copy of the company's data"),
        new(ReportsView, "Reports", "See reports", "Open the reports and save them as PDF or Excel"),
        new(ActivityView, "Reports", "See the activity log", "Look at the activity log (it can never be changed)")
    };

    // Everything an accountant could always do (the "Accountant" role, and anyone without a role)
    public static readonly string[] Standard =
    {
        ChequeWrite, ChequePrint, ChequeReprint, ChequeVoid, ChequeFiles,
        PayeeEdit, BankEdit, BankLayout, CalendarEdit, BackupMake
    };

    public static bool IsKnown(string key) => All.Any(p => p.Key == key);

    public static string Label(string key) => All.FirstOrDefault(p => p.Key == key)?.Label ?? key;

    public static string[] Areas => All.Select(p => p.Area).Distinct().ToArray();

    // Stored as "cheques.write,cheques.print" (only known keys, no repeats, in the usual order)
    public static string Join(IEnumerable<string> keys)
    {
        var set = keys.ToHashSet();
        return string.Join(",", All.Where(p => set.Contains(p.Key)).Select(p => p.Key));
    }

    public static HashSet<string> Split(string? text)
        => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                       .Where(IsKnown).ToHashSet();
}

// A role the Admin can give to users
public class UserRole
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public HashSet<string> Permissions { get; set; } = new();
    public long? MaxAmountCents { get; set; }      // the largest cheque this role may write; null = no limit
    public bool IsBuiltIn { get; set; }           // a ready-made role: it can be changed but not deleted
    public int UserCount { get; set; }

    public const string AccountantName = "Accountant";
    public bool IsAccountant => IsBuiltIn && string.Equals(Name, AccountantName, StringComparison.OrdinalIgnoreCase);

    public string LimitText => MaxAmountCents is long c ? $"up to {Money.Currency} {Money.Format(c)} a cheque" : "no amount limit";
    public string Summary => Permissions.Count == 0
        ? "Can only look"
        : string.Join(", ", Cheque.Core.Permissions.All.Where(p => Permissions.Contains(p.Key)).Select(p => p.Label));
    public string UsersText => UserCount == 1 ? "1 user" : $"{UserCount} users";
}

// What the person signed in may do (the Admin is not limited by this)
public class UserAccess
{
    public string RoleName { get; init; } = UserRole.AccountantName;
    public IReadOnlySet<string> Granted { get; init; } = new HashSet<string>();
    public long? MaxAmountCents { get; init; }

    public bool Allows(string permission) => Granted.Contains(permission);

    // Why this amount is too large for the role, or null when it is fine
    public string? AmountProblem(long cents)
        => MaxAmountCents is long max && cents > max
            ? $"Your role ({RoleName}) can write cheques up to {Money.Currency} {Money.Format(max)}. Ask the Admin to write this one, or to change your role."
            : null;

    public static UserAccess Standard => new() { RoleName = UserRole.AccountantName, Granted = Permissions.Standard.ToHashSet() };

    public static UserAccess From(UserRole r) => new() { RoleName = r.Name, Granted = r.Permissions.ToHashSet(), MaxAmountCents = r.MaxAmountCents };

    public static string NotAllowed(string roleName, string permission)
        => $"Your role ({roleName}) does not allow this: {Permissions.Label(permission)}. Ask the Admin if you need it.";
}
