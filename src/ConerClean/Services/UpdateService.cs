using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using ConerClean.Core.Updates;

namespace ConerClean.Services;

/// <summary>GitHub Releases 기반 비차단 최신 버전 확인, SHA-256 무결성 검증 및 단일 exe 안전 교체 서비스.</summary>
internal sealed class UpdateService
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/jwlee8303-sys/ConerClean/releases/latest";
    public const string ApplyUpdateArg = "--apply-update";
    public const string CleanupUpdateArg = "--cleanup-update";
    private const string TempPrefix = "ConerClean_update_";

    private static readonly HttpClient Http = CreateHttpClient();

    public static SemVersion CurrentVersion { get; } = ReadCurrentVersion();

    public static string CurrentVersionDisplay => $"v{CurrentVersion}";

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10),
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ConerClean", CurrentVersion.ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static SemVersion ReadCurrentVersion()
    {
        var asm = typeof(UpdateService).Assembly;
        var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (SemVersion.TryParse(infoVer, out var parsed))
            return parsed;

        var v = asm.GetName().Version;
        return v is not null ? new SemVersion(v.Major, v.Minor, Math.Max(0, v.Build)) : new SemVersion(0, 1, 0);
    }

    /// <summary>단일 실행 파일 배포본으로 실행 중인지 판별한다(개발 중 다중 파일 실행과 구분).</summary>
    public static bool IsSelfReplaceSupported()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return false;
        if (!exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;

        string? dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(dir))
            return false;

        // 단일 파일 publish에서는 ConerClean.dll이 옆에 존재하지 않음
        return !File.Exists(Path.Combine(dir, "ConerClean.dll"));
    }

    public enum UpdateCheckStatus
    {
        UpToDate,
        UpdateAvailable,
        Failed,
    }

    public sealed record UpdateCheckResult(UpdateCheckStatus Status, ReleaseInfo? Release = null, string? ErrorMessage = null);

    /// <summary>
    /// GitHub Releases API에서 최신 정식 버전을 확인한다.
    /// 오프라인·오류·동일/하위 버전·드래프트/프리릴리스인 경우 null 반환(자동 시작 확인용).
    /// </summary>
    public async Task<ReleaseInfo?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var result = await CheckForUpdateDetailedAsync(ct);
        return result.Status == UpdateCheckStatus.UpdateAvailable ? result.Release : null;
    }

    /// <summary>수동 확인용 상세 결과(최신 버전 여부 / 업데이트 가능 / 네트워크·API 오류 구분).</summary>
    public async Task<UpdateCheckResult> CheckForUpdateDetailedAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            using var resp = await Http.GetAsync(LatestReleaseApiUrl, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!resp.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckStatus.Failed, ErrorMessage: $"서버 응답 오류 ({(int)resp.StatusCode})");

            string json = await resp.Content.ReadAsStringAsync(cts.Token);
            var release = ReleaseInfo.ParseFromGitHubJson(json);
            if (release is null)
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate);

            return release.Version > CurrentVersion
                ? new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, release)
                : new UpdateCheckResult(UpdateCheckStatus.UpToDate, release);
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, ErrorMessage: "요청 시간이 초과되었습니다.");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, ErrorMessage: ex.Message);
        }
    }

    /// <summary>
    /// 임시 폴더로 새 exe와 SHA256SUMS.txt를 다운로드하고 SHA-256 해시를 검증한다.
    /// 검증 실패 시 임시 파일을 삭제하고 예외를 던진다.
    /// </summary>
    public async Task<string> DownloadAndVerifyAsync(
        ReleaseInfo release,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(release);

        if (string.IsNullOrWhiteSpace(release.ChecksumUrl))
            throw new InvalidOperationException("릴리스에 SHA256SUMS.txt 무결성 검증 파일이 없어 자동 업데이트를 중단합니다.");

        string tempDir = Path.Combine(Path.GetTempPath(), $"{TempPrefix}{release.Version}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string stagedExe = Path.Combine(tempDir, ReleaseInfo.TargetAssetName);

        try
        {
            // 1) SHA256SUMS.txt 다운로드 및 기대 해시 파싱
            using var sumClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            sumClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ConerClean", CurrentVersion.ToString()));
            string sumText = await sumClient.GetStringAsync(release.ChecksumUrl, ct);
            if (!ChecksumParser.TryExtractSha256(sumText, ReleaseInfo.TargetAssetName, out string expectedHash))
                throw new InvalidOperationException("SHA256SUMS.txt에서 ConerClean.exe 해시를 찾을 수 없습니다.");

            // 2) 새 ConerClean.exe 스트리밍 다운로드
            using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            dlClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ConerClean", CurrentVersion.ToString()));

            using (var resp = await dlClient.GetAsync(release.ExeDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? release.ExeSize;
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(stagedExe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                var buffer = new byte[81920];
                long readTotal = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    readTotal += read;
                    if (total > 0)
                        progress?.Report(Math.Clamp((double)readTotal / total, 0.0, 1.0));
                }
            }

            // 3) SHA-256 무결성 검증
            byte[] hashBytes;
            await using (var verifyFs = File.OpenRead(stagedExe))
                hashBytes = await SHA256.HashDataAsync(verifyFs, ct);

            string actualHash = Convert.ToHexStringLower(hashBytes);
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("다운로드한 실행 파일의 SHA-256 해시가 일치하지 않습니다.");

            progress?.Report(1.0);
            return stagedExe;
        }
        catch
        {
            TryDeleteDirectory(tempDir);
            throw;
        }
    }

    /// <summary>검증된 임시 exe를 --apply-update 모드로 실행한다. 성공 후 호출자는 현재 앱을 종료해야 한다.</summary>
    public static void LaunchUpdater(string stagedExePath)
    {
        string currentExe = Environment.ProcessPath
            ?? throw new InvalidOperationException("현재 실행 파일 경로를 확인할 수 없습니다.");

        var psi = new ProcessStartInfo
        {
            FileName = stagedExePath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(currentExe) ?? string.Empty,
        };
        psi.ArgumentList.Add(ApplyUpdateArg);
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add(currentExe);

        Process.Start(psi);
    }

    /// <summary>브라우저로 GitHub 릴리스 페이지를 연다.</summary>
    public static void OpenReleasePage(string url)
    {
        if (!ReleaseInfo.IsAllowedHttpsUrl(url))
            return;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    /// <summary>
    /// 임시 위치에서 실행된 새 exe가 기존 프로세스 종료를 기다린 뒤
    /// 기존 exe를 .bak으로 백업하고 자신을 대상 경로로 복사해 재실행한다.
    /// </summary>
    public static int RunApplyUpdate(string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[1], out int oldPid))
            return 2;

        string targetExe = args[2];
        string? selfExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(selfExe) || !File.Exists(selfExe)
            || string.IsNullOrWhiteSpace(targetExe) || !targetExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        // 1) 이전 프로세스 종료 대기 (최대 15초)
        try
        {
            using var oldProc = Process.GetProcessById(oldPid);
            if (!oldProc.HasExited)
                oldProc.WaitForExit(15000);
        }
        catch (ArgumentException)
        {
            // 이미 종료됨
        }
        catch
        {
        }

        string bakPath = targetExe + ".bak";
        bool movedBackup = false;

        try
        {
            // 2) 기존 exe 백업 및 새 exe 복사 (파일 잠금 해제 여유 재시도)
            Exception? lastEx = null;
            for (int attempt = 0; attempt < 15; attempt++)
            {
                try
                {
                    if (!movedBackup && File.Exists(targetExe))
                    {
                        File.Move(targetExe, bakPath, overwrite: true);
                        movedBackup = true;
                    }
                    File.Copy(selfExe, targetExe, overwrite: true);
                    lastEx = null;
                    break;
                }
                catch (IOException ex)
                {
                    lastEx = ex;
                    Thread.Sleep(250);
                }
                catch (UnauthorizedAccessException ex)
                {
                    lastEx = ex;
                    Thread.Sleep(250);
                }
            }

            if (lastEx is not null)
                throw lastEx;

            // 3) 새 버전 재실행 + 임시 폴더·백업 파일 정리 예약
            string tempDir = Path.GetDirectoryName(selfExe) ?? string.Empty;
            var psi = new ProcessStartInfo
            {
                FileName = targetExe,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(targetExe) ?? string.Empty,
            };
            psi.ArgumentList.Add(CleanupUpdateArg);
            psi.ArgumentList.Add(tempDir);
            psi.ArgumentList.Add(bakPath);
            Process.Start(psi);
            return 0;
        }
        catch (Exception ex)
        {
            // 실패 시 백업에서 자동 롤백
            if (movedBackup && File.Exists(bakPath))
            {
                try { File.Move(bakPath, targetExe, overwrite: true); }
                catch { }
            }

            MessageBox.Show(
                $"업데이트 적용에 실패하여 이전 버전을 유지했습니다.\n\n{ex.Message}",
                "ConerClean 업데이트 오류",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }
    }

    /// <summary>업데이트 완료 후 재실행 시 임시 다운로드 폴더와 .bak 백업 파일을 안전하게 정리한다.</summary>
    public static void ScheduleCleanup(string[] args)
    {
        string? tempDir = args.Length >= 2 ? args[1] : null;
        string? bakPath = args.Length >= 3 ? args[2] : null;

        _ = Task.Run(async () =>
        {
            await Task.Delay(1200);

            if (!string.IsNullOrWhiteSpace(bakPath) && bakPath.EndsWith(".exe.bak", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < 5; i++)
                {
                    try
                    {
                        if (File.Exists(bakPath))
                            File.Delete(bakPath);
                        break;
                    }
                    catch
                    {
                        await Task.Delay(300);
                    }
                }
            }

            // 안전 검증: OS Temp 폴더 바로 아래 ConerClean_update_ 접두사 폴더만 삭제 허용
            if (!string.IsNullOrWhiteSpace(tempDir))
            {
                try
                {
                    string fullTempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
                    string fullTarget = Path.GetFullPath(tempDir).TrimEnd(Path.DirectorySeparatorChar);
                    string? parent = Path.GetDirectoryName(fullTarget)?.TrimEnd(Path.DirectorySeparatorChar);
                    string name = Path.GetFileName(fullTarget);

                    if (string.Equals(parent, fullTempRoot, StringComparison.OrdinalIgnoreCase)
                        && name.StartsWith(TempPrefix, StringComparison.Ordinal))
                    {
                        for (int i = 0; i < 5; i++)
                        {
                            try
                            {
                                if (Directory.Exists(fullTarget))
                                    Directory.Delete(fullTarget, recursive: true);
                                break;
                            }
                            catch
                            {
                                await Task.Delay(300);
                            }
                        }
                    }
                }
                catch
                {
                }
            }
        });
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }
}
