using System.IO;
using ConerClean.Core.Detection;
using ConerClean.Core.Naming;
using ConerClean.Core.Pipeline;
using ConerClean.Core.Removal;
using ConerClean.IO;

namespace ConerClean.Services;

/// <summary>파일 단위 자동 워터마크 제거 및 수동 영역 보정 처리 서비스 (창·exe 드롭 공용).</summary>
internal sealed class CleanService
{
    private readonly WatermarkCleaner _cleaner = WatermarkCleaner.CreateDefault();

    public CleanResult Process(string path, OutputFormat format, string? outputDirectory = null)
    {
        try
        {
            if (Directory.Exists(path))
                return new CleanResult(path, CleanStatus.Unsupported, Message: "폴더는 지원하지 않습니다.");
            if (!File.Exists(path))
                return new CleanResult(path, CleanStatus.Error, Message: "파일을 찾을 수 없습니다.");
            if (!OutputNamer.IsSupportedInput(path))
                return new CleanResult(path, CleanStatus.Unsupported, Message: "지원하지 않는 형식입니다.");

            var media = ImageIo.Load(path);
            CleanOutcome outcome;
            DetectionResult? detection;
            RemovalStrategyKind strategy;

            if (media.IsAnimated)
                outcome = _cleaner.CleanAnimation(media.Frames, out detection, out strategy);
            else
                outcome = _cleaner.Clean(media.Frames[0], out detection, out strategy);

            if (outcome == CleanOutcome.NotDetected)
                return new CleanResult(path, CleanStatus.NotDetected, Message: "워터마크를 찾지 못했습니다.");

            string output = SaveWithRetry(media, path, format, outputDirectory);
            return new CleanResult(path, CleanStatus.Success, output, Detection: detection, Strategy: strategy);
        }
        catch (Exception ex)
        {
            return new CleanResult(path, CleanStatus.Error, Message: ex.Message);
        }
    }

    /// <summary>수동 보정: 사용자가 지정한 사각형 영역(원본 이미지 좌표)을 제거하고 새 파일로 저장한다.</summary>
    public CleanResult ProcessManual(
        string inputPath,
        OutputFormat format,
        int x, int y, int w, int h,
        ManualRemoveMode mode,
        string? outputDirectory = null)
    {
        try
        {
            if (!File.Exists(inputPath))
                return new CleanResult(inputPath, CleanStatus.Error, Message: "원본 파일을 찾을 수 없습니다.");

            var media = ImageIo.Load(inputPath);
            var strat = _cleaner.CleanManual(media.Frames, x, y, w, h, mode);
            string output = SaveWithRetry(media, inputPath, format, outputDirectory);
            var det = new DetectionResult(x, y, w, h, 1.0, DetectionMethod.ManualSelection, 1f, 0, strat == RemovalStrategyKind.TransparentClear);
            return new CleanResult(inputPath, CleanStatus.Success, output, Message: "수동 제거 완료", Detection: det, Strategy: strat);
        }
        catch (Exception ex)
        {
            return new CleanResult(inputPath, CleanStatus.Error, Message: ex.Message);
        }
    }

    private static string SaveWithRetry(ImageIo.LoadedMedia media, string inputPath, OutputFormat format, string? outputDirectory)
    {
        if (!string.IsNullOrWhiteSpace(outputDirectory))
            Directory.CreateDirectory(outputDirectory.Trim());

        for (int attempt = 0; ; attempt++)
        {
            string output = OutputNamer.GetOutputPath(inputPath, format, outputDirectory: outputDirectory);
            try
            {
                ImageIo.Save(media, output);
                return output;
            }
            catch (IOException ex) when (attempt < 5 && ImageIo.IsFileExists(ex))
            {
            }
        }
    }

    public static string StatusText(CleanStatus status) => status switch
    {
        CleanStatus.Success => "완료",
        CleanStatus.NotDetected => "미검출",
        CleanStatus.Unsupported => "지원 안 함",
        _ => "오류",
    };

    public static string StrategyText(RemovalStrategyKind strategy) => strategy switch
    {
        RemovalStrategyKind.TransparentClear => "투명 삭제",
        RemovalStrategyKind.ReverseAlpha => "RGBA 역합성",
        RemovalStrategyKind.Inpaint => "인페인팅",
        _ => "-",
    };
}
