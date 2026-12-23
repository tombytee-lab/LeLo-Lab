using LeLo.Core.Services;
using Xunit;

namespace LeLo.Core.Tests;

public class VersionComparerTests
{
    [Theory]
    [InlineData("v0.2", "v0.1", true)]
    [InlineData("v0.10", "v0.9", true)]
    [InlineData("v1", "v0.9", true)]
    [InlineData("v2", "v1.9.9", true)]
    [InlineData("v3", "v2", true)]
    [InlineData("1.0.1", "v1.0.0", true)]
    [InlineData("v0.1", "v0.1", false)]
    [InlineData("v0.1.0", "v0.1", false)]
    [InlineData("v0.1", "v0.2", false)]
    [InlineData("v1.0", "v1.0-beta.1", true)]
    [InlineData("v1.0-beta.1", "v1.0", false)]
    public void IsNewer_ComparesVersionsProperly(string candidate, string current, bool expected)
    {
        Assert.Equal(expected, VersionComparer.IsNewer(candidate, current));
    }

    [Theory]
    [InlineData("0.1", "v0.1")]
    [InlineData("V2", "v2")]
    [InlineData("v0.2+abc123def", "v0.2")]
    public void NormalizeTag_ProducesCleanTag(string input, string expected)
    {
        Assert.Equal(expected, VersionComparer.NormalizeTag(input));
    }
}
