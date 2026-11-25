namespace Cheque.Core;

public class ChequeBook
{
    public long Id { get; set; }
    public long BankAccountId { get; set; }
    public int FirstNumber { get; set; }
    public int LastNumber { get; set; }
    public bool IsActive { get; set; } = true;
    public int Used { get; set; }            // numbers used so far (printed, void or draft)
    public int? HighestUsed { get; set; }

    // Cheques are used in order, so the next number follows the highest one used
    public int? NextNumber
    {
        get
        {
            var next = (HighestUsed ?? FirstNumber - 1) + 1;
            return next > LastNumber ? null : next;
        }
    }

    public int Left => LastNumber - (HighestUsed ?? FirstNumber - 1);

    // Used by the screen only
    public string RangeText => $"{FirstNumber:D6} \u2013 {LastNumber:D6}";
    public string NextText => NextNumber is int n ? n.ToString("D6") : "Finished";
    public string Status => IsActive ? "Active" : "Inactive";
    public string ToggleText => IsActive ? "Deactivate" : "Reactivate";
}