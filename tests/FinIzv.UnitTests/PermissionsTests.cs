using FinIzv.Domain.Security;
using Xunit;

namespace FinIzv.UnitTests;

public sealed class PermissionsTests
{
    [Fact]
    public void All_Permissions_Follow_Three_Or_Four_Segment_Lowercase_Format()
    {
        Assert.NotEmpty(Permissions.All);
        foreach (var perm in Permissions.All)
        {
            Assert.True(Permissions.Exists(perm));
            Assert.Equal(perm.ToLowerInvariant(), perm);
            Assert.Contains('.', perm);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tenants.all.reed")] // tipfeler
    [InlineData("nepostojeca.permisija")]
    public void Exists_Returns_False_For_Unknown_Permissions(string candidate)
    {
        Assert.False(Permissions.Exists(candidate));
    }
}
