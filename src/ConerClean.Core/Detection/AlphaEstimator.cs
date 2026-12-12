using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Detection;

/// <summary>
/// 탐지 후보 위치에서 워터마크 불투명도 강도 k ∈ (0, 1] 와
/// 역합성 후 별 테두리 에너지 감소 비율(EdgeRatio)을 자동 추정한다.
/// 구형(k≈0.504), 신형(k≈0.302), GIF(k≈0.30) 및 임의 불투명도에 사전 지식 없이 대응한다.
/// </summary>
public static class AlphaEstimator
{
    public readonly record struct EstimateResult(float Alpha, double EdgeRatio, double InitialGradAlign);

    private const float EdgeWeightMin = 0.08f;

    /// <summary>
    /// (x0, y0) 위치에서 최적의 불투명도 k*와 역합성 후/전 테두리 기울기 비율(EdgeRatio)을 추정한다.
    /// </summary>
    public static EstimateResult Estimate(PixelBuffer image, ShapeTemplate template, int x0, int y0)
    {
        int size = template.Size;
        if (x0 < 0 || y0 < 0 || x0 + size > image.Width || y0 + size > image.Height)
            return new(0f, double.PositiveInfinity, 0);

        // 패치의 Premultiplied Luma 및 Alpha 추출
        int n = size * size;
        var alphaPatch = new float[n];
        var premulB = new float[n];
        var premulG = new float[n];
        var premulR = new float[n];
        var premulY = new float[n];

        var data = image.Data;
        int transPixels = 0;
        for (int y = 0; y < size; y++)
        {
            int srcRow = (y0 + y) * image.Stride + x0 * 4;
            int dstRow = y * size;
            for (int x = 0; x < size; x++)
            {
                int o = srcRow + x * 4;
                float a = data[o + 3] * (1f / 255f);
                if (a < 0.98f) transPixels++;
                alphaPatch[dstRow + x] = a;
                premulB[dstRow + x] = data[o] * a;
                premulG[dstRow + x] = data[o + 1] * a;
                premulR[dstRow + x] = data[o + 2] * a;
                premulY[dstRow + x] = (premulB[dstRow + x] + premulG[dstRow + x] + premulR[dstRow + x]) / 3f;
            }
        }

        // 테두리 가중치(템플릿 기울기 크기) 미리 계산
        var edgeIdx = new List<int>(size * 6);
        var edgeW = new List<float>(size * 6);
        var edgeTx = new List<float>(size * 6);
        var edgeTy = new List<float>(size * 6);
        double tGradSqSum = 0;

        for (int y = 1; y < size - 1; y++)
        {
            for (int x = 1; x < size - 1; x++)
            {
                int idx = y * size + x;
                float tx = template.GradX[idx];
                float ty = template.GradY[idx];
                float w = MathF.Sqrt(tx * tx + ty * ty);
                if (w < EdgeWeightMin) continue;
                edgeIdx.Add(idx);
                edgeW.Add(w);
                edgeTx.Add(tx);
                edgeTy.Add(ty);
                tGradSqSum += tx * tx + ty * ty;
            }
        }

        if (edgeIdx.Count == 0 || tGradSqSum <= 1e-6)
            return new(0f, double.PositiveInfinity, 0);

        // 투명 배경/반투명 픽셀이 많은 경우: 알파 채널에서 직접 최적 k 탐색
        bool useAlphaChannel = transPixels > n * 0.25;
        if (useAlphaChannel)
        {
            double alphaBefore = ComputeEdgeEnergy(alphaPatch, size, edgeIdx, edgeW);
            double alphaInitAlign = ComputeGradAlign(alphaPatch, size, edgeIdx, edgeTx, edgeTy, tGradSqSum);

            // 내부 픽셀(S >= 0.9)의 알파 분포로부터 초기 추정 + 그리드 정밀 탐색
            float bestK = 0f;
            double bestEnergy = alphaBefore;

            for (int step = 10; step <= 95; step += 5)
            {
                float k = step * 0.01f;
                double e = EvaluateAlphaRestoreEnergy(alphaPatch, template, k, size, edgeIdx, edgeW);
                if (e < bestEnergy)
                {
                    bestEnergy = e;
                    bestK = k;
                }
            }
            // 최적점 주변 0.005 정밀 탐색
            float lo = Math.Max(0.05f, bestK - 0.05f);
            float hi = Math.Min(0.98f, bestK + 0.05f);
            for (float k = lo; k <= hi; k += 0.005f)
            {
                double e = EvaluateAlphaRestoreEnergy(alphaPatch, template, k, size, edgeIdx, edgeW);
                if (e < bestEnergy)
                {
                    bestEnergy = e;
                    bestK = k;
                }
            }

            double ratio = alphaBefore > 1e-6 ? bestEnergy / alphaBefore : double.PositiveInfinity;
            return new(bestK, ratio, alphaInitAlign);
        }

        // 불투명 영역: Premultiplied Luma 기반 비편향 Zero-Crossing + 에너지 검증 k 탐색
        double eBefore = ComputeEdgeEnergy(premulY, size, edgeIdx, edgeW);
        double initAlign = ComputeGradAlign(premulY, size, edgeIdx, edgeTx, edgeTy, tGradSqSum);
        if (eBefore <= 1e-6)
            return new(0f, double.PositiveInfinity, initAlign);

        var restored = new float[n];
        float bestAlpha = 0f;
        double bestE = eBefore;

        // 1) 비편향 추정: k를 증가시키며 GradAlign(restored(k), template)이 양(+)에서 0 이하로 처음 내려오는 지점 탐색
        //    (배경 디더링·텍스처의 1/(1-k) 증폭 편향에 영향받지 않음)
        float zeroCrossK = 0f;
        double zeroCrossE = eBefore;
        bool foundZeroCross = false;

        if (initAlign > 0.05)
        {
            double prevAlign = initAlign;
            for (int step = 10; step <= 85; step += 2)
            {
                float k = step * 0.01f;
                double e = EvaluateLumaRestore(premulB, premulG, premulR, template, k, size, edgeIdx, edgeW, restored);
                double align = ComputeGradAlign(restored, size, edgeIdx, edgeTx, edgeTy, tGradSqSum);

                if (e < bestE)
                {
                    bestE = e;
                    bestAlpha = k;
                }

                // 양에서 0 근처(<= 0.03)로 처음 도달한 지점을 포착
                if (!foundZeroCross && prevAlign > 0.03 && align <= 0.03)
                {
                    // 직전 구간 [k - 0.02, k]에서 0.005 단위로 정밀 보간
                    float refineBestK = k;
                    double refineBestAbs = Math.Abs(align);
                    double refineBestE = e;
                    for (float rk = Math.Max(0.08f, k - 0.02f); rk <= k; rk += 0.005f)
                    {
                        double re = EvaluateLumaRestore(premulB, premulG, premulR, template, rk, size, edgeIdx, edgeW, restored);
                        double ra = ComputeGradAlign(restored, size, edgeIdx, edgeTx, edgeTy, tGradSqSum);
                        if (Math.Abs(ra) < refineBestAbs)
                        {
                            refineBestAbs = Math.Abs(ra);
                            refineBestK = rk;
                            refineBestE = re;
                        }
                    }
                    zeroCrossK = refineBestK;
                    zeroCrossE = refineBestE;
                    foundZeroCross = true;
                }
                prevAlign = align;
            }
        }

        // Zero-Crossing 지점이 에너지를 유의미하게 줄이면 비편향 추정치 채택
        if (foundZeroCross && zeroCrossE < eBefore * 0.92)
        {
            return new(zeroCrossK, zeroCrossE / eBefore, initAlign);
        }

        // 폴백: 에너지 최소점 정밀 탐색
        if (bestAlpha > 0f)
        {
            float lo = Math.Max(0.08f, bestAlpha - 0.03f);
            float hi = Math.Min(0.90f, bestAlpha + 0.03f);
            for (float k = lo; k <= hi; k += 0.005f)
            {
                double e = EvaluateLumaRestore(premulB, premulG, premulR, template, k, size, edgeIdx, edgeW, restored);
                if (e < bestE)
                {
                    bestE = e;
                    bestAlpha = k;
                }
            }
        }

        return new(bestAlpha, bestE / eBefore, initAlign);
    }

    private static double EvaluateAlphaRestoreEnergy(
        float[] alphaPatch,
        ShapeTemplate template,
        float k,
        int size,
        List<int> edgeIdx,
        List<float> edgeW)
    {
        var restored = new float[alphaPatch.Length];
        for (int i = 0; i < alphaPatch.Length; i++)
        {
            float a = Math.Min(k * template.Values[i], 0.99f);
            restored[i] = a < 1e-4f
                ? alphaPatch[i]
                : Math.Clamp((alphaPatch[i] - a) / (1f - a), 0f, 1f);
        }
        return ComputeEdgeEnergy(restored, size, edgeIdx, edgeW);
    }

    private static double EvaluateLumaRestore(
        float[] premulB,
        float[] premulG,
        float[] premulR,
        ShapeTemplate template,
        float k,
        int size,
        List<int> edgeIdx,
        List<float> edgeW,
        float[] restored)
    {
        for (int i = 0; i < restored.Length; i++)
        {
            float a = Math.Min(k * template.Values[i], 0.99f);
            if (a < 1e-4f)
            {
                restored[i] = (premulB[i] + premulG[i] + premulR[i]) / 3f;
            }
            else
            {
                float inv = 1f / (1f - a);
                float a255 = a * 255f;
                float rb = Math.Clamp((premulB[i] - a255) * inv, 0f, 255f);
                float rg = Math.Clamp((premulG[i] - a255) * inv, 0f, 255f);
                float rr = Math.Clamp((premulR[i] - a255) * inv, 0f, 255f);
                restored[i] = (rb + rg + rr) / 3f;
            }
        }
        return ComputeEdgeEnergy(restored, size, edgeIdx, edgeW);
    }

    private static double ComputeEdgeEnergy(float[] grid, int size, List<int> edgeIdx, List<float> edgeW)
    {
        double sum = 0;
        for (int i = 0; i < edgeIdx.Count; i++)
        {
            int idx = edgeIdx[i];
            float gx = grid[idx + 1] - grid[idx - 1];
            float gy = grid[idx + size] - grid[idx - size];
            sum += edgeW[i] * MathF.Sqrt(gx * gx + gy * gy);
        }
        return sum;
    }

    private static double ComputeGradAlign(
        float[] grid,
        int size,
        List<int> edgeIdx,
        List<float> edgeTx,
        List<float> edgeTy,
        double tGradSqSum)
    {
        double dot = 0;
        double imgSqSum = 0;
        for (int i = 0; i < edgeIdx.Count; i++)
        {
            int idx = edgeIdx[i];
            float gx = grid[idx + 1] - grid[idx - 1];
            float gy = grid[idx + size] - grid[idx - size];
            dot += gx * edgeTx[i] + gy * edgeTy[i];
            imgSqSum += gx * gx + gy * gy;
        }
        if (imgSqSum <= 1e-8)
            return 0;
        return dot / Math.Sqrt(imgSqSum * tGradSqSum);
    }
}
