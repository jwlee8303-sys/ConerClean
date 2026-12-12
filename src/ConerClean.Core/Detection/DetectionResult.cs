namespace ConerClean.Core.Detection;

public enum DetectionMethod
{
    AlphaIsolatedComponent,
    AlphaTemplateMatch,
    MultiChannelTemplate,
    MultiFrameConsensus,
    ManualSelection,
}

/// <summary>워터마크 탐지 결과 (위치, 크기, 신뢰도, 추정 불투명도, 선택적 픽셀 마스크).</summary>
public sealed record DetectionResult(
    int X,
    int Y,
    int Width,
    int Height,
    double Confidence,
    DetectionMethod Method,
    float EstimatedAlpha,
    double EdgeRatio,
    bool IsTransparentBackground,
    float[]? CustomMask = null)
{
    /// <summary>정사각형 템플릿 크기 (Width == Height일 때 유효).</summary>
    public int Size => Math.Max(Width, Height);
}
