using ConerClean.Core.Imaging;

namespace ConerClean.Core.Gif;

/// <summary>
/// GIF89a 원시 프레임 목록을 Disposal 규칙(0=None, 1=DoNotDispose, 2=RestoreBackground, 3=RestorePrevious)에 따라
/// 완전한 CanvasWidth x CanvasHeight BGRA32 프레임 시퀀스로 합성한다.
/// </summary>
public static class GifCanvasCompositor
{
    public static GifDocument Composite(int canvasWidth, int canvasHeight, ushort loopCount, IReadOnlyList<GifRawFrame> rawFrames)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(canvasWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(canvasHeight);
        ArgumentNullException.ThrowIfNull(rawFrames);

        var canvas = PixelBuffer.Create(canvasWidth, canvasHeight);
        var result = new List<GifCompositeFrame>(rawFrames.Count);

        foreach (var raw in rawFrames)
        {
            byte[]? previousSnapshot = raw.Disposal == 3 ? (byte[])canvas.Data.Clone() : null;

            // 현재 프레임 픽셀을 캔버스에 오버레이 (A > 0 픽셀 덮어쓰기)
            var src = raw.Pixels;
            for (int y = 0; y < src.Height; y++)
            {
                int cy = raw.Top + y;
                if (cy < 0 || cy >= canvasHeight) continue;
                int srcRow = y * src.Stride;
                int dstRow = cy * canvas.Stride;
                for (int x = 0; x < src.Width; x++)
                {
                    int cx = raw.Left + x;
                    if (cx < 0 || cx >= canvasWidth) continue;
                    int so = srcRow + x * 4;
                    if (src.Data[so + 3] == 0) continue;

                    int doff = dstRow + cx * 4;
                    canvas.Data[doff]     = src.Data[so];
                    canvas.Data[doff + 1] = src.Data[so + 1];
                    canvas.Data[doff + 2] = src.Data[so + 2];
                    canvas.Data[doff + 3] = src.Data[so + 3];
                }
            }

            result.Add(new GifCompositeFrame(canvas.Clone(), raw.DelayCs));

            // Disposal 처리
            if (raw.Disposal == 2)
            {
                // 현재 프레임 사각형을 투명(0,0,0,0)으로 복원
                int xs = Math.Max(0, raw.Left);
                int ys = Math.Max(0, raw.Top);
                int xe = Math.Min(canvasWidth, raw.Left + src.Width);
                int ye = Math.Min(canvasHeight, raw.Top + src.Height);
                for (int y = ys; y < ye; y++)
                {
                    int row = y * canvas.Stride;
                    Array.Clear(canvas.Data, row + xs * 4, (xe - xs) * 4);
                }
            }
            else if (raw.Disposal == 3 && previousSnapshot is not null)
            {
                Buffer.BlockCopy(previousSnapshot, 0, canvas.Data, 0, canvas.Data.Length);
            }
        }

        return new GifDocument(canvasWidth, canvasHeight, loopCount, result);
    }
}
