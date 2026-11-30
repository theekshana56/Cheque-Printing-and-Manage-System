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
    public int? StartNumber { get; set; }     // first leaf this system may use (earlier leaves were used before it)
    public int? FirstFree { get; set; }       // the lowest number not used yet (a deleted draft's number comes back)

    // Cheques are used in order: the next number is the lowest unused one, normally the one after the highest used
    public int? NextNumber
    {
        get
        {
            var next = FirstFree ?? Math.Max((HighestUsed ?? FirstNumber - 1) + 1, StartNumber ?? FirstNumber);
            return next > LastNumber ? null : next;
        }
    }

    public int Left => NextNumber is int n ? LastNumber - n + 1 : 0;

    // Leaves used before this system (on paper, by hand), which the system skips
    public bool HasEarlierLeaves => StartNumber is int s && s > FirstNumber;
    public string EarlierText => HasEarlierLeaves
        ? (StartNumber - FirstNumber == 1
            ? $"{FirstNumber:D6} used before this system"
            : $"{FirstNumber:D6} \u2013 {StartNumber - 1:D6} used before this system")
        : "";

    // A book can be deleted only while no cheque has been written from it
    public bool CanDelete => Used == 0;

    // Used by the screen only
    public string RangeText => $"{FirstNumber:D6} \u2013 {LastNumber:D6}";
    public string NextText => NextNumber is int n ? n.ToString("D6") : "Finished";
    public string Status => IsActive ? "Active" : "Inactive";
    public string ToggleText => IsActive ? "Deactivate" : "Reactivate";
}