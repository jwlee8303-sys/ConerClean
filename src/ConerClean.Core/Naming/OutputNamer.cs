namespace ConerClean.Core.Naming;

public enum OutputFormat
{
    /// <summary>원본과 같은 확장자 (인코딩 불가 형식은 PNG).</summary>
    Original,
    Png,
    Jpeg,
    Bmp,
    Gif,
}

/// <summary>결과 파일 경로 규칙: <c>이름_Clean.확장자</c>, 충돌 시 <c>이름_Clean (2).확장자</c>.</summary>
public static class OutputNamer
{
    public const string Suffix = "_Clean";

    public static readonly IReadOnlySet<string> InputExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif" };

    public static readonly IReadOnlySet<string> EncodableExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

    public static bool IsSupportedInput(string path) =>
        InputExtensions.Contains(Path.GetExtension(path));

    public static bool IsGif(string path) =>
        string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase);

    public static string ResolveExtension(string inputPath, OutputFormat format) => format switch
    {
        OutputFormat.Png => ".png",
        OutputFormat.Jpeg => ".jpg",
        OutputFormat.Bmp => ".bmp",
        OutputFormat.Gif => ".gif",
        _ => EncodableExtensions.Contains(Path.GetExtension(inputPath))
            ? Path.GetExtension(inputPath).ToLowerInvariant()
            : ".png",
    };

    /// <summary>
    /// 결과 파일 경로를 만든다. <paramref name="outputDirectory"/>가 비어 있으면 입력과 같은 폴더를 사용한다.
    /// </summary>
    public static string GetOutputPath(
        string inputPath,
        OutputFormat format,
        Func<string, bool>? exists = null,
        string? outputDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputPath);
        exists ??= File.Exists;

        string dir = string.IsNullOrWhiteSpace(outputDirectory)
            ? (Path.GetDirectoryName(inputPath) ?? string.Empty)
            : outputDirectory.Trim();
        string name = Path.GetFileNameWithoutExtension(inputPath) + Suffix;
        string ext = ResolveExtension(inputPath, format);

        string candidate = Path.Combine(dir, name + ext);
        for (int i = 2; exists(candidate); i++)
            candidate = Path.Combine(dir, $"{name} ({i}){ext}");
        return candidate;
    }
}
