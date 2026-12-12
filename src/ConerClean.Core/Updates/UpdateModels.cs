using System.Text.Json;

namespace ConerClean.Core.Updates;

/// <summary>SemVer (MAJOR.MINOR.PATCH[-prerelease]) 버전 값 및 비교 로직.</summary>
public readonly record struct SemVersion(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemVersion>
{
    public static bool TryParse(string? raw, out SemVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s[1..];

        // + 이후 빌드 메타데이터(+commitHash 등) 제거
        int plusIdx = s.IndexOf('+');
        if (plusIdx >= 0)
            s = s[..plusIdx];

        string? pre = null;
        int dashIdx = s.IndexOf('-');
        if (dashIdx >= 0)
        {
            pre = s[(dashIdx + 1)..];
            if (string.IsNullOrWhiteSpace(pre))
                pre = null;
            s = s[..dashIdx];
        }

        var parts = s.Split('.');
        if (parts.Length is < 2 or > 4)
            return false;

        if (!int.TryParse(parts[0], out int major) || major < 0) return false;
        if (!int.TryParse(parts[1], out int minor) || minor < 0) return false;
        int patch = 0;
        if (parts.Length >= 3 && (!int.TryParse(parts[2], out patch) || patch < 0))
            return false;

        version = new SemVersion(major, minor, patch, pre);
        return true;
    }

    public int CompareTo(SemVersion other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        // 정식 버전(PreRelease == null)이 프리릴리스보다 높음
        if (PreRelease is null && other.PreRelease is null) return 0;
        if (PreRelease is null) return 1;
        if (other.PreRelease is null) return -1;
        return StringComparer.OrdinalIgnoreCase.Compare(PreRelease, other.PreRelease);
    }

    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;

    public override string ToString() =>
        PreRelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{PreRelease}";
}

/// <summary>GitHub Releases API에서 파싱한 최신 정식 릴리스 정보.</summary>
public sealed record ReleaseInfo(
    SemVersion Version,
    string TagName,
    string HtmlUrl,
    string ReleaseNotes,
    string ExeDownloadUrl,
    long ExeSize,
    string? ChecksumUrl)
{
    public const string TargetAssetName = "ConerClean.exe";
    public const string ChecksumAssetName = "SHA256SUMS.txt";

    /// <summary>
    /// GitHub <c>/releases/latest</c> JSON 응답을 파싱한다.
    /// draft/prerelease이거나 유효한 버전·exe 자산이 없으면 null을 반환한다.
    /// </summary>
    public static ReleaseInfo? ParseFromGitHubJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            if (root.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True)
                return null;
            if (root.TryGetProperty("prerelease", out var preProp) && preProp.ValueKind == JsonValueKind.True)
                return null;

            string? tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (!SemVersion.TryParse(tag, out var ver) || ver.PreRelease is not null)
                return null;

            string htmlUrl = root.TryGetProperty("html_url", out var urlProp) ? (urlProp.GetString() ?? string.Empty) : string.Empty;
            string body = root.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? string.Empty) : string.Empty;

            string? exeUrl = null;
            long exeSize = 0;
            string? checksumUrl = null;

            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    string? name = asset.TryGetProperty("name", out var nProp) ? nProp.GetString() : null;
                    string? dl = asset.TryGetProperty("browser_download_url", out var dProp) ? dProp.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dl))
                        continue;

                    if (string.Equals(name, TargetAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        exeUrl = dl;
                        if (asset.TryGetProperty("size", out var sProp) && sProp.TryGetInt64(out long sz))
                            exeSize = sz;
                    }
                    else if (string.Equals(name, ChecksumAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        checksumUrl = dl;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(exeUrl) || !IsAllowedHttpsUrl(exeUrl))
                return null;
            if (checksumUrl is not null && !IsAllowedHttpsUrl(checksumUrl))
                checksumUrl = null;

            return new ReleaseInfo(ver, tag!, htmlUrl, body, exeUrl, exeSize, checksumUrl);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsAllowedHttpsUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        string host = uri.Host.ToLowerInvariant();
        return host == "github.com"
            || host == "api.github.com"
            || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }
}

/// <summary><c>SHA256SUMS.txt</c> 파싱 및 해시 비교 유틸리티.</summary>
public static class ChecksumParser
{
    public static bool TryExtractSha256(string checksumText, string fileName, out string sha256Hex)
    {
        sha256Hex = string.Empty;
        if (string.IsNullOrWhiteSpace(checksumText) || string.IsNullOrWhiteSpace(fileName))
            return false;

        foreach (string rawLine in checksumText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length < 66) continue;

            // 형식: "<64-hex>  <filename>" 또는 "<64-hex> *<filename>"
            int sep = line.IndexOfAny([' ', '\t']);
            if (sep != 64) continue;

            string hash = line[..64];
            if (!IsHex64(hash)) continue;

            string name = line[(sep + 1)..].Trim().TrimStart('*');
            if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
            {
                sha256Hex = hash.ToLowerInvariant();
                return true;
            }
        }
        return false;
    }

    private static bool IsHex64(string s)
    {
        if (s.Length != 64) return false;
        foreach (char c in s)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        return true;
    }
}
