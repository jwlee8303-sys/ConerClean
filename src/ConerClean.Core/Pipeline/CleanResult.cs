using ConerClean.Core.Detection;
using ConerClean.Core.Removal;

namespace ConerClean.Core.Pipeline;

public enum CleanOutcome
{
    Cleaned,
    NotDetected,
}

public enum CleanStatus
{
    Success,
    NotDetected,
    Unsupported,
    Error,
}

/// <summary>파일 하나에 대한 처리 결과.</summary>
public sealed record CleanResult(
    string InputPath,
    CleanStatus Status,
    string? OutputPath = null,
    string? Message = null,
    DetectionResult? Detection = null,
    RemovalStrategyKind Strategy = RemovalStrategyKind.None);
