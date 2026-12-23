using LeLo.Core.Services;
using Xunit;

namespace LeLo.Core.Tests;

public class RepoUrlParserTests
{
    [Theory]
    [InlineData("obsproject/obs-studio", "obsproject", "obs-studio")]
    [InlineData("tombytee-lab/LeLo-Lab", "tombytee-lab", "LeLo-Lab")]
    [InlineData("  ShareX/ShareX/  ", "ShareX", "ShareX")]
    [InlineData("owner/repo.git", "owner", "repo")]
    [InlineData("https://github.com/microsoft/PowerToys", "microsoft", "PowerToys")]
    [InlineData("https://github.com/localsend/localsend/releases/latest", "localsend", "localsend")]
    [InlineData("http://www.github.com/rustdesk/rustdesk/releases/tag/1.3.0", "rustdesk", "rustdesk")]
    [InlineData("github.com/7zip/7zip", "7zip", "7zip")]
    [InlineData("git@github.com:tombytee-lab/LeLo-Lab.git", "tombytee-lab", "LeLo-Lab")]
    public void TryParse_ValidInputs_ReturnsExpectedRepo(string input, string expectedOwner, string expectedName)
    {
        var ok = RepoUrlParser.TryParse(input, out var repo, out var error);

        Assert.True(ok, error);
        Assert.NotNull(repo);
        Assert.Equal(expectedOwner, repo!.Owner);
        Assert.Equal(expectedName, repo.Name);
        Assert.Equal($"{expectedOwner}/{expectedName}", repo.FullName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("justoneword")]
    [InlineData("https://gitlab.com/owner/repo")]
    [InlineData("https://github.com/onlyowner")]
    [InlineData("https://github.com/settings/profile")]
    [InlineData("owner/repo with spaces")]
    [InlineData("ftp://github.com/owner/repo")]
    public void TryParse_InvalidInputs_ReturnsFalseWithClearError(string input)
    {
        var ok = RepoUrlParser.TryParse(input, out var repo, out var error);

        Assert.False(ok);
        Assert.Null(repo);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
