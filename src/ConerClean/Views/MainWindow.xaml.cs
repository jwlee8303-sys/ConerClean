using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ConerClean.Core.Detection;
using ConerClean.Core.Naming;
using ConerClean.Core.Pipeline;
using ConerClean.Core.Removal;
using ConerClean.Core.Updates;
using ConerClean.IO;
using ConerClean.Services;

namespace ConerClean.Views;

public partial class MainWindow : Window
{
    public sealed record ResultItem(
        string FileName,
        string Status,
        string Strategy,
        string Detail,
        CleanResult Raw);

    private readonly CleanService _service = new();
    private readonly UpdateService _updateService = new();
    private readonly AppSettings _settings;
    private readonly ObservableCollection<ResultItem> _results = [];
    private bool _busy;
    private bool _updating;
    private bool _checkingUpdate;
    private ReleaseInfo? _availableUpdate;

    // 현재 선택된 항목의 미리보기 상태 (우측 하단 크롭 영역 좌표)
    private ResultItem? _selected;
    private BitmapSource? _beforeBmp;
    private BitmapSource? _afterBmp;
    private int _cropX, _cropY, _cropW, _cropH;

    // 수동 드래그 선택 상태 (미리보기 픽셀 좌표)
    private bool _dragging;
    private Point _dragStart;
    private Rect? _selectedCropRect;

    public MainWindow()
    {
        InitializeComponent();
        ResultList.ItemsSource = _results;
        VersionText.Text = UpdateService.CurrentVersionDisplay;
        _settings = AppSettings.Load();
        RefreshOutputDirUi();
        Loaded += OnWindowLoaded;
    }

    private void OnSelectOutputDirClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dialog = new OpenFolderDialog
        {
            Title = "결과물을 저장할 폴더를 선택하세요",
            Multiselect = false,
        };
        if (!string.IsNullOrWhiteSpace(_settings.OutputDirectory) && Directory.Exists(_settings.OutputDirectory))
            dialog.InitialDirectory = _settings.OutputDirectory;

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;

        _settings.OutputDirectory = dialog.FolderName;
        SaveSettingsSafe();
        RefreshOutputDirUi();
        StatusText.Text = $"저장 폴더 설정됨: {_settings.OutputDirectory}";
    }

    private void OnResetOutputDirClick(object sender, RoutedEventArgs e)
    {
        if (_busy || string.IsNullOrWhiteSpace(_settings.OutputDirectory)) return;
        _settings.OutputDirectory = null;
        SaveSettingsSafe();
        RefreshOutputDirUi();
        StatusText.Text = "저장 폴더를 기본값(원본과 같은 폴더)으로 되돌렸습니다.";
    }

    private void OnOpenOutputDirClick(object sender, RoutedEventArgs e)
    {
        string? dir = _settings.OutputDirectory;
        if (string.IsNullOrWhiteSpace(dir)) return;
        try
        {
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"폴더 열기 실패: {ex.Message}";
        }
    }

    private void RefreshOutputDirUi()
    {
        bool hasCustom = !string.IsNullOrWhiteSpace(_settings.OutputDirectory);
        OutputDirBox.Text = hasCustom ? _settings.OutputDirectory! : "원본과 같은 폴더";
        OutputDirBox.ToolTip = hasCustom ? _settings.OutputDirectory : "원본 이미지와 같은 폴더에 저장됩니다.";
        BtnResetOutputDir.IsEnabled = !_busy && hasCustom;
        BtnOpenOutputDir.IsEnabled = hasCustom;
    }

    private void SaveSettingsSafe()
    {
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"설정 저장 실패: {ex.Message}";
        }
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        var release = await _updateService.CheckForUpdateAsync();
        if (release is null)
            return;

        await PromptAvailableUpdateAsync(release);
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate || _updating)
            return;

        _checkingUpdate = true;
        BtnCheckUpdate.IsEnabled = false;
        StatusText.Text = "최신 버전을 확인하는 중...";
        try
        {
            var result = await _updateService.CheckForUpdateDetailedAsync();
            switch (result.Status)
            {
                case UpdateService.UpdateCheckStatus.UpdateAvailable when result.Release is { } release:
                    StatusText.Text = $"새 버전(v{release.Version})이 있습니다.";
                    await PromptAvailableUpdateAsync(release);
                    break;
                case UpdateService.UpdateCheckStatus.UpToDate:
                    StatusText.Text = $"현재 최신 버전({UpdateService.CurrentVersionDisplay})입니다.";
                    MessageBox.Show(
                        this,
                        $"현재 최신 버전({UpdateService.CurrentVersionDisplay})을 사용 중입니다.",
                        "ConerClean 업데이트",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    break;
                default:
                    StatusText.Text = "최신 버전을 확인하지 못했습니다.";
                    MessageBox.Show(
                        this,
                        $"최신 버전을 확인하지 못했습니다.\n\n{result.ErrorMessage ?? "인터넷 연결을 확인한 뒤 다시 시도해 주세요."}",
                        "ConerClean 업데이트",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    break;
            }
        }
        finally
        {
            _checkingUpdate = false;
            BtnCheckUpdate.IsEnabled = !_updating;
        }
    }

    private async Task PromptAvailableUpdateAsync(ReleaseInfo release)
    {
        _availableUpdate = release;
        BtnUpdate.Content = $"v{release.Version} 업데이트";
        BtnUpdate.Visibility = Visibility.Visible;

        string summary = FormatReleaseSummary(release.ReleaseNotes);
        string msg = $"새 버전이 있습니다.\n\n현재 버전: {UpdateService.CurrentVersionDisplay}\n최신 버전: v{release.Version}";
        if (!string.IsNullOrWhiteSpace(summary))
            msg += $"\n\n{summary}";
        msg += "\n\n지금 업데이트할까요?";

        var answer = MessageBox.Show(this, msg, "ConerClean 업데이트", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer == MessageBoxResult.Yes)
            await StartUpdateAsync(release);
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is { } release)
            await StartUpdateAsync(release);
    }

    private async Task StartUpdateAsync(ReleaseInfo release)
    {
        if (_updating || _busy)
            return;

        if (!UpdateService.IsSelfReplaceSupported())
        {
            var open = MessageBox.Show(
                this,
                $"단일 실행 파일 배포본에서만 자동 교체가 가능합니다.\nGitHub 릴리스 페이지(v{release.Version})를 여시겠습니까?",
                "ConerClean 업데이트",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (open == MessageBoxResult.Yes)
                UpdateService.OpenReleasePage(release.HtmlUrl);
            return;
        }

        _updating = true;
        SetBusy(true);
        BtnUpdate.IsEnabled = false;
        BtnCheckUpdate.IsEnabled = false;
        StatusText.Text = $"업데이트 v{release.Version} 다운로드 준비 중...";

        try
        {
            var progress = new Progress<double>(p =>
            {
                StatusText.Text = $"업데이트 v{release.Version} 다운로드 중... {(int)(p * 100)}%";
            });

            string stagedExe = await _updateService.DownloadAndVerifyAsync(release, progress);
            StatusText.Text = "무결성 검증 완료 — 업데이트를 적용하고 재실행합니다...";
            UpdateService.LaunchUpdater(stagedExe);
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"업데이트 실패: {ex.Message}";
            MessageBox.Show(
                this,
                $"업데이트를 진행하지 못했습니다.\n\n{ex.Message}",
                "ConerClean 업데이트 오류",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _updating = false;
            BtnUpdate.IsEnabled = true;
            BtnCheckUpdate.IsEnabled = !_checkingUpdate;
            SetBusy(false);
        }
    }

    private static string FormatReleaseSummary(string notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return string.Empty;

        var lines = notes
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => !l.StartsWith('#'))
            .Take(6);
        string joined = string.Join("\n", lines);
        return joined.Length > 360 ? joined[..360] + "..." : joined;
    }

    private OutputFormat SelectedFormat =>
        Enum.Parse<OutputFormat>((string)((ComboBoxItem)FormatBox.SelectedItem).Tag);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (_busy || e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
            return;

        var format = SelectedFormat;
        string? outputDir = _settings.OutputDirectory;
        SetBusy(true);
        int done = 0, ok = 0;
        try
        {
            foreach (var path in paths)
            {
                StatusText.Text = $"처리 중... ({done + 1}/{paths.Length}) {Path.GetFileName(path)}";
                var result = await Task.Run(() => _service.Process(path, format, outputDir));
                done++;
                if (result.Status == CleanStatus.Success) ok++;

                var item = ToItem(result);
                _results.Insert(0, item);
            }
            StatusText.Text = $"{paths.Length}개 중 {ok}개 완료";
            if (_results.Count > 0)
                ResultList.SelectedIndex = 0;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnResultSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = ResultList.SelectedItem as ResultItem;
        ClearSelectionOverlay();
        if (_selected is null || !File.Exists(_selected.Raw.InputPath))
        {
            PreviewImage.Source = null;
            DetectedRect.Visibility = Visibility.Collapsed;
            UpdateManualButtons();
            return;
        }

        var item = _selected;
        try
        {
            var (before, after, cx, cy, cw, ch) = await Task.Run(() => BuildPreview(item.Raw));
            if (_selected != item) return;

            _beforeBmp = before;
            _afterBmp = after;
            _cropX = cx; _cropY = cy; _cropW = cw; _cropH = ch;

            RadioAfter.IsEnabled = after is not null;
            if (after is null)
                RadioBefore.IsChecked = true;

            RefreshPreviewImage();
            UpdatePreviewInfo(item.Raw);
        }
        catch (Exception ex)
        {
            PreviewInfoText.Text = $"미리보기 로드 실패: {ex.Message}";
        }
    }

    private void OnPreviewModeChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            RefreshPreviewImage();
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_busy || _selected is null || PreviewImage.Source is null) return;
        _dragging = true;
        _dragStart = ClampToImage(e.GetPosition(PreviewImage));
        PreviewHost.CaptureMouse();
        UpdateSelectionRectangle(_dragStart, _dragStart);
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging) return;
        var cur = ClampToImage(e.GetPosition(PreviewImage));
        UpdateSelectionRectangle(_dragStart, cur);
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        PreviewHost.ReleaseMouseCapture();
        var end = ClampToImage(e.GetPosition(PreviewImage));
        UpdateSelectionRectangle(_dragStart, end);

        double w = Math.Abs(end.X - _dragStart.X);
        double h = Math.Abs(end.Y - _dragStart.Y);
        if (w < 4 || h < 4)
        {
            ClearSelectionOverlay();
        }
        else
        {
            _selectedCropRect = new Rect(
                Math.Min(_dragStart.X, end.X),
                Math.Min(_dragStart.Y, end.Y),
                w, h);
        }
        UpdateManualButtons();
    }

    private void OnManualAutoClick(object sender, RoutedEventArgs e) => RunManualAsync(ManualRemoveMode.Auto);
    private void OnManualClearClick(object sender, RoutedEventArgs e) => RunManualAsync(ManualRemoveMode.TransparentClear);
    private void OnManualInpaintClick(object sender, RoutedEventArgs e) => RunManualAsync(ManualRemoveMode.Inpaint);

    private async void RunManualAsync(ManualRemoveMode mode)
    {
        if (_busy || _selected is null || _selectedCropRect is not { } rect) return;
        if (PreviewImage.ActualWidth <= 0 || PreviewImage.ActualHeight <= 0) return;

        // UI 미리보기 좌표 → 원본 이미지 좌표 변환
        double scaleX = _cropW / PreviewImage.ActualWidth;
        double scaleY = _cropH / PreviewImage.ActualHeight;
        int imgX = _cropX + (int)Math.Floor(rect.X * scaleX);
        int imgY = _cropY + (int)Math.Floor(rect.Y * scaleY);
        int imgW = Math.Max(4, (int)Math.Ceiling(rect.Width * scaleX));
        int imgH = Math.Max(4, (int)Math.Ceiling(rect.Height * scaleY));

        var inputPath = _selected.Raw.InputPath;
        var format = SelectedFormat;
        string? outputDir = _settings.OutputDirectory;

        SetBusy(true);
        StatusText.Text = $"수동 제거 중... {Path.GetFileName(inputPath)}";
        try
        {
            var result = await Task.Run(() => _service.ProcessManual(inputPath, format, imgX, imgY, imgW, imgH, mode, outputDir));
            var newItem = ToItem(result);
            int idx = _results.IndexOf(_selected);
            if (idx >= 0)
            {
                _results[idx] = newItem;
                ResultList.SelectedIndex = idx;
            }
            StatusText.Text = result.Status == CleanStatus.Success
                ? $"수동 제거 완료 → {Path.GetFileName(result.OutputPath)}"
                : $"수동 제거 실패: {result.Message}";
        }
        finally
        {
            ClearSelectionOverlay();
            SetBusy(false);
        }
    }

    private void RefreshPreviewImage()
    {
        var bmp = (RadioAfter.IsChecked == true && _afterBmp is not null) ? _afterBmp : _beforeBmp;
        PreviewImage.Source = bmp;

        if (_selected?.Raw.Detection is { } det && bmp is not null && _cropW > 0 && _cropH > 0)
        {
            PreviewImage.Dispatcher.BeginInvoke(() => DrawDetectedOverlay(det));
        }
        else
        {
            DetectedRect.Visibility = Visibility.Collapsed;
        }
    }

    private void DrawDetectedOverlay(DetectionResult det)
    {
        if (PreviewImage.ActualWidth <= 0 || PreviewImage.ActualHeight <= 0 || _cropW <= 0 || _cropH <= 0)
        {
            DetectedRect.Visibility = Visibility.Collapsed;
            return;
        }
        double sx = PreviewImage.ActualWidth / _cropW;
        double sy = PreviewImage.ActualHeight / _cropH;
        double x = (det.X - _cropX) * sx;
        double y = (det.Y - _cropY) * sy;
        double w = det.Width * sx;
        double h = det.Height * sy;

        if (x + w < 0 || y + h < 0 || x > PreviewImage.ActualWidth || y > PreviewImage.ActualHeight)
        {
            DetectedRect.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(DetectedRect, Math.Max(0, x));
        Canvas.SetTop(DetectedRect, Math.Max(0, y));
        DetectedRect.Width = Math.Max(2, w);
        DetectedRect.Height = Math.Max(2, h);
        DetectedRect.Visibility = Visibility.Visible;
    }

    private void UpdateSelectionRectangle(Point a, Point b)
    {
        Canvas.SetLeft(SelectionRect, Math.Min(a.X, b.X));
        Canvas.SetTop(SelectionRect, Math.Min(a.Y, b.Y));
        SelectionRect.Width = Math.Abs(b.X - a.X);
        SelectionRect.Height = Math.Abs(b.Y - a.Y);
        SelectionRect.Visibility = Visibility.Visible;
    }

    private void ClearSelectionOverlay()
    {
        _selectedCropRect = null;
        SelectionRect.Visibility = Visibility.Collapsed;
        UpdateManualButtons();
    }

    private Point ClampToImage(Point p) => new(
        Math.Clamp(p.X, 0, Math.Max(0, PreviewImage.ActualWidth)),
        Math.Clamp(p.Y, 0, Math.Max(0, PreviewImage.ActualHeight)));

    private void UpdateManualButtons()
    {
        bool enabled = !_busy && _selected is not null && _selectedCropRect is not null;
        BtnManualAuto.IsEnabled = enabled;
        BtnManualClear.IsEnabled = enabled;
        BtnManualInpaint.IsEnabled = enabled;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        FormatBox.IsEnabled = !busy;
        BtnSelectOutputDir.IsEnabled = !busy;
        BtnResetOutputDir.IsEnabled = !busy && !string.IsNullOrWhiteSpace(_settings.OutputDirectory);
        UpdateManualButtons();
    }

    private void UpdatePreviewInfo(CleanResult raw)
    {
        if (raw.Detection is { } d)
        {
            PreviewInfoText.Text =
                $"탐지: ({d.X},{d.Y}) {d.Width}×{d.Height} | 강도 α≈{d.EstimatedAlpha:F2} | 방식: {CleanService.StrategyText(raw.Strategy)} | 드래그로 수동 재지정 가능";
        }
        else
        {
            PreviewInfoText.Text = "자동 미검출 — 미리보기에서 워터마크 영역을 드래그한 뒤 아래 수동 버튼을 누르세요.";
        }
    }

    private static (BitmapSource Before, BitmapSource? After, int CropX, int CropY, int CropW, int CropH) BuildPreview(CleanResult raw)
    {
        var beforeMedia = ImageIo.Load(raw.InputPath);
        var f0 = beforeMedia.Frames[0];
        int cw = Math.Min(f0.Width, 260);
        int ch = Math.Min(f0.Height, 260);
        int cx = f0.Width - cw;
        int cy = f0.Height - ch;

        var beforeBmp = ImageIo.ToPreviewBitmap(f0.Crop(cx, cy, cw, ch));
        BitmapSource? afterBmp = null;

        if (raw.OutputPath is not null && File.Exists(raw.OutputPath))
        {
            var afterMedia = ImageIo.Load(raw.OutputPath);
            afterBmp = ImageIo.ToPreviewBitmap(afterMedia.Frames[0].Crop(cx, cy, cw, ch));
        }

        return (beforeBmp, afterBmp, cx, cy, cw, ch);
    }

    private static ResultItem ToItem(CleanResult r)
    {
        string detail = r.Status == CleanStatus.Success
            ? Path.GetFileName(r.OutputPath!)
            : r.Message ?? string.Empty;
        return new ResultItem(
            Path.GetFileName(r.InputPath),
            CleanService.StatusText(r.Status),
            CleanService.StrategyText(r.Strategy),
            detail,
            r);
    }
}
