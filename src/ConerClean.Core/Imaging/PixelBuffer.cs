namespace ConerClean.Core.Imaging;

/// <summary>BGRA32(Straight Alpha) 픽셀 버퍼. 행 우선, 픽셀당 4바이트(B, G, R, A).</summary>
public sealed class PixelBuffer
{
    public PixelBuffer(int width, int height, int stride, byte[] data)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(data);
        if (stride < width * 4)
            throw new ArgumentOutOfRangeException(nameof(stride), "stride는 width*4 이상이어야 합니다.");
        if (data.Length < (long)stride * height)
            throw new ArgumentException("데이터 길이가 stride*height보다 작습니다.", nameof(data));

        Width = width;
        Height = height;
        Stride = stride;
        Data = data;
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public byte[] Data { get; }

    public static PixelBuffer Create(int width, int height) =>
        new(width, height, width * 4, new byte[width * 4 * height]);

    public int OffsetOf(int x, int y) => y * Stride + x * 4;

    public PixelBuffer Clone() => new(Width, Height, Stride, (byte[])Data.Clone());

    /// <summary>버퍼 전체에 A &lt; 255 픽셀이 하나라도 있는지 검사한다.</summary>
    public bool HasAnyTransparency() => HasTransparencyInRect(0, 0, Width, Height);

    /// <summary>지정 사각형 안에 A &lt; 255 픽셀이 있는지 검사한다.</summary>
    public bool HasTransparencyInRect(int x0, int y0, int w, int h)
    {
        int xStart = Math.Max(0, x0);
        int yStart = Math.Max(0, y0);
        int xEnd = Math.Min(Width, x0 + w);
        int yEnd = Math.Min(Height, y0 + h);

        for (int y = yStart; y < yEnd; y++)
        {
            int row = y * Stride;
            for (int x = xStart; x < xEnd; x++)
            {
                if (Data[row + x * 4 + 3] < 255)
                    return true;
            }
        }
        return false;
    }

    /// <summary>지정 영역의 투명(A &lt;= threshold) 픽셀 비율을 반환한다.</summary>
    public double TransparentRatioInRect(int x0, int y0, int w, int h, byte alphaThreshold = 8)
    {
        int xStart = Math.Max(0, x0);
        int yStart = Math.Max(0, y0);
        int xEnd = Math.Min(Width, x0 + w);
        int yEnd = Math.Min(Height, y0 + h);
        long total = (long)(xEnd - xStart) * (yEnd - yStart);
        if (total <= 0)
            return 0;

        long trans = 0;
        for (int y = yStart; y < yEnd; y++)
        {
            int row = y * Stride;
            for (int x = xStart; x < xEnd; x++)
            {
                if (Data[row + x * 4 + 3] <= alphaThreshold)
                    trans++;
            }
        }
        return (double)trans / total;
    }

    public PixelBuffer Crop(int x0, int y0, int w, int h)
    {
        int xStart = Math.Clamp(x0, 0, Width);
        int yStart = Math.Clamp(y0, 0, Height);
        int cw = Math.Clamp(w, 1, Math.Max(1, Width - xStart));
        int ch = Math.Clamp(h, 1, Math.Max(1, Height - yStart));

        var dst = Create(cw, ch);
        int rowBytes = cw * 4;
        for (int y = 0; y < ch; y++)
        {
            Buffer.BlockCopy(Data, (yStart + y) * Stride + xStart * 4, dst.Data, y * dst.Stride, rowBytes);
        }
        return dst;
    }
}
