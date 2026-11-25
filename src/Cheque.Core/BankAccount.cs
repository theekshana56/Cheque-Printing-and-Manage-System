namespace Cheque.Core;

public class BankAccount
{
    public long Id { get; set; }
    public string BankName { get; set; } = "";
    public string? Branch { get; set; }
    public string AccountName { get; set; } = "";
    public string? Last4 { get; set; }
    public bool IsActive { get; set; } = true;

    // Used by the screen only
    public string NumberMasked => string.IsNullOrEmpty(Last4) ? "" : "\u2022\u2022\u2022\u2022 " + Last4;
    public string Status => IsActive ? "Active" : "Inactive";
    public string ToggleText => IsActive ? "Deactivate" : "Reactivate";
}