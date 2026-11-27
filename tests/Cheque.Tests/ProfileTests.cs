using Cheque.Core;
using Cheque.Data;
using Cheque.Security;
using Dapper;
using Xunit;

public class ProfileTests
{
    [Fact]
    public void A_profile_is_saved_checked_and_recorded_in_the_activity_log()
    {
        var x = TestEnv.Create();
        var profiles = new ProfileService(x.Open, "admin");

        Assert.Null(profiles.Get("nimal").Email);       // nothing saved yet: an empty profile

        var photo = new byte[20_000];
        profiles.Save(new UserProfile
        {
            UserName = "nimal", JobTitle = " Senior accountant ", Email = "Nimal@Company.lk", Phone = "077 123 4567", Photo = photo
        }, "Nimal Perera (nimal)", "Nimal → Nimal Perera");

        var saved = profiles.Get("nimal");
        Assert.Equal("Senior accountant", saved.JobTitle);
        Assert.Equal("nimal@company.lk", saved.Email);
        Assert.Equal(20_000, saved.Photo!.Length);

        // Saving the same again changes nothing and writes nothing
        profiles.Save(new UserProfile
        {
            UserName = "nimal", JobTitle = "Senior accountant", Email = "nimal@company.lk", Phone = "077 123 4567", Photo = photo
        }, "Nimal Perera (nimal)");

        profiles.Save(new UserProfile { UserName = "nimal", JobTitle = "Senior accountant" }, "Nimal Perera (nimal)");
        Assert.Null(profiles.Get("nimal").Photo);

        using (var c = x.Open())
        {
            var log = c.Query<string>("SELECT details FROM audit_log WHERE action = 'USER_PROFILE_CHANGED' ORDER BY id").ToList();
            Assert.Equal(2, log.Count);
            Assert.Contains("photo added", log[0]);
            Assert.Contains("name Nimal → Nimal Perera", log[0]);
            Assert.Contains("photo removed", log[1]);
        }

        // Bad details are refused with a message
        Assert.Throws<ArgumentException>(() => profiles.Save(new UserProfile { UserName = "nimal", Email = "not an email" }, "x"));
        Assert.Throws<ArgumentException>(() => profiles.Save(new UserProfile { UserName = "nimal", Phone = "call me" }, "x"));
        Assert.Throws<ArgumentException>(() => profiles.Save(
            new UserProfile { UserName = "nimal", Photo = new byte[ProfileRules.MaxPhotoBytes + 1] }, "x"));

        profiles.Delete("nimal");
        Assert.Null(profiles.Get("nimal").JobTitle);
    }

    [Fact]
    public void The_display_name_can_be_changed_but_the_sign_in_name_stays()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".key");
        KeyVault.Create(path, "admin-password-1");
        var master = KeyVault.UnlockWithPassword(path, "admin", "admin-password-1")!;
        KeyVault.AddAccountant(path, "nimal", "Nimal", "temp-password-1", master);

        KeyVault.SetDisplayName(path, "nimal", "  Nimal Perera ");
        KeyVault.SetDisplayName(path, "admin", "Theekshana");

        Assert.Equal("Nimal Perera", KeyVault.FindUser(path, "nimal")!.DisplayName);
        Assert.Equal("Theekshana", KeyVault.FindUser(path, "admin")!.DisplayName);
        Assert.NotNull(KeyVault.UnlockWithPassword(path, "nimal", "temp-password-1"));   // the password still works

        Assert.Throws<ArgumentException>(() => KeyVault.SetDisplayName(path, "nimal", "   "));
        Assert.Throws<ArgumentException>(() => KeyVault.SetDisplayName(path, "nobody", "Someone"));
    }
}
