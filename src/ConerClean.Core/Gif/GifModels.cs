using ConerClean.Core.Imaging;

namespace ConerClean.Core.Gif;

/// <summary>디코더에서 읽은 원시 GIF 프레임 (부분 사각형 + Disposal 메타데이터 포함).</summary>
public sealed record GifRawFrame(
    PixelBuffer Pixels,
    int Left,
    int Top,
    int DelayCs,
    int Disposal);

/// <summary>캔버스 크기 전체로 완전 합성된 GIF 프레임.</summary>
public sealed record GifCompositeFrame(
    PixelBuffer Pixels,
    int DelayCs);

/// <summary>애니메이션/정지 GIF 문서 (완전 합성된 BGRA32 프레임 시퀀스 + 메타데이터).</summary>
public sealed class GifDocument
{
    public GifDocument(int width, int height, ushort loopCount, List<GifCompositeFrame> frames)
    {
        Width = width;
        Height = height;
        LoopCount = loopCount;
        Frames = frames;
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>NETSCAPE2.0 반복 횟수 (0 = 무한 반복).</summary>
    public ushort LoopCount { get; }
    public List<GifCompositeFrame> Frames { get; }
}
