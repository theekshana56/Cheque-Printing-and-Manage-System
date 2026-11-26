using Cheque.Data;
using Dapper;
using Xunit;

public class AutoLockTests
{
    [Fact]
    public void The_default_is_ten_minutes()
    {
        var x = TestEnv.Create();
        Assert.Equal(10, new SettingsService(x.Open, "admin").AutoLockMinutes());
    }

    [Fact]
    public void A_saved_time_is_remembered_and_logged()
    {
        var x = TestEnv.Create();
        var s = new SettingsService(x.Open, "admin");
        s.SaveAutoLockMinutes(5);
        Assert.Equal(5, s.AutoLockMinutes());
        s.SaveAutoLockMinutes(0);
        Assert.Equal(0, s.AutoLockMinutes());

        using var c = x.Open();
        Assert.Equal(2, c.ExecuteScalar<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'SETTINGS_CHANGED' AND details LIKE 'Auto-lock%'"));
        Assert.True(new AuditWriter(c).Verify().Ok);
    }

    [Fact]
    public void A_time_that_is_not_offered_is_refused()
    {
        var x = TestEnv.Create();
        var s = new SettingsService(x.Open, "admin");
        Assert.Throws<ArgumentException>(() => s.SaveAutoLockMinutes(7));
        Assert.Throws<ArgumentException>(() => s.SaveAutoLockMinutes(-1));
        Assert.Equal(10, s.AutoLockMinutes());
    }
}
