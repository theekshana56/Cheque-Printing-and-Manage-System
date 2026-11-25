using Cheque.Core;
using Cheque.Data;
using Xunit;

public class SettingsTests
{
    private static ChequeFact PrintedAt(DateTime t) => new()
    {
        Id = 1,
        BookId = 1,
        Number = 101,
        PayeeId = 1,
        PayeeName = "Ceylon Traders",
        AmountCents = 100_000,
        Status = "PRINTED",
        PrintedAt = t
    };

    [Fact]
    public void Nothing_saved_means_the_defaults()
    {
        var x = TestEnv.Create();
        var o = new SettingsService(x.Open, "admin").LoadFlagOptions();
        Assert.Equal(new TimeSpan(7, 0, 0), o.WorkStart);
        Assert.Equal(new TimeSpan(19, 0, 0), o.WorkEnd);
        Assert.Equal(5, o.WorkDays.Count);
        Assert.DoesNotContain(DayOfWeek.Saturday, o.WorkDays);
    }

    [Fact]
    public void Saved_settings_come_back_and_the_change_is_logged()
    {
        var x = TestEnv.Create();
        var svc = new SettingsService(x.Open, "admin");
        var o = svc.LoadFlagOptions();
        o.WorkStart = new TimeSpan(8, 30, 0);
        o.WorkEnd = new TimeSpan(17, 0, 0);
        o.WorkDays.Add(DayOfWeek.Saturday);
        o.VoidsPerDay = 5;
        o.LargeAmountCents = 50_000_000;
        svc.SaveFlagOptions(o);

        var back = new SettingsService(x.Open, "admin").LoadFlagOptions();
        Assert.Equal(new TimeSpan(8, 30, 0), back.WorkStart);
        Assert.Equal(new TimeSpan(17, 0, 0), back.WorkEnd);
        Assert.Contains(DayOfWeek.Saturday, back.WorkDays);
        Assert.Equal(6, back.WorkDays.Count);
        Assert.Equal(5, back.VoidsPerDay);
        Assert.Equal(50_000_000, back.LargeAmountCents);

        var log = new ActivityLogService(x.Open).Query(null, false, null);
        Assert.Contains(log, l => l.Sentence.Contains("Working time 08:30-17:00"));
    }

    [Fact]
    public void Nonsense_settings_are_refused()
    {
        var svc = new SettingsService(TestEnv.Create().Open, "admin");
        var o = svc.LoadFlagOptions();
        o.WorkEnd = o.WorkStart;
        Assert.Throws<ArgumentException>(() => svc.SaveFlagOptions(o));

        o = svc.LoadFlagOptions();
        o.WorkDays.Clear();
        Assert.Throws<ArgumentException>(() => svc.SaveFlagOptions(o));
    }

    [Fact]
    public void The_after_hours_rule_follows_the_company_schedule()
    {
        var saturday10 = new DateTime(2026, 11, 21, 10, 0, 0);
        var tuesday1800 = new DateTime(2026, 11, 17, 18, 0, 0);
        var tuesday0800 = new DateTime(2026, 11, 17, 8, 0, 0);

        // Default company: Saturday is off, 18:00 is fine
        Assert.Single(ReportRules.Find(new[] { PrintedAt(saturday10) }), f => f.Code == ReportRules.AfterHours);
        Assert.DoesNotContain(ReportRules.Find(new[] { PrintedAt(tuesday1800) }), f => f.Code == ReportRules.AfterHours);

        // A company that works Saturdays, 09:00 to 17:00
        var o = new FlagOptions { WorkStart = new TimeSpan(9, 0, 0), WorkEnd = new TimeSpan(17, 0, 0) };
        o.WorkDays.Add(DayOfWeek.Saturday);

        Assert.DoesNotContain(ReportRules.Find(new[] { PrintedAt(saturday10) }, o), f => f.Code == ReportRules.AfterHours);
        Assert.Single(ReportRules.Find(new[] { PrintedAt(tuesday1800) }, o), f => f.Code == ReportRules.AfterHours);
        Assert.Single(ReportRules.Find(new[] { PrintedAt(tuesday0800) }, o), f => f.Code == ReportRules.AfterHours);
    }

    [Fact]
    public void Company_name_is_saved_and_logged()
    {
        var x = TestEnv.Create();
        var svc = new SettingsService(x.Open, "admin");
        Assert.Equal("", svc.CompanyName());

        svc.SaveCompanyName("  Lanka Holdings (Pvt) Ltd ");
        Assert.Equal("Lanka Holdings (Pvt) Ltd", svc.CompanyName());
        Assert.Contains(new ActivityLogService(x.Open).Query(null, false, null),
                        l => l.Sentence.Contains("Lanka Holdings"));
    }
}