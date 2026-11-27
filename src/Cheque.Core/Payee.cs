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