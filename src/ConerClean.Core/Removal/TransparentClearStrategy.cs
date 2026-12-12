using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Removal;

/// <summary>
/// Tier 1: 투명 배경 위의 고립 워터마크 또는 수동 선택 영역을 완전 투명(0,0,0,0)으로 삭제한다.
/// 누끼(배경 제거) 후 역합성 공식이 깨진 마크에서도 흔적 0%로 깔끔하게 제거한다.
/// </summary>
public static class TransparentClearStrategy
{
    public static void ApplyMask(PixelBuffer image, int x0, int y0, int w, int h, float[] mask, float threshold = 0.01f)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(mask);

        var data = image.Data;
        for (int my = 0; my < h; my++)
        {
            int y = y0 + my;
            if (y < 0 || y >= image.Height) continue;
            for (int mx = 0; mx < w; mx++)
            {
                int x = x0 + mx;
                if (x < 0 || x >= image.Width) continue;
                if (mask[my * w + mx] < threshold) continue;

                int o = image.OffsetOf(x, y);
                data[o] = 0;
                data[o + 1] = 0;
                data[o + 2] = 0;
                data[o + 3] = 0;
            }
        }
    }

    public static void ApplyTemplate(PixelBuffer image, ShapeTemplate template, int x0, int y0)
    {
        ApplyMask(image, x0, y0, template.Size, template.Size, template.Values, threshold: 0.005f);
    }

    public static void ApplyRect(PixelBuffer image, int x0, int y0, int w, int h)
    {
        ArgumentNullException.ThrowIfNull(image);
        int xs = Math.Max(0, x0);
        int ys = Math.Max(0, y0);
        int xe = Math.Min(image.Width, x0 + w);
        int ye = Math.Min(image.Height, y0 + h);
        var data = image.Data;

        for (int y = ys; y < ye; y++)
        {
            int row = y * image.Stride;
            for (int x = xs; x < xe; x++)
            {
                int o = row + x * 4;
                data[o] = 0;
                data[o + 1] = 0;
                data[o + 2] = 0;
                data[o + 3] = 0;
            }
        }
    }
}
