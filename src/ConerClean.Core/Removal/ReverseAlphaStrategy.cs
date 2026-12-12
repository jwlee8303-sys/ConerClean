using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Removal;

/// <summary>
/// Tier 2: 완전 Porter-Duff Source-Over 역 알파 블렌딩.
/// 불투명(A=255)과 투명/반투명(0 &lt;= A &lt; 255) 픽셀 모두의 색상과 알파 채널을 동시 복원한다.
/// </summary>
public static class ReverseAlphaStrategy
{
    public const float MaxAlpha = 0.99f;
    public const float MinAlpha = 1f / 512f;

    /// <summary>
    /// (x0, y0) 위치에 강도 k의 템플릿을 역합성한다.
    /// <paramref name="clearNearZeroAlpha"/>가 참이면 복원 알파가 매우 작을 때 완전 투명(0,0,0,0)으로 정리한다.
    /// </summary>
    public static void Apply(
        PixelBuffer image,
        ShapeTemplate template,
        int x0,
        int y0,
        float strength,
        bool clearNearZeroAlpha = true)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(template);

        int size = template.Size;
        var data = image.Data;

        // 외곽 링이 완전 투명인지 확인 (완전 투명 배경 위 미세 양자화 잔차 정리용)
        bool ringCompletelyTransparent = clearNearZeroAlpha && IsRingTransparent(image, x0, y0, size, maxAlpha: 3);

        for (int my = 0; my < size; my++)
        {
            int y = y0 + my;
            if (y < 0 || y >= image.Height) continue;

            for (int mx = 0; mx < size; mx++)
            {
                int x = x0 + mx;
                if (x < 0 || x >= image.Width) continue;

                float a = Math.Min(strength * template[mx, my], MaxAlpha);
                if (a < MinAlpha) continue;

                int o = image.OffsetOf(x, y);
                byte rawA = data[o + 3];

                if (rawA == 255)
                {
                    // 불투명 빠른 경로: O = (W - a*255) / (1 - a)
                    float inv = 1f / (1f - a);
                    float a255 = a * 255f;
                    data[o]     = (byte)Math.Clamp(MathF.Round((data[o]     - a255) * inv), 0f, 255f);
                    data[o + 1] = (byte)Math.Clamp(MathF.Round((data[o + 1] - a255) * inv), 0f, 255f);
                    data[o + 2] = (byte)Math.Clamp(MathF.Round((data[o + 2] - a255) * inv), 0f, 255f);
                }
                else
                {
                    // Porter-Duff Source-Over 역합성:
                    // W_a = a + O_a * (1 - a)  =>  O_a = (W_a - a) / (1 - a)
                    // W_p = a*255 + O_p*(1-a)  =>  O_p = (W_p - a*255) / (1 - a)
                    float wA = rawA * (1f / 255f);
                    float inv = 1f / (1f - a);
                    float oA = (wA - a) * inv;

                    float zeroCutoff = ringCompletelyTransparent ? 0.025f : 0.008f;
                    if (oA <= zeroCutoff)
                    {
                        data[o] = 0;
                        data[o + 1] = 0;
                        data[o + 2] = 0;
                        data[o + 3] = 0;
                    }
                    else
                    {
                        oA = Math.Clamp(oA, 0f, 1f);
                        float a255 = a * 255f;
                        float maxP = 255f * oA;

                        float oPb = Math.Clamp((data[o]     * wA - a255) * inv, 0f, maxP);
                        float oPg = Math.Clamp((data[o + 1] * wA - a255) * inv, 0f, maxP);
                        float oPr = Math.Clamp((data[o + 2] * wA - a255) * inv, 0f, maxP);

                        float invOa = 1f / oA;
                        data[o]     = (byte)Math.Clamp(MathF.Round(oPb * invOa), 0f, 255f);
                        data[o + 1] = (byte)Math.Clamp(MathF.Round(oPg * invOa), 0f, 255f);
                        data[o + 2] = (byte)Math.Clamp(MathF.Round(oPr * invOa), 0f, 255f);
                        data[o + 3] = (byte)Math.Clamp(MathF.Round(oA * 255f), 0f, 255f);
                    }
                }
            }
        }
    }

    private static bool IsRingTransparent(PixelBuffer image, int x0, int y0, int size, byte maxAlpha)
    {
        int xStart = Math.Max(0, x0 - 1);
        int yStart = Math.Max(0, y0 - 1);
        int xEnd = Math.Min(image.Width - 1, x0 + size);
        int yEnd = Math.Min(image.Height - 1, y0 + size);

        int total = 0, trans = 0;
        for (int x = xStart; x <= xEnd; x++)
        {
            total += 2;
            if (image.Data[image.OffsetOf(x, yStart) + 3] <= maxAlpha) trans++;
            if (image.Data[image.OffsetOf(x, yEnd) + 3] <= maxAlpha) trans++;
        }
        for (int y = yStart + 1; y < yEnd; y++)
        {
            total += 2;
            if (image.Data[image.OffsetOf(xStart, y) + 3] <= maxAlpha) trans++;
            if (image.Data[image.OffsetOf(xEnd, y) + 3] <= maxAlpha) trans++;
        }
        return total > 0 && (double)trans / total >= 0.95;
    }
}
