using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Detection;

/// <summary>
/// 단일 이미지(투명/불투명) 및 다중 프레임 애니메이션(GIF)을 통합 처리하는 최상위 워터마크 탐지기.
/// </summary>
public sealed class WatermarkDetector
{
    private readonly AlphaComponentDetector _alphaDetector;
    private readonly MultiScaleTemplateDetector _templateDetector;

    public WatermarkDetector(TemplateBank templates)
    {
        ArgumentNullException.ThrowIfNull(templates);
        _alphaDetector = new AlphaComponentDetector(templates);
        _templateDetector = new MultiScaleTemplateDetector(templates);
    }

    public DetectionResult? Detect(PixelBuffer image)
    {
        ArgumentNullException.ThrowIfNull(image);

        // 1순위: 투명 코너 고립 워터마크 탐지 (원본 투명 합성 + 누끼 후 고립 마크)
        var alphaHit = _alphaDetector.Detect(image);
        if (alphaHit is not null && alphaHit.Confidence >= 0.70)
            return alphaHit;

        // 2순위: 다중 채널 · 다중 스케일 형태 매칭 (불투명, 피사체 겹침, 리사이즈, 신형/구형 규격)
        var templateHit = _templateDetector.Detect(image);
        if (alphaHit is null)
            return templateHit;
        if (templateHit is null)
            return alphaHit;

        return alphaHit.Confidence >= templateHit.Confidence ? alphaHit : templateHit;
    }

    /// <summary>
    /// 애니메이션 GIF 등 다중 프레임 시퀀스에서 합의(Multi-Frame Consensus) 탐지를 수행한다.
    /// 일부 프레임이 흰 배경이라 대비가 약해도, 대비가 좋은 프레임들의 결과를 종합해
    /// 전 프레임에 공통 적용할 단일 워터마크 위치·크기·불투명도를 확정한다.
    /// </summary>
    public DetectionResult? DetectMultiFrame(IReadOnlyList<PixelBuffer> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count == 0)
            return null;
        if (frames.Count == 1)
            return Detect(frames[0]);

        // 탐색할 프레임 선정: 최대 16장 (어두운 우측 하단 코너를 가진 프레임 우선 + 첫 프레임 필수 포함)
        var indices = SelectRepresentativeFrames(frames, maxSamples: 16);
        var hits = new List<DetectionResult>();

        foreach (int idx in indices)
        {
            var hit = Detect(frames[idx]);
            if (hit is not null)
                hits.Add(hit);
        }

        if (hits.Count == 0)
            return null;

        // 위치·크기가 일치(±3px)하는 클러스터별 점수 집계
        DetectionResult? bestAnchor = null;
        double bestClusterScore = -1;
        List<DetectionResult>? bestCluster = null;

        foreach (var anchor in hits)
        {
            var cluster = hits.Where(h =>
                Math.Abs(h.X - anchor.X) <= 3 &&
                Math.Abs(h.Y - anchor.Y) <= 3 &&
                Math.Abs(h.Size - anchor.Size) <= 2).ToList();

            double maxConf = cluster.Max(c => c.Confidence);
            double clusterScore = maxConf + 0.08 * (cluster.Count - 1);
            if (clusterScore > bestClusterScore)
            {
                bestClusterScore = clusterScore;
                bestAnchor = cluster.OrderByDescending(c => c.Confidence).First();
                bestCluster = cluster;
            }
        }

        if (bestAnchor is null || bestCluster is null)
            return null;

        // 단일 프레임만 잡힌 경우는 고신뢰(>= 0.55)일 때만 채택 (오탐 방지)
        if (bestCluster.Count == 1 && bestAnchor.Confidence < 0.55)
            return null;

        // 추정 알파는 클러스터 중앙값 사용
        var alphas = bestCluster.Select(c => c.EstimatedAlpha).OrderBy(a => a).ToList();
        float medianAlpha = alphas[alphas.Count / 2];

        return bestAnchor with
        {
            Method = DetectionMethod.MultiFrameConsensus,
            EstimatedAlpha = medianAlpha,
            Confidence = Math.Min(1.0, bestAnchor.Confidence + 0.05 * Math.Min(3, bestCluster.Count - 1)),
        };
    }

    private static List<int> SelectRepresentativeFrames(IReadOnlyList<PixelBuffer> frames, int maxSamples)
    {
        if (frames.Count <= maxSamples)
            return Enumerable.Range(0, frames.Count).ToList();

        // 각 프레임의 우측 하단 평균 밝기가 낮을수록 흰색 워터마크 대비가 크므로 우선 선정
        var scored = new List<(int Index, double CornerLuma)>(frames.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            var f = frames[i];
            int rw = Math.Min(f.Width, 128);
            int rh = Math.Min(f.Height, 128);
            int x0 = f.Width - rw;
            int y0 = f.Height - rh;
            double sum = 0;
            int cnt = 0;
            for (int y = y0; y < f.Height; y += 4)
            {
                int row = y * f.Stride;
                for (int x = x0; x < f.Width; x += 4)
                {
                    int o = row + x * 4;
                    sum += (f.Data[o] + f.Data[o + 1] + f.Data[o + 2]) / 3.0;
                    cnt++;
                }
            }
            scored.Add((i, cnt > 0 ? sum / cnt : 255.0));
        }

        var selected = new HashSet<int> { 0 };
        foreach (var item in scored.OrderBy(s => s.CornerLuma).Take(maxSamples / 2))
            selected.Add(item.Index);

        // 나머지 슬롯은 균등 간격 샘플링으로 채움
        int step = Math.Max(1, frames.Count / maxSamples);
        for (int i = 0; i < frames.Count && selected.Count < maxSamples; i += step)
            selected.Add(i);

        return selected.OrderBy(i => i).ToList();
    }
}
