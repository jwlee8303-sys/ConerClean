using ConerClean.Core.Imaging;

namespace ConerClean.Core.Removal;

/// <summary>
/// Tier 3: Fast Marching Method (Telea, 2004) 기반 순수 C# 경량 인페인터.
/// 역 알파 블렌딩이 불가능한 불투명·리사이즈·강압축 마크나 수동 선택 영역을
/// 외곽 경계에서 안쪽으로 거리장(T)을 전파하며 자연스럽게 복원한다.
/// </summary>
public sealed class TeleaInpainter : IInpainter
{
    private const byte Known = 0;
    private const byte Band = 1;
    private const byte Inside = 2;

    /// <summary>픽셀 복원 시 참조할 이웃 반경(px).</summary>
    public int Radius { get; init; } = 5;

    public void Inpaint(PixelBuffer image, int x0, int y0, int w, int h, bool[] mask)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(mask);
        if (mask.Length != w * h)
            throw new ArgumentException("mask 길이가 w*h와 일치해야 합니다.", nameof(mask));

        // 마스크 주변에 반경 + 2 여유 패딩을 둔 로컬 작업 영역 구성
        int pad = Radius + 3;
        int rx0 = Math.Max(0, x0 - pad);
        int ry0 = Math.Max(0, y0 - pad);
        int rx1 = Math.Min(image.Width, x0 + w + pad);
        int ry1 = Math.Min(image.Height, y0 + h + pad);
        int rw = rx1 - rx0;
        int rh = ry1 - ry0;
        if (rw <= 2 || rh <= 2) return;

        int n = rw * rh;
        var flags = new byte[n];
        var dist = new float[n];
        var bufB = new float[n];
        var bufG = new float[n];
        var bufR = new float[n];
        var bufA = new float[n];

        var data = image.Data;
        for (int y = 0; y < rh; y++)
        {
            int gy = ry0 + y;
            int srcRow = gy * image.Stride;
            int dstRow = y * rw;
            for (int x = 0; x < rw; x++)
            {
                int gx = rx0 + x;
                int o = srcRow + gx * 4;
                int idx = dstRow + x;
                bufB[idx] = data[o];
                bufG[idx] = data[o + 1];
                bufR[idx] = data[o + 2];
                bufA[idx] = data[o + 3];
                flags[idx] = Known;
                dist[idx] = 0f;
            }
        }

        // 마스크 내부 표시
        int insideCount = 0;
        for (int my = 0; my < h; my++)
        {
            int gy = y0 + my;
            if (gy < ry0 || gy >= ry1) continue;
            int ly = gy - ry0;
            for (int mx = 0; mx < w; mx++)
            {
                if (!mask[my * w + mx]) continue;
                int gx = x0 + mx;
                if (gx < rx0 || gx >= rx1) continue;
                int lx = gx - rx0;
                int idx = ly * rw + lx;
                flags[idx] = Inside;
                dist[idx] = 1e6f;
                insideCount++;
            }
        }

        if (insideCount == 0)
            return;

        // 초기 BAND(Known과 인접한 Inside 픽셀) 구성
        var heap = new PriorityQueue<int, float>(insideCount);
        int[] dx4 = [-1, 1, 0, 0];
        int[] dy4 = [0, 0, -1, 1];

        for (int y = 0; y < rh; y++)
        {
            for (int x = 0; x < rw; x++)
            {
                int idx = y * rw + x;
                if (flags[idx] != Inside) continue;

                bool adjKnown = false;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + dx4[d], ny = y + dy4[d];
                    if (nx >= 0 && nx < rw && ny >= 0 && ny < rh && flags[ny * rw + nx] == Known)
                    {
                        adjKnown = true;
                        break;
                    }
                }
                if (adjKnown)
                {
                    flags[idx] = Band;
                    dist[idx] = 1f;
                    heap.Enqueue(idx, 1f);
                }
            }
        }

        // Fast Marching 전파
        while (heap.TryDequeue(out int idx, out float tVal))
        {
            if (flags[idx] == Known)
                continue;

            int x = idx % rw;
            int y = idx / rw;

            InpaintPixel(x, y, rw, rh, flags, dist, bufB, bufG, bufR, bufA);
            flags[idx] = Known;

            for (int d = 0; d < 4; d++)
            {
                int nx = x + dx4[d], ny = y + dy4[d];
                if (nx < 0 || nx >= rw || ny < 0 || ny >= rh) continue;
                int nIdx = ny * rw + nx;
                if (flags[nIdx] == Known) continue;

                float newT = SolveEikonal(nx, ny, rw, rh, flags, dist);
                if (flags[nIdx] == Inside || newT < dist[nIdx])
                {
                    dist[nIdx] = newT;
                    flags[nIdx] = Band;
                    heap.Enqueue(nIdx, newT);
                }
            }
        }

        // 복원된 픽셀만 원본 버퍼에 반영
        for (int my = 0; my < h; my++)
        {
            int gy = y0 + my;
            if (gy < ry0 || gy >= ry1) continue;
            int ly = gy - ry0;
            for (int mx = 0; mx < w; mx++)
            {
                if (!mask[my * w + mx]) continue;
                int gx = x0 + mx;
                if (gx < rx0 || gx >= rx1) continue;
                int lx = gx - rx0;
                int idx = ly * rw + lx;
                int o = image.OffsetOf(gx, gy);
                data[o]     = (byte)Math.Clamp(MathF.Round(bufB[idx]), 0f, 255f);
                data[o + 1] = (byte)Math.Clamp(MathF.Round(bufG[idx]), 0f, 255f);
                data[o + 2] = (byte)Math.Clamp(MathF.Round(bufR[idx]), 0f, 255f);
                data[o + 3] = (byte)Math.Clamp(MathF.Round(bufA[idx]), 0f, 255f);
            }
        }
    }

    private void InpaintPixel(
        int x, int y, int rw, int rh,
        byte[] flags, float[] dist,
        float[] bufB, float[] bufG, float[] bufR, float[] bufA)
    {
        int idx = y * rw + x;
        float gradTx = 0f, gradTy = 0f;
        if (x > 0 && x < rw - 1 && flags[idx - 1] == Known && flags[idx + 1] == Known)
            gradTx = (dist[idx + 1] - dist[idx - 1]) * 0.5f;
        else if (x > 0 && flags[idx - 1] == Known)
            gradTx = dist[idx] - dist[idx - 1];
        else if (x < rw - 1 && flags[idx + 1] == Known)
            gradTx = dist[idx + 1] - dist[idx];

        if (y > 0 && y < rh - 1 && flags[idx - rw] == Known && flags[idx + rw] == Known)
            gradTy = (dist[idx + rw] - dist[idx - rw]) * 0.5f;
        else if (y > 0 && flags[idx - rw] == Known)
            gradTy = dist[idx] - dist[idx - rw];
        else if (y < rh - 1 && flags[idx + rw] == Known)
            gradTy = dist[idx + rw] - dist[idx];

        int rad = Radius;
        int radSq = rad * rad;
        float tP = dist[idx];

        double wSum = 0;
        double sumB = 0, sumG = 0, sumR = 0, sumA = 0;

        int yMin = Math.Max(0, y - rad);
        int yMax = Math.Min(rh - 1, y + rad);
        int xMin = Math.Max(0, x - rad);
        int xMax = Math.Min(rw - 1, x + rad);

        for (int ny = yMin; ny <= yMax; ny++)
        {
            int dy = y - ny;
            for (int nx = xMin; nx <= xMax; nx++)
            {
                int dx = x - nx;
                int d2 = dx * dx + dy * dy;
                if (d2 == 0 || d2 > radSq) continue;

                int nIdx = ny * rw + nx;
                if (flags[nIdx] != Known) continue;

                float dLen = MathF.Sqrt(d2);
                // 방향 가중치 + 거리 가중치 + 레벨셋 가중치 (Telea 공식)
                float dir = MathF.Abs(dx * gradTx + dy * gradTy) / dLen;
                if (dir < 1e-4f) dir = 1e-4f;
                float dst = 1f / (d2 * dLen);
                float lev = 1f / (1f + MathF.Abs(tP - dist[nIdx]));
                double w = dir * dst * lev;

                // 이웃 픽셀의 국소 그래디언트 보외 (일관된 방향성 유지)
                float gBx = 0, gBy = 0, gGx = 0, gGy = 0, gRx = 0, gRy = 0;
                if (nx > 0 && nx < rw - 1 && flags[nIdx - 1] == Known && flags[nIdx + 1] == Known)
                {
                    gBx = (bufB[nIdx + 1] - bufB[nIdx - 1]) * 0.5f;
                    gGx = (bufG[nIdx + 1] - bufG[nIdx - 1]) * 0.5f;
                    gRx = (bufR[nIdx + 1] - bufR[nIdx - 1]) * 0.5f;
                }
                if (ny > 0 && ny < rh - 1 && flags[nIdx - rw] == Known && flags[nIdx + rw] == Known)
                {
                    gBy = (bufB[nIdx + rw] - bufB[nIdx - rw]) * 0.5f;
                    gGy = (bufG[nIdx + rw] - bufG[nIdx - rw]) * 0.5f;
                    gRy = (bufR[nIdx + rw] - bufR[nIdx - rw]) * 0.5f;
                }

                // 과도한 오버슈트 방지를 위해 그래디언트 보외는 완만하게 적용
                float damp = 0.25f;
                double estB = Math.Clamp(bufB[nIdx] + damp * (gBx * dx + gBy * dy), 0, 255);
                double estG = Math.Clamp(bufG[nIdx] + damp * (gGx * dx + gGy * dy), 0, 255);
                double estR = Math.Clamp(bufR[nIdx] + damp * (gRx * dx + gRy * dy), 0, 255);

                wSum += w;
                sumB += w * estB;
                sumG += w * estG;
                sumR += w * estR;
                sumA += w * bufA[nIdx];
            }
        }

        if (wSum > 0)
        {
            bufB[idx] = (float)(sumB / wSum);
            bufG[idx] = (float)(sumG / wSum);
            bufR[idx] = (float)(sumR / wSum);
            bufA[idx] = (float)(sumA / wSum);
        }
    }

    private static float SolveEikonal(int x, int y, int rw, int rh, byte[] flags, float[] dist)
    {
        float tx = 1e6f;
        if (x > 0 && flags[y * rw + x - 1] == Known) tx = MathF.Min(tx, dist[y * rw + x - 1]);
        if (x < rw - 1 && flags[y * rw + x + 1] == Known) tx = MathF.Min(tx, dist[y * rw + x + 1]);

        float ty = 1e6f;
        if (y > 0 && flags[(y - 1) * rw + x] == Known) ty = MathF.Min(ty, dist[(y - 1) * rw + x]);
        if (y < rh - 1 && flags[(y + 1) * rw + x] == Known) ty = MathF.Min(ty, dist[(y + 1) * rw + x]);

        if (tx >= 1e5f) return ty + 1f;
        if (ty >= 1e5f) return tx + 1f;

        float diff = MathF.Abs(tx - ty);
        if (diff >= 1f)
            return MathF.Min(tx, ty) + 1f;

        return (tx + ty + MathF.Sqrt(2f - diff * diff)) * 0.5f;
    }
}
