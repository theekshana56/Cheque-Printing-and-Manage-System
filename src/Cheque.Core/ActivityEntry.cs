namespace Cheque.Core;

public class ActivityEntry
{
    public long Id { get; set; }
    public DateTime When { get; set; }          // local time
    public string Who { get; set; } = "";
    public string Pc { get; set; } = "";
    public string Sentence { get; set; } = "";
    public bool IsRisky { get; set; }

    // Used by the screen only
    public string WhenText => When.ToString("dd MMM yyyy, HH:mm");
    public string Marker => IsRisky ? "⚠" : "";

    // The timeline: a day heading above the first entry of each day
    public bool StartsDay { get; set; }
    public int DayCount { get; set; }
    public string TimeText => When.ToString("h:mm tt");
    public string DayShort => When.ToString("dd MMM yyyy");
    public string DayLong => When.ToString("dddd, d MMMM yyyy");
    public string DayCountText => DayCount == 1 ? "1 entry" : $"{DayCount} entries";
    public string ByText => string.IsNullOrWhiteSpace(Pc) ? $"by {Who}" : $"by {Who}  ·  {Pc}";
}