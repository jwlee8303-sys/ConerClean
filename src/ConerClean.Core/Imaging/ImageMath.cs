namespace ConerClean.Core.Imaging;

/// <summary>이미지 신호 추출, 리샘플링, 그래디언트 계산 공용 유틸리티.</summary>
public static class ImageMath
{
    /// <summary>
    /// 2D float 배열(srcW x srcH)을 dstW x dstH로 리샘플링한다.
    /// 축소 시 영역 평균(Area Averaging), 확대 시 쌍선형 보간(Bilinear)을 사용한다.
    /// </summary>
    public static float[] Resample(float[] src, int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW == dstW && srcH == dstH)
            return (float[])src.Clone();

        var dst = new float[dstW * dstH];
        float scaleX = (float)srcW / dstW;
        float scaleY = (float)srcH / dstH;

        if (scaleX >= 1f && scaleY >= 1f)
        {
            // Area averaging (안티앨리어싱 유지)
            for (int y = 0; y < dstH; y++)
            {
                float sy0 = y * scaleY;
                float sy1 = Math.Min(srcH, (y + 1) * scaleY);
                int iy0 = (int)MathF.Floor(sy0);
                int iy1 = Math.Min(srcH - 1, (int)MathF.Ceiling(sy1) - 1);

                for (int x = 0; x < dstW; x++)
                {
                    float sx0 = x * scaleX;
                    float sx1 = Math.Min(srcW, (x + 1) * scaleX);
                    int ix0 = (int)MathF.Floor(sx0);
                    int ix1 = Math.Min(srcW - 1, (int)MathF.Ceiling(sx1) - 1);

                    double sum = 0;
                    double area = 0;
                    for (int sy = iy0; sy <= iy1; sy++)
                    {
                        float wy = Math.Min(sy1, sy + 1f) - Math.Max(sy0, sy);
                        if (wy <= 0) continue;
                        int row = sy * srcW;
                        for (int sx = ix0; sx <= ix1; sx++)
                        {
                            float wx = Math.Min(sx1, sx + 1f) - Math.Max(sx0, sx);
                            if (wx <= 0) continue;
                            float w = wx * wy;
                            sum += src[row + sx] * w;
                            area += w;
                        }
                    }
                    dst[y * dstW + x] = area > 0 ? (float)(sum / area) : 0f;
                }
            }
            return dst;
        }

        // Bilinear interpolation
        for (int y = 0; y < dstH; y++)
        {
            float fy = (y + 0.5f) * scaleY - 0.5f;
            fy = Math.Clamp(fy, 0f, srcH - 1f);
            int y0 = (int)MathF.Floor(fy);
            int y1 = Math.Min(srcH - 1, y0 + 1);
            float ty = fy - y0;

            for (int x = 0; x < dstW; x++)
            {
                float fx = (x + 0.5f) * scaleX - 0.5f;
                fx = Math.Clamp(fx, 0f, srcW - 1f);
                int x0 = (int)MathF.Floor(fx);
                int x1 = Math.Min(srcW - 1, x0 + 1);
                float tx = fx - x0;

                float v00 = src[y0 * srcW + x0];
                float v10 = src[y0 * srcW + x1];
                float v01 = src[y1 * srcW + x0];
                float v11 = src[y1 * srcW + x1];

                float top = v00 + (v10 - v00) * tx;
                float bot = v01 + (v11 - v01) * tx;
                dst[y * dstW + x] = top + (bot - top) * ty;
            }
        }
        return dst;
    }

    /// <summary>단일 채널 그리드에서 중앙 차분 기반 Sobel 그래디언트(Gx, Gy)를 계산한다.</summary>
    public static void ComputeSobel(float[] grid, int w, int h, out float[] gx, out float[] gy)
    {
        gx = new float[w * h];
        gy = new float[w * h];
        if (w < 3 || h < 3)
            return;

        for (int y = 1; y < h - 1; y++)
        {
            int r0 = (y - 1) * w;
            int r1 = y * w;
            int r2 = (y + 1) * w;
            for (int x = 1; x < w - 1; x++)
            {
                float tl = grid[r0 + x - 1], tc = grid[r0 + x], tr = grid[r0 + x + 1];
                float ml = grid[r1 + x - 1], mr = grid[r1 + x + 1];
                float bl = grid[r2 + x - 1], bc = grid[r2 + x], br = grid[r2 + x + 1];

                gx[r1 + x] = (tr + 2f * mr + br) - (tl + 2f * ml + bl);
                gy[r1 + x] = (bl + 2f * bc + br) - (tl + 2f * tc + tr);
            }
        }
    }

    /// <summary>PixelBuffer의 ROI에서 Alpha(0..1) 및 Premultiplied Luma(0..1) 채널을 추출한다.</summary>
    public static void ExtractRoiChannels(
        PixelBuffer image,
        int x0,
        int y0,
        int w,
        int h,
        out float[] alpha,
        out float[] premulLuma)
    {
        alpha = new float[w * h];
        premulLuma = new float[w * h];
        var data = image.Data;

        for (int y = 0; y < h; y++)
        {
            int srcRow = (y0 + y) * image.Stride + x0 * 4;
            int dstRow = y * w;
            for (int x = 0; x < w; x++)
            {
                int o = srcRow + x * 4;
                float a = data[o + 3] * (1f / 255f);
                float lum = (data[o] + data[o + 1] + data[o + 2]) * (1f / (3f * 255f));
                alpha[dstRow + x] = a;
                premulLuma[dstRow + x] = lum * a;
            }
        }
    }
}
