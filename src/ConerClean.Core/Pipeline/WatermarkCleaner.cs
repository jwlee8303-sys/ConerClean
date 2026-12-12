using ConerClean.Core.Detection;
using ConerClean.Core.Imaging;
using ConerClean.Core.Removal;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Pipeline;

/// <summary>
/// 단일 이미지 및 다중 프레임 애니메이션(GIF)에 대해
/// [탐지 → 3단 적응형 제거] 파이프라인을 통합 실행한다.
/// </summary>
public sealed class WatermarkCleaner
{
    private readonly WatermarkDetector _detector;
    private readonly AdaptiveWatermarkRemover _remover;

    public WatermarkCleaner(TemplateBank? templates = null, IInpainter? inpainter = null)
    {
        var bank = templates ?? TemplateBank.CreateDefault();
        _detector = new WatermarkDetector(bank);
        _remover = new AdaptiveWatermarkRemover(bank, inpainter);
    }

    public static WatermarkCleaner CreateDefault() => new();

    public CleanOutcome Clean(PixelBuffer image, out DetectionResult? detection, out RemovalStrategyKind strategy)
    {
        ArgumentNullException.ThrowIfNull(image);
        strategy = RemovalStrategyKind.None;

        detection = _detector.Detect(image);
        if (detection is null)
            return CleanOutcome.NotDetected;

        strategy = _remover.Remove(image, detection);
        return CleanOutcome.Cleaned;
    }

    public CleanOutcome CleanAnimation(
        IReadOnlyList<PixelBuffer> frames,
        out DetectionResult? detection,
        out RemovalStrategyKind strategy)
    {
        ArgumentNullException.ThrowIfNull(frames);
        strategy = RemovalStrategyKind.None;

        if (frames.Count == 0)
        {
            detection = null;
            return CleanOutcome.NotDetected;
        }
        if (frames.Count == 1)
            return Clean(frames[0], out detection, out strategy);

        detection = _detector.DetectMultiFrame(frames);
        if (detection is null)
            return CleanOutcome.NotDetected;

        for (int i = 0; i < frames.Count; i++)
            strategy = _remover.Remove(frames[i], detection);

        return CleanOutcome.Cleaned;
    }

    public RemovalStrategyKind CleanManual(
        IReadOnlyList<PixelBuffer> frames,
        int x, int y, int w, int h,
        ManualRemoveMode mode)
    {
        ArgumentNullException.ThrowIfNull(frames);
        var used = RemovalStrategyKind.None;
        foreach (var frame in frames)
            used = _remover.RemoveManual(frame, x, y, w, h, mode);
        return used;
    }
}
