using ConerClean.Core.Gif;
using Xunit;

namespace ConerClean.Core.Tests;

public class GifCodecTests
{
    [Fact]
    public void Compositor_AppliesDisposal1AndDisposal2Correctly()
    {
        var f0 = TestHelpers.CreateSolid(10, 10, 10, 20, 30, 255);
        var f1 = TestHelpers.CreateSolid(4, 4, 200, 100, 50, 255);
        var f2 = TestHelpers.CreateSolid(2, 2, 0, 255, 0, 255);

        var doc = GifCanvasCompositor.Composite(10, 10, 0,
        [
            new GifRawFrame(f0, 0, 0, 10, Disposal: 1),
            new GifRawFrame(f1, 2, 2, 10, Disposal: 2), // 이후 (2,2)-(5,5) 투명 복원
            new GifRawFrame(f2, 8, 8, 10, Disposal: 1),
        ]);

        Assert.Equal(3, doc.Frames.Count);
        // Frame 1: (3,3)은 빨간 계열 (200,100,50)
        int o33 = doc.Frames[1].Pixels.OffsetOf(3, 3);
        Assert.Equal(200, doc.Frames[1].Pixels.Data[o33 + 2]);
        // Frame 2: 이전 프레임 Disposal=2로 인해 (3,3)이 투명 복원되어야 함
        Assert.Equal(0, doc.Frames[2].Pixels.Data[o33 + 3]);
        // Frame 2: (8,8)은 초록색
        int o88 = doc.Frames[2].Pixels.OffsetOf(8, 8);
        Assert.Equal(255, doc.Frames[2].Pixels.Data[o88 + 1]);
    }

    [Fact]
    public void Encoder_ProducesValidAnimatedGif89aWithNetscapeLoop()
    {
        var f0 = TestHelpers.CreateSolid(32, 32, 20, 40, 80, 255);
        var f1 = TestHelpers.CreateSolid(32, 32, 20, 40, 80, 255);
        for (int y = 8; y < 24; y++)
            for (int x = 8; x < 24; x++)
            {
                int o = f1.OffsetOf(x, y);
                f1.Data[o] = 200; f1.Data[o + 1] = 180; f1.Data[o + 2] = 50;
            }

        var doc = new GifDocument(32, 32, loopCount: 0,
        [
            new GifCompositeFrame(f0, 10),
            new GifCompositeFrame(f1, 10),
        ]);

        var bytes = GifEncoder.Encode(doc);

        Assert.True(bytes.Length > 100);
        // Header GIF89a
        Assert.Equal("GIF89a", System.Text.Encoding.ASCII.GetString(bytes, 0, 6));
        // NETSCAPE2.0 확장 포함
        Assert.Contains("NETSCAPE2.0", System.Text.Encoding.ASCII.GetString(bytes));
        // Trailer 0x3B
        Assert.Equal(0x3B, bytes[^1]);
    }
}
