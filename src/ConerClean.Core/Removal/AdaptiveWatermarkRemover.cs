using ConerClean.Core.Detection;
using ConerClean.Core.Imaging;
using ConerClean.Core.Templates;

namespace ConerClean.Core.Removal;

/// <summary>
/// 탐지 결과와 영역 컨텍스트에 따라 최적 제거 전략을 자동 선택하는 3단 적응형 제거기.
/// Tier 1 (투명 고립 삭제) → Tier 2 (Porter-Duff RGBA 역합성) → Tier 3 (인페인팅 폴백).
/// </summary>
public sealed class AdaptiveWatermarkRemover
{
    private readonly TemplateBank _templates;
    private readonly IInpainter _inpainter;

    public AdaptiveWatermarkRemover(TemplateBank templates, IInpainter? inpainter = null)
    {
        _templates = templates ?? throw new ArgumentNullException(nameof(templates));
        _inpainter = inpainter ?? new TeleaInpainter();
    }

    public RemovalStrategyKind Remove(PixelBuffer image, DetectionResult detection)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(detection);

        // Tier 1: 누끼/변형 고립 워터마크 (CustomMask가 있는 투명 배경 고립 영역)
        if (detection.CustomMask is not null && detection.IsTransparentBackground)
        {
            TransparentClearStrategy.ApplyMask(image, detection.X, detection.Y, detection.Width, detection.Height, detection.CustomMask);
            return RemovalStrategyKind.TransparentClear;
        }

        var template = _templates.Get(detection.Size);

        // Tier 1-b: 투명 배경 고립 별이면서 선형 역합성이 불가능할 정도로 뭉개진 경우
        if (detection.Method == DetectionMethod.AlphaIsolatedComponent && detection.EstimatedAlpha > 0.92f)
        {
            TransparentClearStrategy.ApplyTemplate(image, template, detection.X, detection.Y);
            return RemovalStrategyKind.TransparentClear;
        }

        // Tier 2: 선형 합성이 유효한 경우 (불투명 원본 + 투명 원본 합성 + 애니메이션 GIF)
        // EdgeRatio가 0.85 이하이거나 투명 배경/알파 매칭/합의 탐지면 Porter-Duff RGBA 역합성 우선
        bool canReverseAlpha = detection.Method is DetectionMethod.AlphaIsolatedComponent
            or DetectionMethod.AlphaTemplateMatch
            or DetectionMethod.MultiFrameConsensus
            || (detection.EdgeRatio <= 0.85 && detection.EstimatedAlpha is >= 0.12f and <= 0.90f);

        if (canReverseAlpha)
        {
            ReverseAlphaStrategy.Apply(image, template, detection.X, detection.Y, detection.EstimatedAlpha);
            return RemovalStrategyKind.ReverseAlpha;
        }

        // Tier 3: 역합성 불가 불투명/비선형 변형 마크 → 인페인팅 폴백
        var mask = BuildTemplateBoolMask(template, threshold: 0.04f, dilate: 1);
        _inpainter.Inpaint(image, detection.X, detection.Y, template.Size, template.Size, mask);
        return RemovalStrategyKind.Inpaint;
    }

    /// <summary>창 모드 수동 보정용: 사용자가 지정한 사각형 영역을 투명 삭제 또는 인페인팅으로 제거한다.</summary>
    public RemovalStrategyKind RemoveManual(PixelBuffer image, int x, int y, int w, int h, ManualRemoveMode mode)
    {
        ArgumentNullException.ThrowIfNull(image);
        int x0 = Math.Clamp(x, 0, Math.Max(0, image.Width - 1));
        int y0 = Math.Clamp(y, 0, Math.Max(0, image.Height - 1));
        int cw = Math.Clamp(w, 1, image.Width - x0);
        int ch = Math.Clamp(h, 1, image.Height - y0);

        var effectiveMode = mode;
        if (effectiveMode == ManualRemoveMode.Auto)
        {
            // 선택 영역 외곽에 투명이 많으면 투명 삭제, 아니면 인페인팅
            double transRatio = image.TransparentRatioInRect(
                Math.Max(0, x0 - 4), Math.Max(0, y0 - 4),
                Math.Min(image.Width, cw + 8), Math.Min(image.Height, ch + 8), 12);
            effectiveMode = transRatio >= 0.40 ? ManualRemoveMode.TransparentClear : ManualRemoveMode.Inpaint;
        }

        if (effectiveMode == ManualRemoveMode.TransparentClear)
        {
            TransparentClearStrategy.ApplyRect(image, x0, y0, cw, ch);
            return RemovalStrategyKind.TransparentClear;
        }

        var mask = new bool[cw * ch];
        Array.Fill(mask, true);
        _inpainter.Inpaint(image, x0, y0, cw, ch, mask);
        return RemovalStrategyKind.Inpaint;
    }

    private static bool[] BuildTemplateBoolMask(ShapeTemplate template, float threshold, int dilate)
    {
        int size = template.Size;
        var mask = new bool[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (template[x, y] < threshold) continue;
                for (int dy = -dilate; dy <= dilate; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= size) continue;
                    for (int dx = -dilate; dx <= dilate; dx++)
                    {
                        int nx = x + dx;
                        if (nx < 0 || nx >= size) continue;
                        mask[ny * size + nx] = true;
                    }
                }
            }
        }
        return mask;
    }
}
