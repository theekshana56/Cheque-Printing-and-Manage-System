using System.Security.Cryptography;
using Cheque.Core;
using Xunit;

public class UpdateRulesTests
{
    private static (UpdateManifest Manifest, byte[] PublicKey) Signed(string version = "1.0.2")
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var m = new UpdateManifest
        {
            Version = version,
            Url = "https://example.com/ChequeSystem-Setup-" + version + ".exe",
            Sha256 = new string('a', 64),
            Notes = "Fixes",
            Released = "2026-11-25"
        };
        UpdateRules.Sign(m, key);
        return (m, key.ExportSubjectPublicKeyInfo());
    }

    [Fact]
    public void A_signed_update_is_accepted()
    {
        var (m, pub) = Signed();
        Assert.Null(UpdateRules.Problem(m));
        Assert.True(UpdateRules.IsSigned(m, pub));
    }

    [Fact]
    public void Changing_the_address_the_fingerprint_or_the_version_breaks_the_signature()
    {
        var (m, pub) = Signed();

        var url = new UpdateManifest { Version = m.Version, Url = "https://evil.example/x.exe", Sha256 = m.Sha256, Signature = m.Signature };
        var hash = new UpdateManifest { Version = m.Version, Url = m.Url, Sha256 = new string('b', 64), Signature = m.Signature };
        var ver = new UpdateManifest { Version = "9.9.9", Url = m.Url, Sha256 = m.Sha256, Signature = m.Signature };

        Assert.False(UpdateRules.IsSigned(url, pub));
        Assert.False(UpdateRules.IsSigned(hash, pub));
        Assert.False(UpdateRules.IsSigned(ver, pub));
    }

    [Fact]
    public void A_signature_from_another_key_is_refused()
    {
        var (m, _) = Signed();
        var (_, otherPub) = Signed();
        Assert.False(UpdateRules.IsSigned(m, otherPub));
        Assert.False(UpdateRules.IsSigned(m, new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void Plain_http_and_bad_fingerprints_are_refused()
    {
        var (m, _) = Signed();
        m.Url = "http://example.com/setup.exe";
        Assert.NotNull(UpdateRules.Problem(m));

        m.Url = "https://example.com/setup.exe";
        m.Sha256 = "xyz";
        Assert.NotNull(UpdateRules.Problem(m));

        m.Sha256 = new string('a', 64);
        m.Version = "banana";
        Assert.NotNull(UpdateRules.Problem(m));
    }

    [Theory]
    [InlineData("1.0.2", "1.0.1", true)]
    [InlineData("1.0.1", "1.0.1", false)]
    [InlineData("1.0.0", "1.0.1", false)]
    [InlineData("1.1", "1.0.9", true)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("1.0.1.0", "1.0.1", false)]
    [InlineData("nonsense", "1.0.1", false)]
    public void Only_a_newer_version_is_offered(string offered, string current, bool expected)
        => Assert.Equal(expected, UpdateRules.IsNewer(offered, current));

    [Fact]
    public void The_json_round_trips()
    {
        var (m, pub) = Signed();
        var back = UpdateRules.Parse(UpdateRules.ToJson(m));
        Assert.Equal(m.Version, back.Version);
        Assert.True(UpdateRules.IsSigned(back, pub));
    }

    [Fact]
    public void Rubbish_or_huge_json_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => UpdateRules.Parse("not json"));
        Assert.Throws<InvalidOperationException>(() => UpdateRules.Parse(new string('x', UpdateRules.MaxManifestChars + 1)));
    }

    [Fact]
    public void The_fingerprint_of_a_file_matches()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".bin");
        File.WriteAllBytes(p, new byte[] { 1, 2, 3 });
        Assert.Equal(Convert.ToHexString(SHA256.HashData(new byte[] { 1, 2, 3 })).ToLowerInvariant(), UpdateRules.Sha256Of(p));
    }
}
