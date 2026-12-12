using ConerClean.Core.Naming;
using Xunit;

namespace ConerClean.Core.Tests;

public class OutputNamerTests
{
    [Theory]
    [InlineData("a.png", true)]
    [InlineData("a.jpg", true)]
    [InlineData("a.jpeg", true)]
    [InlineData("a.webp", true)]
    [InlineData("a.bmp", true)]
    [InlineData("a.gif", true)]
    [InlineData("a.GIF", true)]
    [InlineData("a.txt", false)]
    public void IsSupportedInput_RecognizesGifAndImages(string path, bool expected)
    {
        Assert.Equal(expected, OutputNamer.IsSupportedInput(path));
    }

    [Fact]
    public void GetOutputPath_AvoidsCollisionsAndPreservesGifExtension()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine("dir", "anim_Clean.gif"),
            Path.Combine("dir", "anim_Clean (2).gif"),
        };

        string result = OutputNamer.GetOutputPath(
            Path.Combine("dir", "anim.gif"),
            OutputFormat.Original,
            existing.Contains);

        Assert.Equal(Path.Combine("dir", "anim_Clean (3).gif"), result);
    }

    [Fact]
    public void ResolveExtension_MapsWebpOriginalToPng()
    {
        Assert.Equal(".png", OutputNamer.ResolveExtension("pic.webp", OutputFormat.Original));
        Assert.Equal(".gif", OutputNamer.ResolveExtension("pic.png", OutputFormat.Gif));
    }
}
