using ConerClean.Core.Updates;
using Xunit;

namespace ConerClean.Core.Tests;

public class UpdateLogicTests
{
    [Theory]
    [InlineData("0.1.0", 0, 1, 0, null)]
    [InlineData("v1.2.3", 1, 2, 3, null)]
    [InlineData("0.1.0+19777a081f0aeecb9bd34b1696ffd6803d32f2e3", 0, 1, 0, null)]
    [InlineData("v2.0.0-rc.1+build5", 2, 0, 0, "rc.1")]
    public void SemVersion_TryParse_HandlesPrefixMetadataAndPrerelease(
        string raw, int major, int minor, int patch, string? pre)
    {
        Assert.True(SemVersion.TryParse(raw, out var v));
        Assert.Equal(major, v.Major);
        Assert.Equal(minor, v.Minor);
        Assert.Equal(patch, v.Patch);
        Assert.Equal(pre, v.PreRelease);
    }

    [Fact]
    public void SemVersion_Compare_OrdersMajorMinorPatchAndPreReleaseCorrectly()
    {
        Assert.True(SemVersion.TryParse("0.1.0", out var v010));
        Assert.True(SemVersion.TryParse("v0.1.0", out var v010Same));
        Assert.True(SemVersion.TryParse("0.2.0", out var v020));
        Assert.True(SemVersion.TryParse("1.0.0-beta.1", out var v100Beta));
        Assert.True(SemVersion.TryParse("1.0.0", out var v100));

        Assert.True(v020 > v010);
        Assert.True(v100Beta > v020);
        Assert.True(v100 > v100Beta);
        Assert.False(v010 > v010Same);
        Assert.Equal(0, v010.CompareTo(v010Same));
    }

    [Fact]
    public void ReleaseInfo_ParseFromGitHubJson_ExtractsExeAndChecksum()
    {
        const string json = """
        {
          "tag_name": "v0.2.0",
          "draft": false,
          "prerelease": false,
          "html_url": "https://github.com/jwlee8303-sys/ConerClean/releases/tag/v0.2.0",
          "body": "## ConerClean v0.2.0\n- 자동 업데이트 지원",
          "assets": [
            {
              "name": "ConerClean.exe",
              "size": 350000,
              "browser_download_url": "https://github.com/jwlee8303-sys/ConerClean/releases/download/v0.2.0/ConerClean.exe"
            },
            {
              "name": "SHA256SUMS.txt",
              "size": 180,
              "browser_download_url": "https://github.com/jwlee8303-sys/ConerClean/releases/download/v0.2.0/SHA256SUMS.txt"
            }
          ]
        }
        """;

        var info = ReleaseInfo.ParseFromGitHubJson(json);

        Assert.NotNull(info);
        Assert.Equal(new SemVersion(0, 2, 0), info.Version);
        Assert.Equal("v0.2.0", info.TagName);
        Assert.EndsWith("/ConerClean.exe", info.ExeDownloadUrl);
        Assert.EndsWith("/SHA256SUMS.txt", info.ChecksumUrl);
        Assert.Equal(350000, info.ExeSize);
    }

    [Theory]
    [InlineData(true, false, "v0.2.0", "https://github.com/a/b/releases/download/v0.2.0/ConerClean.exe")]
    [InlineData(false, true, "v0.2.0", "https://github.com/a/b/releases/download/v0.2.0/ConerClean.exe")]
    [InlineData(false, false, "v0.2.0-rc.1", "https://github.com/a/b/releases/download/v0.2.0-rc.1/ConerClean.exe")]
    [InlineData(false, false, "v0.2.0", "http://github.com/a/b/ConerClean.exe")]
    [InlineData(false, false, "v0.2.0", "https://evil.example.com/ConerClean.exe")]
    public void ReleaseInfo_ParseFromGitHubJson_RejectsDraftPrereleaseAndUntrustedUrls(
        bool draft, bool prerelease, string tag, string url)
    {
        string json = $$"""
        {
          "tag_name": "{{tag}}",
          "draft": {{draft.ToString().ToLowerInvariant()}},
          "prerelease": {{prerelease.ToString().ToLowerInvariant()}},
          "html_url": "https://github.com/a/b",
          "body": "",
          "assets": [
            { "name": "ConerClean.exe", "size": 100, "browser_download_url": "{{url}}" }
          ]
        }
        """;

        Assert.Null(ReleaseInfo.ParseFromGitHubJson(json));
    }

    [Fact]
    public void ChecksumParser_ExtractsMatchingSha256()
    {
        const string text =
            "059a8de6e828e4c96125a6c72dd7bc5c6e3247589214d586070a349241a70ab0  ConerClean.exe\n" +
            "b38bd72001f3f74f572fa33219577b2ffbb7d56b9a1012fe01499fefedb78879 *ConerClean-v0.1.0-win-x64.zip\n";

        Assert.True(ChecksumParser.TryExtractSha256(text, "ConerClean.exe", out var h1));
        Assert.Equal("059a8de6e828e4c96125a6c72dd7bc5c6e3247589214d586070a349241a70ab0", h1);

        Assert.True(ChecksumParser.TryExtractSha256(text, "ConerClean-v0.1.0-win-x64.zip", out var h2));
        Assert.Equal("b38bd72001f3f74f572fa33219577b2ffbb7d56b9a1012fe01499fefedb78879", h2);

        Assert.False(ChecksumParser.TryExtractSha256(text, "other.exe", out _));
    }
}
