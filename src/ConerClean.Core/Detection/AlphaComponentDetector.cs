using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Detection;

/// <summary>
/// 투명 PNG 우측 하단 코너에서 메인 피사체와 분리되어 떠 있는 고립 워터마크를 탐색한다.
/// 원본 투명 합성 PNG는 물론, 배경 제거(누끼) 후 뭉개지거나 리사이즈된 워터마크까지 감지한다.
/// </summary>
public sealed class AlphaComponentDetector
{
    private readonly TemplateBank _templates;

    /// <summary>미세 배경 안개(A=1~3)를 무시하고 컴포넌트에 포함할 최소 알파.</summary>
    private const byte ComponentAlphaThreshold = 12;

    public AlphaComponentDetector(TemplateBank templates)
    {
        _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    }

    public DetectionResult? Detect(PixelBuffer image)
    {
        // 우측 하단 ROI (가로·세로 하위 30%, 최소 256px ~ 최대 512px)
        int roiW = Math.Min(image.Width, Math.Clamp((int)(image.Width * 0.30), 256, 512));
        int roiH = Math.Min(image.Height, Math.Clamp((int)(image.Height * 0.30), 256, 512));
        int roiX = image.Width - roiW;
        int roiY = image.Height - roiH;

        // ROI 내 투명 픽셀 비율이 15% 미만이면 투명 배경 이미지가 아님
        if (image.TransparentRatioInRect(roiX, roiY, roiW, roiH, alphaThreshold: 8) < 0.15)
            return null;

        // 8-연결 Connected Component Labeling (BFS)
        var visited = new bool[roiW * roiH];
        var queue = new Queue<int>(256);
        var data = image.Data;

        DetectionResult? best = null;
        int maxAllowedDim = Math.Min(160, Math.Min(image.Width, image.Height) / 3);

        for (int ly = 0; ly < roiH; ly++)
        {
            for (int lx = 0; lx < roiW; lx++)
            {
                int startIdx = ly * roiW + lx;
                if (visited[startIdx]) continue;

                byte a0 = data[(roiY + ly) * image.Stride + (roiX + lx) * 4 + 3];
                if (a0 < ComponentAlphaThreshold)
                {
                    visited[startIdx] = true;
                    continue;
                }

                // BFS로 컴포넌트 수집
                visited[startIdx] = true;
                queue.Enqueue(startIdx);
                var pixels = new List<int>(1024);

                int minX = lx, maxX = lx, minY = ly, maxY = ly;
                bool touchesInnerEdge = false;
                byte maxA = a0;
                long sumR = 0, sumG = 0, sumB = 0, sumA = 0;

                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    pixels.Add(cur);
                    int cx = cur % roiW;
                    int cy = cur / roiW;

                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;
                    if (cx == 0 || cy == 0) touchesInnerEdge = true;

                    int o = (roiY + cy) * image.Stride + (roiX + cx) * 4;
                    byte b = data[o], g = data[o + 1], r = data[o + 2], a = data[o + 3];
                    if (a > maxA) maxA = a;
                    sumB += b; sumG += g; sumR += r; sumA += a;

                    // 8방향 이웃
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = cy + dy;
                        if (ny < 0 || ny >= roiH) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = cx + dx;
                            if (nx < 0 || nx >= roiW) continue;
                            int nIdx = ny * roiW + nx;
                            if (visited[nIdx]) continue;

                            byte na = data[(roiY + ny) * image.Stride + (roiX + nx) * 4 + 3];
                            if (na >= ComponentAlphaThreshold)
                            {
                                visited[nIdx] = true;
                                queue.Enqueue(nIdx);
                            }
                        }
                    }
                }

                // ROI 상단/좌측 경계에 닿은 컴포넌트는 메인 피사체 일부이므로 제외
                if (touchesInnerEdge)
                    continue;

                int bw = maxX - minX + 1;
                int bh = maxY - minY + 1;
                if (bw < 10 || bh < 10 || bw > maxAllowedDim || bh > maxAllowedDim)
                    continue;

                double aspect = (double)bw / bh;
                if (aspect < 0.5 || aspect > 2.0)
                    continue;

                // 컴포넌트 중심 기준 정사각형 패치(안티앨리어싱 테두리 ±2px 포함) 추출 후 별 템플릿과 NCC 비교
                int sqSize = Math.Clamp(Math.Max(bw, bh), 12, maxAllowedDim);
                int gx0 = roiX + minX - (sqSize - bw) / 2;
                int gy0 = roiY + minY - (sqSize - bh) / 2;
                gx0 = Math.Clamp(gx0, 0, image.Width - sqSize);
                gy0 = Math.Clamp(gy0, 0, image.Height - sqSize);

                // 크기·위치 미세 보정 (±2px, 크기 ±2px)으로 최고 NCC 탐색
                var (bestX, bestY, bestSize, starNcc) = RefineStarAlphaMatch(image, gx0, gy0, sqSize, maxAllowedDim);

                // 별 모양 유사도 판정
                double fillRatio = (double)pixels.Count / (bw * bh);
                double avgBright = (sumR + sumG + sumB) / (3.0 * pixels.Count * 255.0);
                bool isStarMatch = starNcc >= 0.55;
                // 누끼로 뭉개진 코너 별/로고 보조 판정 (매우 엄격하게 오탐 방지)
                bool isDegradedCornerMark = starNcc >= 0.35
                    && fillRatio is >= 0.18 and <= 0.72
                    && avgBright >= 0.55
                    && aspect is >= 0.75 and <= 1.33;

                if (!isStarMatch && !isDegradedCornerMark)
                    continue;

                // 마스크 생성: 컴포넌트 픽셀 + 2px 안티앨리어싱 확장 (배경 A=1~11 잔여 포함 정리)
                int pad = 2;
                int mx0 = Math.Max(0, roiX + minX - pad);
                int my0 = Math.Max(0, roiY + minY - pad);
                int mx1 = Math.Min(image.Width - 1, roiX + maxX + pad);
                int my1 = Math.Min(image.Height - 1, roiY + maxY + pad);
                int mw = mx1 - mx0 + 1;
                int mh = my1 - my0 + 1;

                // 외곽 링 투명도 확인 (본체와 실제로 분리되어 있는지 재검증)
                double ringTrans = RingTransparentRatio(image, mx0, my0, mw, mh, alphaThreshold: 12);
                if (ringTrans < 0.85)
                    continue;

                float[]? customMask = null;
                int resX, resY, resW, resH;
                if (starNcc >= 0.85 && bestSize == sqSize)
                {
                    // 정밀한 별 매칭: 정확한 템플릿 좌표/크기 사용
                    resX = bestX;
                    resY = bestY;
                    resW = bestSize;
                    resH = bestSize;
                }
                else
                {
                    // 누끼/변형 고립 마크: 컴포넌트 기반 확장 마스크 생성
                    resX = mx0;
                    resY = my0;
                    resW = mw;
                    resH = mh;
                    customMask = BuildComponentMask(pixels, roiW, roiX, roiY, mx0, my0, mw, mh, dilateRadius: 2);
                }

                double confidence = Math.Clamp(starNcc * 0.85 + ringTrans * 0.15, 0.0, 1.0);
                var candidate = new DetectionResult(
                    resX,
                    resY,
                    resW,
                    resH,
                    confidence,
                    DetectionMethod.AlphaIsolatedComponent,
                    maxA / 255f,
                    EdgeRatio: 0.0,
                    IsTransparentBackground: true,
                    CustomMask: customMask);

                if (best is null || candidate.Confidence > best.Confidence)
                    best = candidate;
            }
        }

        return best;
    }

    private (int X, int Y, int Size, double Ncc) RefineStarAlphaMatch(
        PixelBuffer image,
        int baseX,
        int baseY,
        int baseSize,
        int maxAllowedDim)
    {
        int bestX = baseX, bestY = baseY, bestSize = baseSize;
        double bestNcc = -1.0;

        int[] sizeCandidates = [baseSize, baseSize + 2, baseSize - 2, baseSize + 4];
        foreach (int rawSize in sizeCandidates)
        {
            int sz = Math.Clamp(rawSize, 12, maxAllowedDim);
            if (sz > image.Width || sz > image.Height) continue;
            var tpl = _templates.Get(sz);
            if (tpl.Variance <= 1e-6) continue;

            int delta = (sz - baseSize) / 2;
            int cx = baseX - delta;
            int cy = baseY - delta;

            for (int dy = -2; dy <= 2; dy++)
            {
                int y0 = cy + dy;
                if (y0 < 0 || y0 + sz > image.Height) continue;
                for (int dx = -2; dx <= 2; dx++)
                {
                    int x0 = cx + dx;
                    if (x0 < 0 || x0 + sz > image.Width) continue;

                    double ncc = ComputeAlphaNcc(image, tpl, x0, y0);
                    if (ncc > bestNcc)
                    {
                        bestNcc = ncc;
                        bestX = x0;
                        bestY = y0;
                        bestSize = sz;
                    }
                }
            }
        }

        return (bestX, bestY, bestSize, bestNcc);
    }

    private static double ComputeAlphaNcc(PixelBuffer image, ShapeTemplate tpl, int x0, int y0)
    {
        int size = tpl.Size;
        int n = size * size;
        var data = image.Data;
        double sum = 0, sumSq = 0, cov = 0;

        for (int y = 0; y < size; y++)
        {
            int srcRow = (y0 + y) * image.Stride + x0 * 4;
            int tRow = y * size;
            for (int x = 0; x < size; x++)
            {
                double a = data[srcRow + x * 4 + 3] * (1.0 / 255.0);
                sum += a;
                sumSq += a * a;
                cov += a * tpl.Centered[tRow + x];
            }
        }

        double aVar = sumSq - sum * sum / n;
        if (aVar <= 1e-7) return 0;
        return cov / Math.Sqrt(aVar * tpl.Variance);
    }

    private static double RingTransparentRatio(PixelBuffer image, int x0, int y0, int w, int h, byte alphaThreshold)
    {
        int total = 0, trans = 0;
        var data = image.Data;

        // 상·하단 테두리
        for (int x = x0; x < x0 + w; x++)
        {
            total += 2;
            if (data[y0 * image.Stride + x * 4 + 3] <= alphaThreshold) trans++;
            if (data[(y0 + h - 1) * image.Stride + x * 4 + 3] <= alphaThreshold) trans++;
        }
        // 좌·우 테두리
        for (int y = y0 + 1; y < y0 + h - 1; y++)
        {
            total += 2;
            if (data[y * image.Stride + x0 * 4 + 3] <= alphaThreshold) trans++;
            if (data[y * image.Stride + (x0 + w - 1) * 4 + 3] <= alphaThreshold) trans++;
        }

        return total > 0 ? (double)trans / total : 0;
    }

    private static float[] BuildComponentMask(
        List<int> pixels,
        int roiW,
        int roiX,
        int roiY,
        int mx0,
        int my0,
        int mw,
        int mh,
        int dilateRadius)
    {
        var mask = new float[mw * mh];
        foreach (int idx in pixels)
        {
            int gx = roiX + (idx % roiW);
            int gy = roiY + (idx / roiW);
            int lx = gx - mx0;
            int ly = gy - my0;

            for (int dy = -dilateRadius; dy <= dilateRadius; dy++)
            {
                int ny = ly + dy;
                if (ny < 0 || ny >= mh) continue;
                for (int dx = -dilateRadius; dx <= dilateRadius; dx++)
                {
                    int nx = lx + dx;
                    if (nx < 0 || nx >= mw) continue;
                    mask[ny * mw + nx] = 1f;
                }
            }
        }
        return mask;
    }
}
