namespace Cheque.Core;

public class DashboardData
{
    public int DraftsWaiting { get; set; }
    public int PrintedToday { get; set; }
    public long PrintedTodayCents { get; set; }
    public int VoidedToday { get; set; }
    public List<string> Alerts { get; set; } = new();

    // Admin only
    public int NeedAttentionToday { get; set; }
    public bool LogChecked { get; set; }
    public bool LogOk { get; set; }
    public long? LogBrokenAt { get; set; }
    public List<ActivityEntry> Recent { get; set; } = new();

    public string? BackupReminder { get; set; }
}