using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Tests;

internal static class TestHelpers
{
    public static PixelBuffer CreateOpaqueNoise(int width, int height, int seed = 1, int baseVal = 110, int amplitude = 40)
    {
        var rng = new Random(seed);
        var buf = PixelBuffer.Create(width, height);
        for (int i = 0; i < buf.Data.Length; i += 4)
        {
            buf.Data[i]     = (byte)Math.Clamp(baseVal + rng.Next(-amplitude, amplitude + 1), 0, 255);
            buf.Data[i + 1] = (byte)Math.Clamp(baseVal + rng.Next(-amplitude, amplitude + 1), 0, 255);
            buf.Data[i + 2] = (byte)Math.Clamp(baseVal + rng.Next(-amplitude, amplitude + 1), 0, 255);
            buf.Data[i + 3] = 255;
        }
        return buf;
    }

    public static PixelBuffer CreateSolid(int width, int height, byte r, byte g, byte b, byte a)
    {
        var buf = PixelBuffer.Create(width, height);
        for (int i = 0; i < buf.Data.Length; i += 4)
        {
            buf.Data[i] = b;
            buf.Data[i + 1] = g;
            buf.Data[i + 2] = r;
            buf.Data[i + 3] = a;
        }
        return buf;
    }

    /// <summary>좌상단에 불투명+반투명 경계 피사체가 있고 우측 하단은 투명한 PNG 시뮬레이션.</summary>
    public static PixelBuffer CreateTransparentWithSubject(int width, int height, bool extendSubjectToCorner = false)
    {
        var buf = PixelBuffer.Create(width, height);
        int cx = width / 2;
        int cy = height / 2;
        double rMax = Math.Min(width, height) * (extendSubjectToCorner ? 0.62 : 0.35);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double dist = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (dist > rMax + 12) continue;
                int o = buf.OffsetOf(x, y);
                byte a = dist <= rMax ? (byte)255 : (byte)Math.Clamp(Math.Round((1.0 - (dist - rMax) / 12.0) * 255.0), 0, 255);
                buf.Data[o] = 60;
                buf.Data[o + 1] = 140;
                buf.Data[o + 2] = 210;
                buf.Data[o + 3] = a;
            }
        }
        return buf;
    }

    /// <summary>표준 Porter-Duff Source-Over 공식으로 흰색(255,255,255) 반투명 워터마크를 합성한다.</summary>
    public static void CompositeSourceOver(PixelBuffer img, ShapeTemplate tpl, int x0, int y0, float strength)
    {
        for (int my = 0; my < tpl.Size; my++)
        {
            int y = y0 + my;
            if (y < 0 || y >= img.Height) continue;
            for (int mx = 0; mx < tpl.Size; mx++)
            {
                int x = x0 + mx;
                if (x < 0 || x >= img.Width) continue;

                float a = Math.Clamp(strength * tpl[mx, my], 0f, 1f);
                if (a <= 0f) continue;

                int o = img.OffsetOf(x, y);
                float dstA = img.Data[o + 3] / 255f;
                float outA = a + dstA * (1f - a);
                if (outA <= 1e-6f) continue;

                for (int c = 0; c < 3; c++)
                {
                    float outP = a * 255f + img.Data[o + c] * dstA * (1f - a);
                    img.Data[o + c] = (byte)Math.Clamp(MathF.Round(outP / outA), 0f, 255f);
                }
                img.Data[o + 3] = (byte)Math.Clamp(MathF.Round(outA * 255f), 0f, 255f);
            }
        }
    }

    public static int MaxDiff(PixelBuffer a, PixelBuffer b)
    {
        int max = 0;
        for (int i = 0; i < a.Data.Length; i++)
        {
            int d = Math.Abs(a.Data[i] - b.Data[i]);
            if (d > max) max = d;
        }
        return max;
    }

    public static double MeanDiffInRect(PixelBuffer a, PixelBuffer b, int x0, int y0, int w, int h)
    {
        double sum = 0;
        int cnt = 0;
        for (int y = y0; y < y0 + h; y++)
        {
            for (int x = x0; x < x0 + w; x++)
            {
                int o = a.OffsetOf(x, y);
                for (int c = 0; c < 4; c++)
                {
                    sum += Math.Abs(a.Data[o + c] - b.Data[o + c]);
                    cnt++;
                }
            }
        }
        return cnt > 0 ? sum / cnt : 0;
    }
}
