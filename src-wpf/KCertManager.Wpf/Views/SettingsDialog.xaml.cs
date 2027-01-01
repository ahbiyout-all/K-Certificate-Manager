using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using KCertManager.Wpf.Services;
using KCertManager.Wpf.ViewModels;

namespace KCertManager.Wpf.Views
{
    public partial class SettingsDialog : Window
    {
        private readonly MainViewModel? _vm;
        private bool _isInitializing = true;
        private bool _isUpdatingSchedule;

        public SettingsDialog(MainViewModel? vm)
        {
            InitializeComponent();
            _vm = vm;
            DataContext = _vm;

            if (_vm != null)
            {
                switch (_vm.CurrentTheme?.ToLowerInvariant())
                {
                    case "gray":
                    case "pastel-gray":
                        RbThemeGray.IsChecked = true;
                        break;
                    case "white":
                    case "pastel-white":
                    case "classic":
                        RbThemeWhite.IsChecked = true;
                        break;
                    case "beige":
                    case "pastel-beige":
                        RbThemeBeige.IsChecked = true;
                        break;
                    case "dark":
                    case "pastel-black":
                    default:
                        RbThemeDark.IsChecked = true;
                        break;
                }

                if (_vm.IsSimpleMode)
                {
                    RbModeSimple.IsChecked = true;
                }
                else
                {
                    RbModeAdvanced.IsChecked = true;
                }

                ChkExcludeLocalLowGpkiScan.IsChecked = _vm.ExcludeLocalLowGpkiScan;
                ChkAutoOpenUsbFolderOnComplete.IsChecked = _vm.AutoOpenUsbFolderOnComplete;
                ChkAutoCheckUpdatesOnStartup.IsChecked = _vm.AutoCheckUpdatesOnStartup;
                ChkAutoDownloadUpdatesInBackground.IsChecked = _vm.AutoDownloadUpdatesInBackground;
                ChkAutoDownloadUpdatesInBackground.IsEnabled = _vm.AutoCheckUpdatesOnStartup;
                ChkShowMaintenanceReminderOnStartup.IsChecked = _vm.ShowMaintenanceReminderOnStartup;
                ChkKeepConflictBackupsOnEmptyTrash.IsChecked = _vm.KeepConflictBackupsOnEmptyTrash;
                SelectExpiryWarningDaysCombo(_vm.ExpiryWarningDays);
            }

            ChkDailyExpirySchedule.IsEnabled = false;
            TxtDailyExpiryScheduleStatus.Text = "자동 점검 등록 상태 확인 중...";
            _isInitializing = false;
            Loaded += SettingsDialog_Loaded;
        }

        private async void SettingsDialog_Loaded(object sender, RoutedEventArgs e)
        {
            await RefreshDailyScheduleStatusAsync();
        }

        private async Task RefreshDailyScheduleStatusAsync()
        {
            if (_isUpdatingSchedule) return;
            _isUpdatingSchedule = true;
            ChkDailyExpirySchedule.IsEnabled = false;
            try
            {
                bool registered = await ExpiryReminderScheduler.IsTaskRegisteredAsync();
                _isInitializing = true;
                ChkDailyExpirySchedule.IsChecked = registered;
                _isInitializing = false;
                TxtDailyExpiryScheduleStatus.Text = registered
                    ? $"등록됨 (매일 {ExpiryReminderScheduler.DefaultTime}에 만료 임박·만료 인증서가 있을 때만 안내)"
                    : "미등록 — 체크하면 Windows 작업 스케줄러에 자동 점검 작업을 등록합니다.";
            }
            catch
            {
                TxtDailyExpiryScheduleStatus.Text = "자동 점검 등록 상태를 확인하지 못했습니다.";
            }
            finally
            {
                _isInitializing = false;
                _isUpdatingSchedule = false;
                ChkDailyExpirySchedule.IsEnabled = true;
            }
        }

        private async void ChkDailyExpirySchedule_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _isUpdatingSchedule) return;
            _isUpdatingSchedule = true;
            bool enable = ChkDailyExpirySchedule.IsChecked == true;
            ChkDailyExpirySchedule.IsEnabled = false;
            TxtDailyExpiryScheduleStatus.Text = enable
                ? "작업 스케줄러에 자동 점검 알림 등록 중..."
                : "작업 스케줄러에서 자동 점검 알림 해제 중...";

            try
            {
                var (ok, msg) = enable
                    ? await ExpiryReminderScheduler.RegisterDailyTaskAsync()
                    : await ExpiryReminderScheduler.UnregisterTaskAsync();

                if (!ok)
                {
                    bool actualState = await ExpiryReminderScheduler.IsTaskRegisteredAsync();
                    _isInitializing = true;
                    ChkDailyExpirySchedule.IsChecked = actualState;
                    _isInitializing = false;
                    UserFriendlyMessageHelper.ShowWarning(msg, "자동 만료 점검 스케줄러", null, this);
                }
                else
                {
                    _vm?.ShowToast(msg);
                }

                TxtDailyExpiryScheduleStatus.Text = msg;
            }
            catch (Exception ex)
            {
                bool actualState = await ExpiryReminderScheduler.IsTaskRegisteredAsync();
                _isInitializing = true;
                ChkDailyExpirySchedule.IsChecked = actualState;
                _isInitializing = false;
                string errMsg = $"작업 스케줄러 처리 중 오류: {ex.Message}";
                TxtDailyExpiryScheduleStatus.Text = errMsg;
                UserFriendlyMessageHelper.ShowWarning(errMsg, "자동 만료 점검 스케줄러", null, this);
            }
            finally
            {
                _isInitializing = false;
                _isUpdatingSchedule = false;
                ChkDailyExpirySchedule.IsEnabled = true;
            }
        }

        private void SelectExpiryWarningDaysCombo(int days)
        {
            int target = days switch
            {
                <= 14 => 14,
                <= 30 => 30,
                <= 60 => 60,
                _ => 90
            };

            foreach (var item in CmbExpiryWarningDays.Items)
            {
                if (item is ComboBoxItem cbi && int.TryParse(cbi.Tag?.ToString(), out int tagVal) && tagVal == target)
                {
                    CmbExpiryWarningDays.SelectedItem = cbi;
                    return;
                }
            }

            CmbExpiryWarningDays.SelectedIndex = 1; // 30일 전
        }

        private void ChkAutoOpenUsbFolderOnComplete_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;
            _vm.AutoOpenUsbFolderOnComplete = ChkAutoOpenUsbFolderOnComplete.IsChecked == true;
        }

        private void ChkExcludeLocalLowGpkiScan_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;
            _vm.ExcludeLocalLowGpkiScan = ChkExcludeLocalLowGpkiScan.IsChecked == true;
        }

        private void ChkAutoCheckUpdatesOnStartup_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;
            bool enabled = ChkAutoCheckUpdatesOnStartup.IsChecked == true;
            _vm.AutoCheckUpdatesOnStartup = enabled;
            ChkAutoDownloadUpdatesInBackground.IsEnabled = enabled;
        }

        private void ChkAutoDownloadUpdatesInBackground_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;
            _vm.AutoDownloadUpdatesInBackground = ChkAutoDownloadUpdatesInBackground.IsChecked == true;
        }

        private void ChkShowMaintenanceReminderOnStartup_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;
            _vm.ShowMaintenanceReminderOnStartup = ChkShowMaintenanceReminderOnStartup.IsChecked == true;
        }

        private void ChkKeepConflictBackupsOnEmptyTrash_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;
            _vm.KeepConflictBackupsOnEmptyTrash = ChkKeepConflictBackupsOnEmptyTrash.IsChecked == true;
        }

        private void CmbExpiryWarningDays_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;
            if (CmbExpiryWarningDays.SelectedItem is ComboBoxItem cbi &&
                int.TryParse(cbi.Tag?.ToString(), out int days))
            {
                _vm.ExpiryWarningDays = days;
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
                else
                {
                    UserFriendlyMessageHelper.ShowInfo(
                        "아직 생성된 업데이트 로그가 없습니다.\n업데이트를 확인하거나 설치를 진행하면 로그가 로컬에 기록됩니다.",
                        "업데이트 로그",
                        this);
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "업데이트 로그 열기");
            }
        }

        private void BtnRestartStagedUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_vm == null) return;
            if (_vm.RestartToApplyUpdateCommand.CanExecute(null))
            {
                _vm.RestartToApplyUpdateCommand.Execute(null);
            }
        }

        private void BtnQuickDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mw)
            {
                Close();
                mw.OpenDiagnosticsFromExternal();
                return;
            }
            if (_vm == null) return;
            try
            {
                var dialog = new DiagnosticsRepairDialog(
                    _vm.AllCertificates,
                    _vm.BackupService,
                    () => _vm.RefreshAllCertificatesCompleteAsync())
                {
                    Owner = this
                };
                if (dialog.ShowDialog() == true || dialog.HasMadeChanges)
                {
                    _vm.RefreshTrash();
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "종합 점검 창 열기");
            }
        }

        private void BtnQuickFolderTreeCleanup_Click(object sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mw)
            {
                Close();
                mw.OpenFolderTreeCleanupFromExternal();
                return;
            }
            if (_vm == null) return;
            try
            {
                var dialog = new FolderTreeCleanupDialog(
                    _vm.CustomSearchPaths,
                    () => _vm.RefreshAllCertificatesCompleteAsync())
                {
                    Owner = this
                };
                if (dialog.ShowDialog() == true || dialog.HasMadeChanges)
                {
                    _vm.RefreshTrash();
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "폴더 트리 정리 창 열기");
            }
        }

        private void BtnQuickConflictBackups_Click(object sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mw)
            {
                Close();
                mw.OpenTrashConflictBackupsFromExternal();
                return;
            }
            try
            {
                var dialog = new TrashDialog(openConflictBackupsOnly: true) { Owner = this };
                if ((dialog.ShowDialog() == true || dialog.AnyItemRestored) && _vm != null)
                {
                    _ = _vm.RefreshCertificatesAsync();
                }
                _vm?.RefreshTrash();
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "충돌 백업 복원 창 열기");
            }
        }

        private void RbTheme_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;

            if (RbThemeDark.IsChecked == true) _vm.CurrentTheme = "dark";
            else if (RbThemeGray.IsChecked == true) _vm.CurrentTheme = "gray";
            else if (RbThemeWhite.IsChecked == true) _vm.CurrentTheme = "white";
            else if (RbThemeBeige.IsChecked == true) _vm.CurrentTheme = "beige";
        }

        private void RbMode_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing || _vm == null) return;

            if (RbModeSimple.IsChecked == true)
            {
                _vm.IsSimpleMode = true;
            }
            else if (RbModeAdvanced.IsChecked == true)
            {
                _vm.IsAdvancedUIMode = true;
            }
        }

        private void BtnResetDefaults_Click(object sender, RoutedEventArgs e)
        {
            if (_vm == null) return;

            _isInitializing = true;
            _vm.CurrentTheme = "dark";
            _vm.IsSimpleMode = true;
            _vm.DontShowStartupWorkflowAgain = false;
            _vm.ExcludeLocalLowGpkiScan = true;
            _vm.AutoOpenUsbFolderOnComplete = false;
            _vm.AutoCheckUpdatesOnStartup = true;
            _vm.AutoDownloadUpdatesInBackground = true;
            _vm.ShowMaintenanceReminderOnStartup = true;
            _vm.ExpiryWarningDays = 30;
            _vm.KeepConflictBackupsOnEmptyTrash = true;

            RbThemeDark.IsChecked = true;
            RbModeSimple.IsChecked = true;
            ChkDontShowStartupWorkflowAgain.IsChecked = false;
            ChkExcludeLocalLowGpkiScan.IsChecked = true;
            ChkAutoOpenUsbFolderOnComplete.IsChecked = false;
            ChkAutoCheckUpdatesOnStartup.IsChecked = true;
            ChkAutoDownloadUpdatesInBackground.IsChecked = true;
            ChkAutoDownloadUpdatesInBackground.IsEnabled = true;
            ChkShowMaintenanceReminderOnStartup.IsChecked = true;
            ChkKeepConflictBackupsOnEmptyTrash.IsChecked = true;
            SelectExpiryWarningDaysCombo(30);
            _isInitializing = false;

            _vm.ShowToast("⚙️ 환경 설정이 기본값으로 초기화되었습니다.");
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
