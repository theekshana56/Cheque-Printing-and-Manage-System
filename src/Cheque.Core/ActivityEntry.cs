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
}