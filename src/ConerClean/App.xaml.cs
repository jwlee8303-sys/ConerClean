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

        if (e.Args.Length == 0)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = new MainWindow();
            MainWindow.Show();
            return;
        }

        // exe 아이콘에 드롭: 창 없이 원본 확장자로 일괄 처리 후 종료
        var service = new CleanService();
        var failures = e.Args
            .Select(path => service.Process(path, OutputFormat.Original))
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
