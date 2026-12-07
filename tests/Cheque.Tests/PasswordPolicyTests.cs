using Cheque.Security;
using Xunit;

namespace Cheque.Tests;

public class PasswordPolicyTests
{
    [Theory]
    [InlineData("short", false)]              // too short
    [InlineData("aaaaaaaaaa", false)]         // 10 chars but only one distinct character
    [InlineData("1212121212", false)]         // 10 chars but only two distinct characters
    [InlineData("Strong-Pass-1", true)]       // fine
    [InlineData("Admin-Password-1", true)]    // fine (used by the end-to-end tests)
    public void Password_strength_is_enforced(string password, bool allowed)
        => Assert.Equal(allowed, KeyVault.PasswordProblem(password, "admin") == null);

    [Fact]
    public void A_password_equal_to_the_sign_in_name_is_rejected()
        => Assert.NotNull(KeyVault.PasswordProblem("Theekshana1", "theekshana1"));
}
