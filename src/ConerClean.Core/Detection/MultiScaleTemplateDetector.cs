using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Detection;

/// <summary>
/// 다중 채널(Alpha · Premultiplied 밝기 · Sobel 에지 방향) 및 다중 스케일(표준 규격 우선 + 연속 피라미드)로
/// 우측 하단 워터마크 위치·크기·불투명도를 정밀 탐지한다.
/// </summary>
public sealed class MultiScaleTemplateDetector
{
    private readonly TemplateBank _templates;

    /// <summary>실측 확인된 표준 규격 (Size, Margin). 우선 정밀 탐색 대상.</summary>
    private static readonly (int Size, int Margin)[] KnownSpecs =
    [
        (96, 64), // 구형 대형 (>1024px)
        (48, 96), // 신형 중형 (투명 PNG · 신형 불투명 PNG)
        (48, 32), // 구형 소형
        (24, 48), // 신형 소형 (GIF 360x640 등)
        (32, 32), // 소형 변형
        (24, 24), // 초소형 변형
    ];

    /// <summary>리사이즈·비표준 이미지 대응 연속 스케일 피라미드.</summary>
    private static readonly int[] PyramidScales = [16, 20, 24, 28, 32, 38, 44, 48, 56, 64, 76, 88, 96, 112, 128];

    public MultiScaleTemplateDetector(TemplateBank templates)
    {
        _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    }

    public DetectionResult? Detect(PixelBuffer image)
    {
        if (image.Width < 48 || image.Height < 48)
            return null;

        int maxSize = Math.Min(128, Math.Min(image.Width, image.Height) / 3);
        int roiW = Math.Min(image.Width, Math.Clamp((int)(image.Width * 0.35), 256, 512));
        int roiH = Math.Min(image.Height, Math.Clamp((int)(image.Height * 0.35), 256, 512));
        int roiX = image.Width - roiW;
        int roiY = image.Height - roiH;

        ImageMath.ExtractRoiChannels(image, roiX, roiY, roiW, roiH, out var alpha, out var premulY);
        bool hasAlpha = image.HasTransparencyInRect(roiX, roiY, roiW, roiH);

        ImageMath.ComputeSobel(premulY, roiW, roiH, out var lumaGx, out var lumaGy);
        float[]? alphaGx = null, alphaGy = null;
        if (hasAlpha)
            ImageMath.ComputeSobel(alpha, roiW, roiH, out alphaGx, out alphaGy);

        var ctx = new RoiContext(roiX, roiY, roiW, roiH, alpha, premulY, lumaGx, lumaGy, alphaGx, alphaGy, hasAlpha);

        // 1단계: 알려진 표준 규격 주변(±6px) 정밀 탐색 (Fast Path)
        DetectionResult? bestFast = null;
        foreach (var (size, margin) in KnownSpecs)
        {
            if (size > maxSize) continue;
            int dx = image.Width - margin - size;
            int dy = image.Height - margin - size;
            if (dx < 0 || dy < 0) continue;

            // 표준 위치가 ROI 안인지 확인
            if (dx < roiX || dy < roiY) continue;

            var tpl = _templates.Get(size);
            var hit = SearchWindow(ctx, image, tpl, dx - 6, dy - 6, dx + 6, dy + 6, step: 1, isKnownSpec: true);
            if (hit is not null && (bestFast is null || hit.Confidence > bestFast.Confidence))
                bestFast = hit;
        }

        if (bestFast is not null && bestFast.Confidence >= 0.55)
            return bestFast;

        // 2단계: 다중 스케일 피라미드 탐색 (General Path — 리사이즈/크롭/비표준 위치 대응)
        DetectionResult? bestGeneral = bestFast;
        foreach (int size in PyramidScales)
        {
            if (size > maxSize) continue;
            var tpl = _templates.Get(size);

            int step = size >= 48 ? 3 : 2;
            var coarse = FindBestRawScore(ctx, tpl, roiX, roiY, image.Width - size, image.Height - size, step);
            if (coarse.RawScore < 0.25)
                continue;

            // 최고점 주변 ±step 1px 정밀 탐색 및 검증
            var hit = SearchWindow(
                ctx, image, tpl,
                coarse.X - step - 1, coarse.Y - step - 1,
                coarse.X + step + 1, coarse.Y + step + 1,
                step: 1, isKnownSpec: false);

            if (hit is not null && (bestGeneral is null || hit.Confidence > bestGeneral.Confidence))
                bestGeneral = hit;
        }

        // General Path에서 찾은 최적 스케일 주변 ±2px 스케일 미세 보정
        if (bestGeneral is not null && bestGeneral.Method != DetectionMethod.AlphaTemplateMatch)
        {
            int s0 = bestGeneral.Size;
            for (int ds = -2; ds <= 2; ds += 2)
            {
                if (ds == 0) continue;
                int s = s0 + ds;
                if (s < 16 || s > maxSize) continue;
                var tpl = _templates.Get(s);
                var hit = SearchWindow(
                    ctx, image, tpl,
                    bestGeneral.X - 3, bestGeneral.Y - 3,
                    bestGeneral.X + 3, bestGeneral.Y + 3,
                    step: 1, isKnownSpec: false);
                if (hit is not null && hit.Confidence > bestGeneral.Confidence)
                    bestGeneral = hit;
            }
        }

        return bestGeneral;
    }

    private static DetectionResult? SearchWindow(
        RoiContext ctx,
        PixelBuffer image,
        ShapeTemplate tpl,
        int x0,
        int y0,
        int x1,
        int y1,
        int step,
        bool isKnownSpec)
    {
        var raw = FindBestRawScore(ctx, tpl, x0, y0, x1, y1, step);
        if (raw.RawScore < (isKnownSpec ? 0.20 : 0.35))
            return null;

        // 알파 채널 기반 고신뢰 매칭 (원본 투명 합성, 피사체 경계 겹침 포함)
        if (raw.FromAlpha && raw.AlphaNcc >= 0.65 && raw.AlphaGrad >= 0.40)
        {
            var est = AlphaEstimator.Estimate(image, tpl, raw.X, raw.Y);
            if (est.Alpha >= 0.08f && est.EdgeRatio <= 0.75)
            {
                bool bgTrans = image.TransparentRatioInRect(raw.X, raw.Y, tpl.Size, tpl.Size, 8) >= 0.25;
                double conf = Math.Clamp(0.5 * raw.AlphaNcc + 0.3 * raw.AlphaGrad + 0.2 * (1.0 - Math.Min(1.0, est.EdgeRatio)), 0, 1);
                return new DetectionResult(
                    raw.X, raw.Y, tpl.Size, tpl.Size,
                    conf, DetectionMethod.AlphaTemplateMatch,
                    est.Alpha, est.EdgeRatio, bgTrans);
            }
        }

        // 불투명/복합 배경 검증: 국소 알파 강도 추정 + 테두리 감소 검증
        var lumaEst = AlphaEstimator.Estimate(image, tpl, raw.X, raw.Y);

        // 1) 선형 합성 정합 (역합성 시 테두리가 확실히 줄어듦)
        double minGrad = isKnownSpec ? 0.26 : 0.40;
        double maxEdgeRatio = isKnownSpec ? 0.84 : 0.78;
        bool passLinear = (raw.LumaGrad >= minGrad || raw.LumaNcc >= (isKnownSpec ? 0.34 : 0.52))
            && lumaEst.Alpha >= 0.14f
            && lumaEst.EdgeRatio <= maxEdgeRatio
            && lumaEst.InitialGradAlign >= 0.20;

        // 2) 비선형 변형·불투명 마크 (역합성이 완벽히 안 먹혀도 별 윤곽선이 매우 선명함 → Tier 3 인페인팅 대상)
        bool passStrongShape = raw.LumaGrad >= (isKnownSpec ? 0.52 : 0.65)
            && raw.LumaNcc >= (isKnownSpec ? 0.48 : 0.58)
            && lumaEst.InitialGradAlign >= 0.45;

        if (!passLinear && !passStrongShape)
            return null;

        double edgeBonus = passLinear ? (1.0 - Math.Min(1.0, lumaEst.EdgeRatio)) : 0.25;
        double confidence = Math.Clamp(
            0.42 * Math.Max(0, raw.LumaGrad) +
            0.28 * Math.Max(0, raw.LumaNcc) +
            0.30 * edgeBonus,
            0.0, 1.0);

        // 알려진 표준 규격에 미세 가산점 (동점 시 표준 규격 우선)
        if (isKnownSpec)
            confidence = Math.Min(1.0, confidence + 0.04);

        bool isTransBg = image.TransparentRatioInRect(raw.X, raw.Y, tpl.Size, tpl.Size, 8) >= 0.35;
        return new DetectionResult(
            raw.X, raw.Y, tpl.Size, tpl.Size,
            confidence,
            DetectionMethod.MultiChannelTemplate,
            lumaEst.Alpha > 0f ? lumaEst.Alpha : 0.35f,
            lumaEst.EdgeRatio,
            isTransBg);
    }

    private readonly record struct RawCandidate(
        int X, int Y, double RawScore,
        double LumaNcc, double LumaGrad,
        double AlphaNcc, double AlphaGrad,
        bool FromAlpha);

    private static RawCandidate FindBestRawScore(
        RoiContext ctx,
        ShapeTemplate tpl,
        int x0, int y0, int x1, int y1,
        int step)
    {
        int size = tpl.Size;
        int minX = Math.Clamp(x0, ctx.RoiX, ctx.RoiX + ctx.RoiW - size);
        int maxX = Math.Clamp(x1, ctx.RoiX, ctx.RoiX + ctx.RoiW - size);
        int minY = Math.Clamp(y0, ctx.RoiY, ctx.RoiY + ctx.RoiH - size);
        int maxY = Math.Clamp(y1, ctx.RoiY, ctx.RoiY + ctx.RoiH - size);

        var best = new RawCandidate(minX, minY, -1.0, 0, 0, 0, 0, false);

        for (int gy = minY; gy <= maxY; gy += step)
        {
            int ly = gy - ctx.RoiY;
            for (int gx = minX; gx <= maxX; gx += step)
            {
                int lx = gx - ctx.RoiX;

                double lNcc = ComputeNcc(ctx.PremulY, ctx.RoiW, lx, ly, tpl);
                double lGrad = ComputeGradAlign(ctx.LumaGx, ctx.LumaGy, ctx.RoiW, lx, ly, tpl);
                double lScore = 0.60 * lGrad + 0.40 * lNcc;

                double aNcc = 0, aGrad = 0, aScore = -1.0;
                if (ctx.HasAlpha && ctx.AlphaGx is not null && ctx.AlphaGy is not null)
                {
                    aNcc = ComputeNcc(ctx.Alpha, ctx.RoiW, lx, ly, tpl);
                    aGrad = ComputeGradAlign(ctx.AlphaGx, ctx.AlphaGy, ctx.RoiW, lx, ly, tpl);
                    aScore = 0.55 * aNcc + 0.45 * aGrad;
                }

                bool fromAlpha = aScore > lScore && aNcc > 0.4;
                double score = fromAlpha ? aScore : lScore;
                if (score > best.RawScore)
                {
                    best = new RawCandidate(gx, gy, score, lNcc, lGrad, aNcc, aGrad, fromAlpha);
                }
            }
        }

        return best;
    }

    private static double ComputeNcc(float[] channel, int stride, int lx, int ly, ShapeTemplate tpl)
    {
        int size = tpl.Size;
        int n = size * size;
        var centered = tpl.Centered;
        double sum = 0, sumSq = 0, cov = 0;

        for (int y = 0; y < size; y++)
        {
            int cRow = (ly + y) * stride + lx;
            int tRow = y * size;
            for (int x = 0; x < size; x++)
            {
                double v = channel[cRow + x];
                sum += v;
                sumSq += v * v;
                cov += v * centered[tRow + x];
            }
        }

        double vVar = sumSq - sum * sum / n;
        if (vVar <= 1e-8) return 0;
        return cov / Math.Sqrt(vVar * tpl.Variance);
    }

    private static double ComputeGradAlign(float[] gx, float[] gy, int stride, int lx, int ly, ShapeTemplate tpl)
    {
        int size = tpl.Size;
        var tx = tpl.GradX;
        var ty = tpl.GradY;
        double dot = 0, imgEnergy = 0;

        for (int y = 1; y < size - 1; y++)
        {
            int cRow = (ly + y) * stride + lx;
            int tRow = y * size;
            for (int x = 1; x < size - 1; x++)
            {
                float tgx = tx[tRow + x];
                float tgy = ty[tRow + x];
                if (tgx * tgx + tgy * tgy < 1e-4f)
                    continue;

                float igx = gx[cRow + x];
                float igy = gy[cRow + x];
                dot += igx * tgx + igy * tgy;
                imgEnergy += igx * igx + igy * igy;
            }
        }

        if (imgEnergy <= 1e-8 || tpl.GradEnergy <= 1e-8)
            return 0;
        return dot / Math.Sqrt(imgEnergy * tpl.GradEnergy);
    }

    private sealed record RoiContext(
        int RoiX,
        int RoiY,
        int RoiW,
        int RoiH,
        float[] Alpha,
        float[] PremulY,
        float[] LumaGx,
        float[] LumaGy,
        float[]? AlphaGx,
        float[]? AlphaGy,
        bool HasAlpha);
}
