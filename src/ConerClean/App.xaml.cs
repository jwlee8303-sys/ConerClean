using System.IO;
using System.Text;
using System.Windows;
using ConerClean.Core.Naming;
using ConerClean.Core.Pipeline;
using ConerClean.Services;
using ConerClean.Views;

namespace ConerClean;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 내부 자가 업데이트 적용 모드 (임시 exe가 기존 exe 교체 후 재실행)
        if (e.Args.Length >= 3 && string.Equals(e.Args[0], UpdateService.ApplyUpdateArg, StringComparison.Ordinal))
        {
            int code = UpdateService.RunApplyUpdate(e.Args);
            Shutdown(code);
            return;
        }

        // 업데이트 완료 후 재실행: 임시 파일 정리 후 일반 창 표시
        bool isCleanupLaunch = e.Args.Length >= 2
            && string.Equals(e.Args[0], UpdateService.CleanupUpdateArg, StringComparison.Ordinal);
        if (isCleanupLaunch)
        {
            UpdateService.ScheduleCleanup(e.Args);
        }

        if (e.Args.Length == 0 || isCleanupLaunch)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new MainWindow();
            MainWindow.Show();
            return;
        }

        // exe 아이콘에 드롭: 창 없이 원본 확장자로 일괄 처리 후 종료 (저장된 출력 폴더 설정 반영)
        var settings = AppSettings.Load();
        var service = new CleanService();
        var failures = e.Args
            .Select(path => service.Process(path, OutputFormat.Original, settings.OutputDirectory))
            .Where(r => r.Status != CleanStatus.Success)
            .ToList();

        if (failures.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{e.Args.Length}개 중 {failures.Count}개를 처리하지 못했습니다.");
            sb.AppendLine();
            foreach (var r in failures)
                sb.AppendLine($"• {Path.GetFileName(r.InputPath)}: {CleanService.StatusText(r.Status)} - {r.Message}");
            MessageBox.Show(sb.ToString(), "ConerClean", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Shutdown(failures.Count > 0 ? 1 : 0);
    }
}
