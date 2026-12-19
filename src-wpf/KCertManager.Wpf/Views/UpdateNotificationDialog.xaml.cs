using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;

namespace KCertManager.Wpf.Views
{
    public partial class UpdateNotificationDialog : Window
    {
        private readonly AppUpdateInfo _updateInfo;
        private CancellationTokenSource? _cts;
        private bool _isUpdating;

        public string DownloadUrl { get; set; } = "https://github.com/AhBiYout-all/K-Certificate-Manager/releases";
        public string ReleaseUrl { get; set; } = "https://github.com/AhBiYout-all/K-Certificate-Manager/releases";

        public UpdateNotificationDialog(AppUpdateInfo updateInfo)
            : this(
                updateInfo.CurrentVersion,
                updateInfo.LatestVersion,
                updateInfo.ReleaseName,
                updateInfo.ReleaseNotes,
                updateInfo.DownloadUrl ?? updateInfo.ReleaseUrl,
                updateInfo.ReleaseUrl,
                updateInfo.AssetName,
                updateInfo.AssetSizeBytes,
                updateInfo.ExpectedSha256,
                updateInfo.Sha256Url)
        {
        }

        public UpdateNotificationDialog(
            string currentVersion,
            string latestVersion,
            string releaseName,
            string releaseNotes,
            string downloadUrl,
            string releaseUrl,
            string? assetName = null,
            long? assetSizeBytes = null,
            string? expectedSha256 = null,
            string? sha256Url = null)
        {
            InitializeComponent();

            if (!string.IsNullOrWhiteSpace(downloadUrl)) DownloadUrl = downloadUrl;
            if (!string.IsNullOrWhiteSpace(releaseUrl)) ReleaseUrl = releaseUrl;

            _updateInfo = new AppUpdateInfo
            {
                HasUpdate = true,
                CurrentVersion = currentVersion,
                LatestVersion = latestVersion,
                ReleaseName = releaseName,
                ReleaseNotes = releaseNotes,
                DownloadUrl = DownloadUrl,
                ReleaseUrl = ReleaseUrl,
                AssetName = assetName,
                AssetSizeBytes = assetSizeBytes,
                ExpectedSha256 = expectedSha256,
                Sha256Url = sha256Url
            };

            TxtCurrentVersion.Text = $"v{currentVersion}";
            TxtLatestVersion.Text = $"v{latestVersion}";
            TxtReleaseNotes.Text = string.IsNullOrWhiteSpace(releaseNotes)
                ? "• 새로운 기능 추가 및 시스템 안정성/보안 패치가 적용되었습니다."
                : releaseNotes;

            var pkgName = !string.IsNullOrWhiteSpace(assetName)
                ? assetName
                : $"kcert-manager-v{latestVersion}-setup.exe";
            var sizeSuffix = assetSizeBytes.HasValue && assetSizeBytes.Value > 0
                ? $" ({assetSizeBytes.Value / (1024.0 * 1024.0):F1} MB)"
                : "";
            var integrityNote = (!string.IsNullOrWhiteSpace(expectedSha256) || !string.IsNullOrWhiteSpace(sha256Url))
                ? " · SHA-256 무결성 검증 지원"
                : "";
            TxtPackageSummary.Text = $"대상 패키지: {pkgName}{sizeSuffix}{integrityNote} · 브라우저 이동 없이 앱에서 바로 설치·재시작합니다.";
        }

        private async void DownloadUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_isUpdating) return;
            _isUpdating = true;

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            PnlError.Visibility = Visibility.Collapsed;
            BtnOpenUpdateLog.Visibility = Visibility.Collapsed;
            PnlProgress.Visibility = Visibility.Visible;
            BtnConfirmUpdate.IsEnabled = false;
            BtnHeaderClose.IsEnabled = false;
            TxtConfirmLabel.Text = "자동 다운로드 · 설치 중...";
            TxtCancelLabel.Text = "취소";

            try
            {
                var progress = new Progress<UpdateInstallProgress>(p =>
                {
                    UpdateProgressBar.Value = p.Percentage;
                    TxtProgressPercent.Text = $"{p.Percentage}%";
                    TxtProgressStage.Text = p.Stage switch
                    {
                        "downloading" => "⬇️ 업데이트 파일 다운로드 중...",
                        "verifying" => "🛡️ 파일 형식 및 SHA-256 무결성 검증 중...",
                        "installing" => "⚙️ 자동 설치 및 재시작 준비 중...",
                        "completed" => "✅ 셀프 업데이트 설치가 시작되었습니다",
                        _ => "업데이트 진행 중..."
                    };
                    TxtProgressDetail.Text = p.Message;
                });

                var result = await UpdateCheckerService.DownloadAndInstallAsync(_updateInfo, progress, _cts.Token);

                if (result.Success && result.ShouldShutdownForInstall)
                {
                    ActivityLogService.Instance.Log(
                        LogCategory.SECURITY,
                        LogLevel.SUCCESS,
                        "셀프 업데이트 시작",
                        $"v{_updateInfo.CurrentVersion} -> v{_updateInfo.LatestVersion} (SHA-256 검증: {(result.Sha256Verified ? "통과" : "헤더 검증")})",
                        _updateInfo.AssetName ?? "setup.exe",
                        "SelfUpdate");
                    _isUpdating = false;
                    DialogResult = true;
                    Close();
                    Application.Current?.Shutdown();
                    return;
                }

                ActivityLogService.Instance.Log(
                    LogCategory.SECURITY,
                    LogLevel.WARN,
                    "셀프 업데이트 중단/실패",
                    result.Message,
                    _updateInfo.AssetName ?? "setup.exe",
                    "SelfUpdate");

                BtnConfirmUpdate.IsEnabled = true;
                BtnHeaderClose.IsEnabled = true;
                TxtConfirmLabel.Text = "다시 시도 (자동 다운로드 · 설치)";
                TxtCancelLabel.Text = "나중에 하기";
                PnlError.Visibility = Visibility.Visible;
                TxtErrorDetail.Text = result.Message;
                BtnOpenUpdateLog.Visibility = !string.IsNullOrWhiteSpace(UpdateCheckerService.LastUpdateLogPath) && File.Exists(UpdateCheckerService.LastUpdateLogPath)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                BtnConfirmUpdate.IsEnabled = true;
                BtnHeaderClose.IsEnabled = true;
                TxtConfirmLabel.Text = "다시 시도 (자동 다운로드 · 설치)";
                TxtCancelLabel.Text = "나중에 하기";
                PnlError.Visibility = Visibility.Visible;
                TxtErrorDetail.Text = $"업데이트 진행 중 오류가 발생했습니다: {ex.Message}";
                BtnOpenUpdateLog.Visibility = !string.IsNullOrWhiteSpace(UpdateCheckerService.LastUpdateLogPath) && File.Exists(UpdateCheckerService.LastUpdateLogPath)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            finally
            {
                _isUpdating = false;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void BtnOpenUpdateLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var logPath = UpdateCheckerService.LastUpdateLogPath;
                if (!string.IsNullOrWhiteSpace(logPath) && File.Exists(logPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = logPath,
                        UseShellExecute = true
                    });
                }
            }
            catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (_isUpdating)
            {
                _cts?.Cancel();
                return;
            }
            DialogResult = false;
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            base.OnClosed(e);
        }
    }
}
