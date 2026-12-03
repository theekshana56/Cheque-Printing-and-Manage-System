namespace Cheque.Core;

public class Payee
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Contact { get; set; }
    public string? Email { get; set; }          // for payment advice emails
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    // Used by the screen only (not stored in the database)
    public string Status => IsActive ? "Active" : "Inactive";
    public string ToggleText => IsActive ? "Deactivate" : "Reactivate";
}

// What still uses a payee, checked before deleting them
public class PayeeUsage
{
    public int Drafts { get; set; }     // drafts never sent to the printer: delete them (or change the payee) first
    public int Records { get; set; }    // printed or void cheques: permanent, so the payee can only be deactivated
    public int Plans { get; set; }      // planned payments in the Calendar: deleted together with the payee

    public bool CanDelete => Drafts == 0 && Records == 0;
}