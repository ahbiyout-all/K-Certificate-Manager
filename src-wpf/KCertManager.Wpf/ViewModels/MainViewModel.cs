using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using KCert.Core.Diagnostics;
using KCert.Core.Discovery;
using KCert.Core.HardwareGuard;
using KCert.Core.Vault;
using KCertManager.Wpf.Common;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;
using KCertManager.Wpf.Views;
using Microsoft.Win32;

namespace KCertManager.Wpf.ViewModels
{
    public class MainViewModel : ViewModelBase, IDisposable
    {
        private readonly CertificateScannerService _scannerService = new();
        private readonly CertificateBackupService _backupService = new();
        private readonly UsbDriveWatcher _driveWatcher = new();

        private ObservableCollection<CertificateItem> _allCertificates = new();
        private ObservableCollection<CertificateItem> _filteredCertificates = new();
        private ObservableCollection<DriveItem> _removableDrives = new();
        private ObservableCollection<DriveItem> _availableTargetDrives = new();
        private ObservableCollection<DriveItem> _allDrives = new();
        private ObservableCollection<BackupHistoryItem> _backupHistory = new();
        private ObservableCollection<TrashItem> _trashItems = new();
        private List<string> _customSearchPaths = new();

        private CertificateItem? _selectedCertificate;
        private DriveItem? _selectedTargetDrive;
        private string _selectedFilter = "ALL";
        private string _searchKeyword = string.Empty;
        private bool _isBusy;
        private string _statusMessage = "준비 완료 (오프라인 보안)";
        private List<TrashItem> _lastDeletedBatch = new();
        private bool _canUndo;
        private int _scanGeneration;

        private bool _isSimpleMode = true;
        private bool _isDriveAdvancedMode;
        private bool _showAllDrivesInStatus;
        private string _currentTheme = "dark";
        private string _currentSortMember = "NotAfter";
        private bool _isSortAscending = true;
        private bool _isExpiryBannerDismissed;

        private bool _isSoundEnabled = true;
        private bool _isToastVisible;
        private string _toastMessage = string.Empty;
        private bool _toastHasIntegrityBadge;
        private string _toastFilePath = string.Empty;
        private string _toastFileSize = string.Empty;
        private CancellationTokenSource? _toastCts;
        private CancellationTokenSource? _scanCts;

        private bool _isGuidedWorkflowActive;
        private string _guidedWorkflowType = "pc_to_usb";
        private int _guidedWorkflowStep = 1;
        private string _guidedWorkflowTitle = "🚀 PC ➔ USB 백업 가이드 모션";
        private string _guidedWorkflowStepTitle = "1단계: 복사할 인증서 선택";
        private string _guidedWorkflowStepDescription = "목록에서 USB로 복사할 인증서를 선택(체크)해 주세요.";

        public MainViewModel()
        {
            // SettingsService로부터 저장된 사용자 환경설정(테마, 사운드, 시작가이드, 모드) 복원
            var settings = SettingsService.Instance.Settings;
            _currentTheme = settings.Theme ?? "dark";
            _isSoundEnabled = settings.IsSoundEnabled;
            _soundVolume = settings.SoundVolume;
            _isSimpleMode = settings.IsSimpleMode;
            _dontShowStartupWorkflowAgain = settings.DontShowStartupWorkflowAgain;
            _excludeLocalLowGpkiScan = settings.ExcludeLocalLowGpkiScan;
            _autoOpenUsbFolderOnComplete = settings.AutoOpenUsbFolderOnComplete;
            _autoCheckUpdatesOnStartup = settings.AutoCheckUpdatesOnStartup;
            _autoDownloadUpdatesInBackground = settings.AutoDownloadUpdatesInBackground;
            _showMaintenanceReminderOnStartup = settings.ShowMaintenanceReminderOnStartup;
            _expiryWarningDays = Math.Clamp(settings.ExpiryWarningDays, 1, 365);
            _keepConflictBackupsOnEmptyTrash = settings.KeepConflictBackupsOnEmptyTrash;
            CertificateItem.ExpiryWarningDays = _expiryWarningDays;

            // 앱 시작 시 초기 테마 리소스 완전 강제 적용 (시작 시 브러시 누락 방지)
            ApplyTheme(_currentTheme);

            // Commands
            RefreshCommand = new RelayCommand(async () =>
            {
                UsbStorageGuard.InvalidateUsbCache();
                CertLocationScanner.ClearRemovableDriveCache();
                _ = RefreshDrivesAsync();
                await RefreshCertificatesAsync();
            });
            BackupSelectedCommand = new RelayCommand(async () => await BackupSelectedAsync(), () => SelectedCertificatesCount > 0);
            BackupAllCommand = new RelayCommand(async () => await BackupAllAsync(), () => FilteredCertificates.Any());
            DeleteSelectedCommand = new RelayCommand(DeleteSelected, () => SelectedCertificatesCount > 0 || SelectedCertificate != null);
            CleanExpiredCommand = new RelayCommand(CleanExpired, () => ExpiredCount > 0);
            UndoDeleteCommand = new RelayCommand(UndoDelete, () => CanUndo);
            SelectAllCommand = new RelayCommand<bool?>(SelectAll);
            QuickBackupToDriveCommand = new RelayCommand<DriveItem>(async (drive) => await QuickBackupToDriveAsync(drive));
            EjectDriveCommand = new RelayCommand<DriveItem>(ExecuteEjectDrive);
            DismissExpiryBannerCommand = new RelayCommand(() =>
            {
                _isExpiryBannerDismissed = true;
                OnPropertyChanged(nameof(HasExpiryAlert));
            });
            CheckUpdatesCommand = new RelayCommand(async () => await CheckForAppUpdatesAsync(), () => !IsUpdateCheckRunning);
            RestartToApplyUpdateCommand = new RelayCommand(ExecuteRestartToApplyStagedUpdate, () => HasStagedUpdateReady);
            DismissStagedUpdateBannerCommand = new RelayCommand(() =>
            {
                _isStagedUpdateBannerDismissed = true;
                OnPropertyChanged(nameof(HasStagedUpdate));
            });
            ShowStartupWorkflowCommand = new RelayCommand(ShowStartupWorkflowDialog);
            CloseToastCommand = new RelayCommand(() => IsToastVisible = false);
            ToggleSoundCommand = new RelayCommand(() => ToggleSound());
            TestSoundCommand = new RelayCommand(() => PlayTestSound());

            StartGuidedWorkflowCommand = new RelayCommand<string>(async t => await StartGuidedWorkflowAsync(t));
            NextGuidedStepCommand = new RelayCommand(NextGuidedStep);
            PrevGuidedStepCommand = new RelayCommand(PrevGuidedStep);
            EndGuidedWorkflowCommand = new RelayCommand(EndGuidedWorkflow);
            GuidedExecuteCopyCommand = new RelayCommand(ExecuteGuidedCopy);

            ToggleCertificateDetailSidebarCommand = new RelayCommand(() => IsCertificateDetailSidebarVisible = !IsCertificateDetailSidebarVisible);
            CloseCertificateDetailSidebarCommand = new RelayCommand(() => IsCertificateDetailSidebarVisible = false);
            CopySelectedCertDetailsCommand = new RelayCommand(CopySelectedCertDetails);
            OpenSelectedCertDirectoryCommand = new RelayCommand(OpenSelectedCertDirectory);
            MoveSelectedCertToStandardCommand = new RelayCommand(async () => await MoveSelectedCertToStandardAsync(), () => SelectedCertificate != null && SelectedCertificate.IsCustomPath);
            DeleteSingleCertificateCommand = new RelayCommand(DeleteSingleCertificate, () => SelectedCertificate != null);

            // Drive Watcher with debounced and non-blocking async event handling
            Action onDrivesChangedAction = () =>
            {
                try
                {
                    UsbStorageGuard.InvalidateUsbCache();
                    CertLocationScanner.ClearRemovableDriveCache();
                    _ = RefreshDrivesAsync();
                    _ = RefreshCertificatesAsync();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Drive Change Update Warning] {ex.Message}");
                }
            };

            // UsbStorageGuard already fires DrivesChanged alongside DriveArrived/DriveRemoved for the same debounced batch;
            // subscribe only to DrivesChanged to prevent duplicate scan cancellation storms.
            _driveWatcher.DrivesChanged += (s, e) =>
            {
                onDrivesChangedAction();
            };

            // Start local certificate discovery, drive discovery, trash refresh, and hardware watcher concurrently without blocking UI thread
            _ = RefreshCertificatesAsync();
            _ = RefreshDrivesAsync();
            _ = RefreshTrashAsync();

            _ = Task.Run(async () =>
            {
                try
                {
                    // WMI/DeviceIoControl USB 캐시 사전 예열 및 드라이브 감시기 백그라운드 시작
                    _ = UsbStorageGuard.PrefetchUsbInterfaceDriveLettersAsync();
                    _driveWatcher.Start();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[DriveWatcher Start Error] {ex.Message}");
                }

                // 앱 시작 시 백그라운드 자동 업데이트 확인 및 사용자 알림 팝업 창 연동
                try
                {
                    string? completedVer = UpdateCheckerService.TryConsumeCompletedUpdateVersion();
                    if (!string.IsNullOrWhiteSpace(completedVer))
                    {
                        DispatchSafe(() =>
                        {
                            ShowToast($"🎉 v{completedVer} 셀프 업데이트가 완료되었습니다.");
                            StatusMessage = $"셀프 업데이트 완료 (v{completedVer})";
                        });
                    }

                    await Task.Delay(1200);

                    bool hasUpdate = false;
                    if (AutoCheckUpdatesOnStartup)
                    {
                        hasUpdate = await CheckForAppUpdatesAsync(isSilentWhenUpToDate: true, allowSilentBackgroundDownload: AutoDownloadUpdatesInBackground);
                    }

                    // 시작 시 만료·위치 오류 알림(자동 삭제 없음, 안내 토스트만 표시)
                    if (!hasUpdate && ShowMaintenanceReminderOnStartup)
                    {
                        await Task.Delay(400);
                        DispatchSafe(() =>
                        {
                            if (ExpiredCount > 0 || CustomPathCount > 0)
                            {
                                var parts = new List<string>();
                                if (ExpiredCount > 0) parts.Add($"만료 {ExpiredCount}건");
                                if (CustomPathCount > 0) parts.Add($"위치 오류 {CustomPathCount}건");
                                ShowToast($"🩺 점검 권장: {string.Join(" · ", parts)} (점검·정리 메뉴에서 확인, 자동 삭제 안 함)");
                            }
                        });
                    }

                    // 새 버전 업데이트 팝업이 표시되지 않은 경우에만 시작 작업 선택 창 다이얼로그 안내
                    if (!_didShowUpdateDialogLastCheck && !DontShowStartupWorkflowAgain)
                    {
                        DispatchSafe(() =>
                        {
                            ShowStartupWorkflowDialog();
                        });
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Startup Auto Update Check] {ex.Message}");
                }
            });
        }

        private static void DispatchSafe(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return;
            }
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                dispatcher.BeginInvoke(action);
            }
        }

        private static Task DispatchSafeAsync(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return Task.CompletedTask;
            }
            if (dispatcher.CheckAccess())
            {
                action();
                return Task.CompletedTask;
            }
            return dispatcher.InvokeAsync(action).Task;
        }

        private static string? SafeGetFullPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return path.Trim();
            }
        }

        #region Properties

        public bool IsSimpleMode
        {
            get => _isSimpleMode;
            set
            {
                if (SetProperty(ref _isSimpleMode, value))
                {
                    SettingsService.Instance.IsSimpleMode = value;
                    OnPropertyChanged(nameof(IsAdvancedUIMode));
                }
            }
        }

        public bool IsAdvancedUIMode
        {
            get => !_isSimpleMode;
            set
            {
                if (value)
                {
                    IsSimpleMode = false;
                }
                else
                {
                    IsSimpleMode = true;
                }
            }
        }

        public bool IsDriveAdvancedMode
        {
            get => _isDriveAdvancedMode;
            set
            {
                if (SetProperty(ref _isDriveAdvancedMode, value))
                {
                    OnPropertyChanged(nameof(IsDriveBasicMode));
                }
            }
        }

        public bool IsDriveBasicMode
        {
            get => !_isDriveAdvancedMode;
            set
            {
                if (value)
                {
                    IsDriveAdvancedMode = false;
                }
            }
        }

        public bool ShowAllDrivesInStatus
        {
            get => _showAllDrivesInStatus;
            set
            {
                if (SetProperty(ref _showAllDrivesInStatus, value))
                {
                    OnPropertyChanged(nameof(ShowOnlyUsbDrivesInStatus));
                    OnPropertyChanged(nameof(DisplayedStatusDrives));
                    OnPropertyChanged(nameof(ConnectedUsbCount));
                }
            }
        }

        public bool ShowOnlyUsbDrivesInStatus
        {
            get => !_showAllDrivesInStatus;
            set
            {
                if (value)
                {
                    ShowAllDrivesInStatus = false;
                }
            }
        }

        private int _soundVolume = 40;
        public int SoundVolume
        {
            get => _soundVolume;
            set
            {
                if (SetProperty(ref _soundVolume, value))
                {
                    SettingsService.Instance.SoundVolume = value;
                    if (value > 0 && !_isSoundEnabled)
                    {
                        _isSoundEnabled = true;
                        SettingsService.Instance.IsSoundEnabled = true;
                        OnPropertyChanged(nameof(IsSoundEnabled));
                    }
                    OnPropertyChanged(nameof(SoundVolumeText));
                    OnPropertyChanged(nameof(SoundIcon));
                }
            }
        }

        public string SoundVolumeText => IsSoundEnabled && SoundVolume > 0 ? $"{SoundVolume}%" : "OFF";
        public string SoundIcon => IsSoundEnabled && SoundVolume > 0 ? (SoundVolume > 50 ? "🔊" : "🔉") : "🔇";

        public bool IsSoundEnabled
        {
            get => _isSoundEnabled;
            set
            {
                if (SetProperty(ref _isSoundEnabled, value))
                {
                    SettingsService.Instance.IsSoundEnabled = value;
                    OnPropertyChanged(nameof(SoundVolumeText));
                    OnPropertyChanged(nameof(SoundIcon));
                }
            }
        }

        private bool _dontShowStartupWorkflowAgain = false;
        public bool DontShowStartupWorkflowAgain
        {
            get => _dontShowStartupWorkflowAgain;
            set
            {
                if (SetProperty(ref _dontShowStartupWorkflowAgain, value))
                {
                    SettingsService.Instance.DontShowStartupWorkflowAgain = value;
                }
            }
        }

        private bool _excludeLocalLowGpkiScan = true;
        public bool ExcludeLocalLowGpkiScan
        {
            get => _excludeLocalLowGpkiScan;
            set
            {
                if (SetProperty(ref _excludeLocalLowGpkiScan, value))
                {
                    SettingsService.Instance.ExcludeLocalLowGpkiScan = value;
                    KCert.Core.Discovery.CertLocationScanner.ExcludeLocalLowGpkiScan = value;
                    _ = RefreshCertificatesAsync();
                }
            }
        }

        private bool _autoOpenUsbFolderOnComplete = false;
        public bool AutoOpenUsbFolderOnComplete
        {
            get => _autoOpenUsbFolderOnComplete;
            set
            {
                if (SetProperty(ref _autoOpenUsbFolderOnComplete, value))
                {
                    SettingsService.Instance.AutoOpenUsbFolderOnComplete = value;
                }
            }
        }

        private bool _autoCheckUpdatesOnStartup = true;
        public bool AutoCheckUpdatesOnStartup
        {
            get => _autoCheckUpdatesOnStartup;
            set
            {
                if (SetProperty(ref _autoCheckUpdatesOnStartup, value))
                {
                    SettingsService.Instance.AutoCheckUpdatesOnStartup = value;
                }
            }
        }

        private bool _autoDownloadUpdatesInBackground = true;
        public bool AutoDownloadUpdatesInBackground
        {
            get => _autoDownloadUpdatesInBackground;
            set
            {
                if (SetProperty(ref _autoDownloadUpdatesInBackground, value))
                {
                    SettingsService.Instance.AutoDownloadUpdatesInBackground = value;
                }
            }
        }

        private bool _showMaintenanceReminderOnStartup = true;
        public bool ShowMaintenanceReminderOnStartup
        {
            get => _showMaintenanceReminderOnStartup;
            set
            {
                if (SetProperty(ref _showMaintenanceReminderOnStartup, value))
                {
                    SettingsService.Instance.ShowMaintenanceReminderOnStartup = value;
                }
            }
        }

        private int _expiryWarningDays = 30;
        public int ExpiryWarningDays
        {
            get => _expiryWarningDays;
            set
            {
                int clamped = Math.Clamp(value, 1, 365);
                if (SetProperty(ref _expiryWarningDays, clamped))
                {
                    SettingsService.Instance.ExpiryWarningDays = clamped;
                    CertificateItem.ExpiryWarningDays = clamped;
                    foreach (var cert in _allCertificates)
                    {
                        cert?.NotifyExpiryStatusChanged();
                    }
                    UpdateCounts();
                    OnPropertyChanged(nameof(HasExpiryAlert));
                    OnPropertyChanged(nameof(ExpiryBannerMessage));
                }
            }
        }

        private bool _keepConflictBackupsOnEmptyTrash = true;
        public bool KeepConflictBackupsOnEmptyTrash
        {
            get => _keepConflictBackupsOnEmptyTrash;
            set
            {
                if (SetProperty(ref _keepConflictBackupsOnEmptyTrash, value))
                {
                    SettingsService.Instance.KeepConflictBackupsOnEmptyTrash = value;
                }
            }
        }

        public string LastUpdateCheckDisplay
        {
            get
            {
                var utc = SettingsService.Instance.LastUpdateCheckTimeUtc;
                if (!utc.HasValue) return "아직 확인 기록 없음";
                return utc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            }
        }

        private bool _isUpdateCheckRunning;
        private bool _didShowUpdateDialogLastCheck;
        public bool IsUpdateCheckRunning
        {
            get => _isUpdateCheckRunning;
            private set
            {
                if (SetProperty(ref _isUpdateCheckRunning, value))
                {
                    DispatchSafe(() => (CheckUpdatesCommand as RelayCommand)?.RaiseCanExecuteChanged());
                }
            }
        }

        private AppUpdateInfo? _stagedUpdateInfo;
        public AppUpdateInfo? StagedUpdateInfo
        {
            get => _stagedUpdateInfo;
            private set
            {
                if (SetProperty(ref _stagedUpdateInfo, value))
                {
                    OnPropertyChanged(nameof(HasStagedUpdateReady));
                    OnPropertyChanged(nameof(HasStagedUpdate));
                    OnPropertyChanged(nameof(StagedUpdateBannerText));
                    (RestartToApplyUpdateCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        private string? _stagedUpdateFilePath;
        public string? StagedUpdateFilePath
        {
            get => _stagedUpdateFilePath;
            private set
            {
                if (SetProperty(ref _stagedUpdateFilePath, value))
                {
                    OnPropertyChanged(nameof(HasStagedUpdateReady));
                    OnPropertyChanged(nameof(HasStagedUpdate));
                    OnPropertyChanged(nameof(StagedUpdateBannerText));
                    (RestartToApplyUpdateCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        private bool _stagedUpdateShaVerified;
        public bool StagedUpdateShaVerified
        {
            get => _stagedUpdateShaVerified;
            private set
            {
                if (SetProperty(ref _stagedUpdateShaVerified, value))
                {
                    OnPropertyChanged(nameof(StagedUpdateBannerText));
                }
            }
        }

        private bool _isStagedUpdateBannerDismissed;
        public bool HasStagedUpdateReady => _stagedUpdateInfo != null && !string.IsNullOrWhiteSpace(_stagedUpdateFilePath) && File.Exists(_stagedUpdateFilePath);
        public bool HasStagedUpdate => HasStagedUpdateReady && !_isStagedUpdateBannerDismissed;

        public string StagedUpdateBannerText
        {
            get
            {
                if (_stagedUpdateInfo == null) return string.Empty;
                string badge = _stagedUpdateShaVerified ? " (SHA-256 검증 완료)" : string.Empty;
                return $"새 버전 v{_stagedUpdateInfo.LatestVersion} 다운로드 완료{badge} — 재시작하면 자동 설치됩니다.";
            }
        }

        public ObservableCollection<DriveItem> AllDrives
        {
            get => _allDrives;
            set
            {
                if (SetProperty(ref _allDrives, value))
                {
                    OnPropertyChanged(nameof(DisplayedStatusDrives));
                }
            }
        }

        public ICommand ShowStartupWorkflowCommand { get; }
        public ICommand CloseToastCommand { get; }
        public ICommand ToggleSoundCommand { get; }
        public ICommand TestSoundCommand { get; }
        public ICommand StartGuidedWorkflowCommand { get; }
        public ICommand NextGuidedStepCommand { get; }
        public ICommand PrevGuidedStepCommand { get; }
        public ICommand EndGuidedWorkflowCommand { get; }
        public ICommand GuidedExecuteCopyCommand { get; }

        public ICommand ToggleCertificateDetailSidebarCommand { get; }
        public ICommand CloseCertificateDetailSidebarCommand { get; }
        public ICommand CopySelectedCertDetailsCommand { get; }
        public ICommand OpenSelectedCertDirectoryCommand { get; }

        public event Action<IList<CertificateItem>>? RequestOpenTargetDrivePicker;

        private bool _isCertificateDetailSidebarVisible = false;
        public bool IsCertificateDetailSidebarVisible
        {
            get => _isCertificateDetailSidebarVisible;
            set => SetProperty(ref _isCertificateDetailSidebarVisible, value);
        }

        public bool IsToastVisible
        {
            get => _isToastVisible;
            set => SetProperty(ref _isToastVisible, value);
        }

        public string ToastMessage
        {
            get => _toastMessage;
            set => SetProperty(ref _toastMessage, value);
        }

        public bool ToastHasIntegrityBadge
        {
            get => _toastHasIntegrityBadge;
            set => SetProperty(ref _toastHasIntegrityBadge, value);
        }

        public bool IsGuidedWorkflowActive
        {
            get => _isGuidedWorkflowActive;
            set => SetProperty(ref _isGuidedWorkflowActive, value);
        }

        public string GuidedWorkflowType
        {
            get => _guidedWorkflowType;
            set => SetProperty(ref _guidedWorkflowType, value);
        }

        public int GuidedWorkflowStep
        {
            get => _guidedWorkflowStep;
            set => SetProperty(ref _guidedWorkflowStep, value);
        }

        public string GuidedWorkflowTitle
        {
            get => _guidedWorkflowTitle;
            set => SetProperty(ref _guidedWorkflowTitle, value);
        }

        public string GuidedWorkflowStepTitle
        {
            get => _guidedWorkflowStepTitle;
            set => SetProperty(ref _guidedWorkflowStepTitle, value);
        }

        public string GuidedWorkflowStepDescription
        {
            get => _guidedWorkflowStepDescription;
            set => SetProperty(ref _guidedWorkflowStepDescription, value);
        }

        public string ToastFilePath
        {
            get => _toastFilePath;
            set => SetProperty(ref _toastFilePath, value);
        }

        public string ToastFileSize
        {
            get => _toastFileSize;
            set => SetProperty(ref _toastFileSize, value);
        }

        public void ShowToast(string message, bool hasIntegrityBadge = false, string filePath = "", string fileSize = "")
        {
            var prevCts = _toastCts;
            prevCts?.Cancel();
            prevCts?.Dispose();
            _toastCts = new System.Threading.CancellationTokenSource();
            var token = _toastCts.Token;

            ToastMessage = message;
            ToastHasIntegrityBadge = hasIntegrityBadge;
            ToastFilePath = filePath;
            ToastFileSize = fileSize;
            IsToastVisible = true;

            Task.Delay(7000, token).ContinueWith(t =>
            {
                if (!t.IsCanceled)
                {
                    DispatchSafe(() => IsToastVisible = false);
                }
            }, TaskScheduler.Default);
        }

        public void ShowStartupWorkflowDialog()
        {
            DispatchSafe(() =>
            {
                try
                {
                    var dialog = new Views.StartupWorkflowDialog
                    {
                        Owner = Application.Current?.MainWindow
                    };
                    bool? showResult = dialog.ShowDialog();
                    if (!dialog.AlwaysShowOnStartup)
                    {
                        DontShowStartupWorkflowAgain = true;
                    }

                    if (showResult == true)
                    {
                        if (dialog.SelectedResult == Views.StartupWorkflowResult.PcToUsb)
                        {
                            _ = StartGuidedWorkflowAsync("pc_to_usb");
                        }
                        else if (dialog.SelectedResult == Views.StartupWorkflowResult.UsbToPc)
                        {
                            _ = StartGuidedWorkflowAsync("usb_to_pc");
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[StartupWorkflowDialog Error] {ex.Message}");
                }
            });
        }

        public void StartGuidedWorkflow(string? type)
        {
            _ = StartGuidedWorkflowAsync(type);
        }

        public async Task StartGuidedWorkflowAsync(string? type)
        {
            try
            {
                GuidedWorkflowType = type ?? "pc_to_usb";
                IsGuidedWorkflowActive = true;
                GuidedWorkflowStep = 1;

                if (GuidedWorkflowType == "pc_to_usb")
                {
                    GuidedWorkflowTitle = "🚀 시작가이드: PC ➔ USB 백업";
                    GuidedWorkflowStepTitle = "1단계: 복사할 PC 유효 인증서 선택 및 대상 USB 지정";
                    GuidedWorkflowStepDescription = "컴퓨터에 보관된 유효한 공인인증서만 필터링하여 USB 메모리로 안전하게 복사/백업합니다.";

                    await DispatchSafeAsync(() =>
                    {
                        SelectedFilter = "ALL";
                        SearchKeyword = string.Empty;
                        ApplyFilter();
                    });

                    var sysDrivePrefix = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:").TrimEnd('\\').ToUpperInvariant();
                    bool IsLocalPcCert(CertificateItem c) =>
                        !c.IsRemovableMedia ||
                        string.Equals(c.DriveLetter?.TrimEnd('\\'), sysDrivePrefix, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(c.DirectoryPath) && c.DirectoryPath.StartsWith(sysDrivePrefix, StringComparison.OrdinalIgnoreCase));

                    var pcCerts = _allCertificates
                        .Where(c => IsLocalPcCert(c) && c.Status != ExpiryStatus.Expired)
                        .ToList();

                    // _allCertificates가 아직 비어 있거나 스캔 대기 중인 경우 백그라운드 스레드에서 표준 PC 경로 즉시 고속 스캔
                    if (!pcCerts.Any())
                    {
                        try
                        {
                            var fastList = await Task.Run(() => _scannerService.ScanCertificates(CertLocationScanner.GetLocalProfileFastRoots()));
                            pcCerts = fastList
                                .Where(c => IsLocalPcCert(c) && c.Status != ExpiryStatus.Expired)
                                .ToList();

                            await DispatchSafeAsync(() =>
                            {
                                foreach (var item in fastList)
                                {
                                    if (!_allCertificates.Any(x => x.DerFilePath.Equals(item.DerFilePath, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        AttachCertEvent(item);
                                        _allCertificates.Add(item);
                                    }
                                }
                                ApplyFilter();
                            });
                        }
                        catch { }
                    }

                    await RefreshDrivesAsync();

                    await DispatchSafeAsync(() =>
                    {
                        var targets = pcCerts.Any() ? pcCerts : FilteredCertificates.Where(c => c.Status != ExpiryStatus.Expired).ToList();
                        var dlg = new Views.PcToUsbTransferDialog(this, targets, AvailableTargetDrives)
                        {
                            Owner = Application.Current?.MainWindow
                        };
                        dlg.ShowDialog();

                        // PcToUsbTransferDialog 내부에서 전체 선택(IsSelected=true) 및 IndexNumber 변경이
                        // 메인 보관함 목록에 남아 후속 '선택 복사' 시 전체가 복사되는 현상 방지
                        foreach (var c in _allCertificates)
                        {
                            c.IsSelected = false;
                        }
                        RestoreFilteredIndices();
                        OnPropertyChanged(nameof(SelectedCertificatesCount));
                        (BackupSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
                        (DeleteSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();

                        _ = RefreshDrivesAsync();
                        _ = RefreshCertificatesAsync();
                    });
                    IsGuidedWorkflowActive = false;
                }
                else
                {
                    GuidedWorkflowTitle = "🚀 시작가이드: USB ➔ PC 가져오기";
                    GuidedWorkflowStepTitle = "1단계: 가져올 USB 드라이브 및 인증서 선택";
                    GuidedWorkflowStepDescription = "USB 이동식 메모리의 인증서를 확인하고 가져오기를 진행합니다.";

                    await DispatchSafeAsync(() =>
                    {
                        var dlg = new Views.UsbTransferDialog
                        {
                            Owner = Application.Current?.MainWindow
                        };
                        dlg.ShowDialog();
                        _ = RefreshDrivesAsync();
                        _ = RefreshCertificatesAsync();
                    });
                    IsGuidedWorkflowActive = false;
                }
            }
            catch (Exception ex)
            {
                IsGuidedWorkflowActive = false;
                System.Diagnostics.Debug.WriteLine($"[StartGuidedWorkflowAsync Error] {ex.Message}");
            }
        }

        public void NextGuidedStep()
        {
            if (!IsGuidedWorkflowActive) return;

            if (GuidedWorkflowStep == 1)
            {
                var selected = FilteredCertificates.Where(x => x != null && x.IsSelected).ToList();
                if (!selected.Any())
                {
                    UserFriendlyMessageHelper.ShowWarning(
                        FilteredCertificates.Any()
                            ? "복사할 인증서 행을 클릭하거나 체크박스를 1개 이상 선택해 주세요."
                            : "현재 표시된 목록에 복사할 인증서가 없습니다.",
                        "인증서 선택 필요");
                    return;
                }

                GuidedWorkflowStep = 2;
                GuidedWorkflowStepTitle = "2단계: 저장할 USB 선택";
                GuidedWorkflowStepDescription = $"선택한 인증서 {selected.Count}건을 저장할 USB 드라이브를 고른 뒤 [복사 시작]을 누르세요.";

                // Step 2로 진입 시 즉시 복사 창 실행!
                ExecuteGuidedCopy();
            }
            else if (GuidedWorkflowStep == 2)
            {
                ExecuteGuidedCopy();
            }
            else
            {
                EndGuidedWorkflow();
            }
        }

        public void ExecuteGuidedCopy()
        {
            var selected = FilteredCertificates.Where(x => x != null && x.IsSelected).ToList();

            if (!selected.Any())
            {
                UserFriendlyMessageHelper.ShowWarning(
                    "복사할 인증서가 선택되지 않았습니다. 목록에서 복사할 인증서 행을 클릭하거나 체크박스를 먼저 선택해 주세요.",
                    "선택 오류 안내");
                return;
            }

            RequestOpenTargetDrivePicker?.Invoke(selected);
        }

        public void ToggleSound()
        {
            IsSoundEnabled = !IsSoundEnabled;
            if (IsSoundEnabled && SoundVolume == 0)
            {
                SoundVolume = 40;
            }
            if (IsSoundEnabled)
            {
                PlayTestSound();
            }
        }

        public void PlayTestSound()
        {
            PlayTestSound("complete");
        }

        public void PlayTestSound(string phase)
        {
            try
            {
                switch (phase?.ToLowerInvariant())
                {
                    case "error":
                        SoundService.PlayErrorSound();
                        break;
                    case "complete":
                    default:
                        SoundService.PlayCompletionSound();
                        break;
                }
            }
            catch { }
        }

        public void PlayCompletionSound()
        {
            SoundService.PlayCompletionSound();
        }

        public void PlayErrorSound()
        {
            SoundService.PlayErrorSound();
        }

        public void CopySelectedCertDetails()
        {
            var cert = SelectedCertificate;
            if (cert == null) return;

            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("=== K-인증서 매니저 인증서 상세 정보 ===");
                sb.AppendLine($"인증서 명칭 (CN): {cert.CommonName}");
                sb.AppendLine($"구분 / 체계: {cert.CategoryBadgeText}");
                sb.AppendLine($"저장 위치: {cert.StorageLocationBadge} ({cert.StorageMediumName})");
                sb.AppendLine($"발급기관: {cert.IssuerName}");
                sb.AppendLine($"유효기간: {cert.NotBefore:yyyy-MM-dd HH:mm:ss} ~ {cert.NotAfter:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"상태: {cert.StatusDisplayText}");
                sb.AppendLine($"일련번호: {cert.SerialNumber}");
                sb.AppendLine($"공개키/서명 규격: {cert.PublicKeySpecText}");
                sb.AppendLine($"2027.02 보안강도: {cert.CryptoPostureLabel}");
                sb.AppendLine($"정책 OID: {cert.PolicyOid} ({cert.PolicyUsage})");
                sb.AppendLine($"소유자 DN: {cert.SubjectDn}");
                sb.AppendLine($"발급자 DN: {cert.IssuerName}");
                sb.AppendLine($"개인키 보유: {(cert.HasPrivateKey ? "보유 (정상)" : "개인키 없음")}");
                sb.AppendLine($"저장 디렉터리 경로: {cert.DirectoryPath}");
                if (!string.IsNullOrEmpty(cert.DerFilePath))
                {
                    sb.AppendLine($"인증서 파일 (DER): {cert.DerFilePath} ({cert.DerFileSize} bytes)");
                }
                if (!string.IsNullOrEmpty(cert.KeyFilePath))
                {
                    sb.AppendLine($"개인키 파일 (KEY): {cert.KeyFilePath} ({cert.KeyFileSize} bytes)");
                }

                Clipboard.SetText(sb.ToString());
                ShowToast("📋 인증서 상세 전체 정보가 클립보드에 복사되었습니다.");
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowWarning($"클립보드 복사 중 알림: {ex.Message}", "복사 안내");
            }
        }

        public void OpenSelectedCertDirectory()
        {
            var cert = SelectedCertificate;
            if (cert == null) return;

            try
            {
                // 다중 단계로 실제 존재하는 대상 인증서 디렉터리 경로 정밀 판별
                string targetFolder = string.Empty;

                if (!string.IsNullOrWhiteSpace(cert.DirectoryPath))
                {
                    string cleaned = cert.DirectoryPath.Trim().TrimEnd('\\', '/');
                    if (Directory.Exists(cleaned))
                    {
                        targetFolder = Path.GetFullPath(cleaned);
                    }
                }

                if (string.IsNullOrEmpty(targetFolder) && !string.IsNullOrWhiteSpace(cert.DerFilePath))
                {
                    string cleanedDer = cert.DerFilePath.Trim();
                    if (File.Exists(cleanedDer))
                    {
                        targetFolder = Path.GetDirectoryName(Path.GetFullPath(cleanedDer)) ?? string.Empty;
                    }
                }

                if (string.IsNullOrEmpty(targetFolder) && !string.IsNullOrWhiteSpace(cert.KeyFilePath))
                {
                    string cleanedKey = cert.KeyFilePath.Trim();
                    if (File.Exists(cleanedKey))
                    {
                        targetFolder = Path.GetDirectoryName(Path.GetFullPath(cleanedKey)) ?? string.Empty;
                    }
                }

                if (!string.IsNullOrEmpty(targetFolder) && Directory.Exists(targetFolder))
                {
                    string derFile = !string.IsNullOrWhiteSpace(cert.DerFilePath) && File.Exists(cert.DerFilePath)
                        ? Path.GetFullPath(cert.DerFilePath)
                        : Path.Combine(targetFolder, "signCert.der");

                    try
                    {
                        if (File.Exists(derFile))
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = "explorer.exe",
                                Arguments = $"/select,\"{derFile}\"",
                                UseShellExecute = true
                            });
                        }
                        else
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = targetFolder,
                                UseShellExecute = true
                            });
                        }
                    }
                    catch
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = targetFolder,
                            UseShellExecute = true
                        });
                    }

                    ActivityLogService.Instance.Log(LogCategory.SECURITY, LogLevel.INFO, "파일 탐색기 실행", $"경로: {targetFolder}", targetFolder);
                }
                else
                {
                    string displayPath = !string.IsNullOrWhiteSpace(cert.DirectoryPath) ? cert.DirectoryPath : cert.DerFilePath;
                    UserFriendlyMessageHelper.ShowWarning(
                        $"인증서 폴더가 존재하지 않거나 현재 연결 해제된 드라이브입니다:\n\n{displayPath}",
                        "폴더 열기 불가");
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowWarning($"탐색기 실행 중 알림: {ex.Message}", "폴더 열기 안내");
            }
        }

        public void PrevGuidedStep()
        {
            if (GuidedWorkflowStep > 1)
            {
                GuidedWorkflowStep--;
                if (GuidedWorkflowStep == 1)
                {
                    GuidedWorkflowStepTitle = "1단계: 복사할 인증서 선택";
                    GuidedWorkflowStepDescription = "목록에서 USB로 복사할 인증서를 선택(체크)해 주세요.";
                }
                else if (GuidedWorkflowStep == 2)
                {
                    GuidedWorkflowStepTitle = "2단계: 저장할 USB 선택";
                    GuidedWorkflowStepDescription = "선택한 인증서를 저장할 USB 드라이브를 고른 뒤 [복사 시작]을 누르세요.";
                }
            }
        }

        public void EndGuidedWorkflow()
        {
            IsGuidedWorkflowActive = false;
        }

        public string CurrentTheme
        {
            get => _currentTheme;
            set
            {
                if (SetProperty(ref _currentTheme, value))
                {
                    SettingsService.Instance.Theme = value;
                    ApplyTheme(value);
                    OnPropertyChanged(nameof(IsThemeDark));
                    OnPropertyChanged(nameof(IsThemeGray));
                    OnPropertyChanged(nameof(IsThemeWhite));
                    OnPropertyChanged(nameof(IsThemeBeige));
                    OnPropertyChanged(nameof(IsPastelWhite));
                    OnPropertyChanged(nameof(IsPastelGray));
                    OnPropertyChanged(nameof(IsPastelBlack));
                }
            }
        }

        public bool IsThemeDark
        {
            get => CurrentTheme == "dark" || CurrentTheme == "pastel-black";
            set { if (value) CurrentTheme = "dark"; }
        }

        public bool IsThemeGray
        {
            get => CurrentTheme == "gray" || CurrentTheme == "pastel-gray";
            set { if (value) CurrentTheme = "gray"; }
        }

        public bool IsThemeWhite
        {
            get => CurrentTheme == "white" || CurrentTheme == "pastel-white";
            set { if (value) CurrentTheme = "white"; }
        }

        public bool IsThemeBeige
        {
            get => CurrentTheme == "beige" || CurrentTheme == "pastel-beige";
            set { if (value) CurrentTheme = "beige"; }
        }

        public string AppVersion => $"v{KCertManager.Wpf.Services.UpdateCheckerService.GetCurrentVersion()}";
        public string RuntimeInfo => $".NET {Environment.Version.Major}.{Environment.Version.Minor} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})";
        public string CompileInfo => $"v{KCertManager.Wpf.Services.UpdateCheckerService.GetCurrentVersion()} (.NET {Environment.Version.Major}.{Environment.Version.Minor})";

        public bool IsPastelWhite
        {
            get => IsThemeWhite;
            set => IsThemeWhite = value;
        }

        public bool IsPastelGray
        {
            get => IsThemeGray;
            set => IsThemeGray = value;
        }

        public bool IsPastelBlack
        {
            get => IsThemeDark;
            set => IsThemeDark = value;
        }

        public static bool IsDarkThemeActive { get; private set; } = true;

        public static void ApplyTheme(string themeName)
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;

                var normalizedTheme = (themeName ?? "dark").Trim().ToLowerInvariant();
                IsDarkThemeActive = normalizedTheme == "dark" || normalizedTheme == "pastel-black";
                var res = app.Resources;
                System.Windows.Media.Color bgDark, bgCard, bgCardHover, textPrimary, textSecondary, borderColor, accentText, mutedText;
                System.Windows.Media.Color accentBlue, accentBlueHover, accentGreen, accentAmber, accentRose;
                System.Windows.Media.Color selectedRowBg, selectedRowText, inactiveSelectedRowBg, inactiveSelectedRowText;
                System.Windows.Media.Color copiedRowBg, copiedRowText;
                System.Windows.Media.Color scrollBarTrack, scrollBarThumb, scrollBarThumbHover;
                System.Windows.Media.Color toolTipBg, toolTipText, toolTipBorder;
                System.Windows.Media.Color surfaceInset, badgeNeutralBg, badgeNeutralText;
                System.Windows.Media.Color infoSurface, infoBorder, infoText;
                System.Windows.Media.Color successSurface, successBorder, successText;
                System.Windows.Media.Color warningSurface, warningBorder, warningText;
                System.Windows.Media.Color dangerSurface, dangerBorder, dangerText;
                System.Windows.Media.Color highlightSurface, highlightBorder, highlightText;

                if (normalizedTheme == "dark" || normalizedTheme == "pastel-black")
                {
                    bgDark = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#0F1219");
                    bgCard = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1A1F2C");
                    bgCardHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#262E3F");
                    textPrimary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F8FAFC");
                    textSecondary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CBD5E1");
                    borderColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2D3546");
                    accentText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#60A5FA");
                    mutedText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#94A3B8");

                    accentBlue = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2563EB");
                    accentBlueHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1D4ED8");
                    accentGreen = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#10B981");
                    accentAmber = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FBBF24");
                    accentRose = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F43F5E");

                    selectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E3A8A");
                    selectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFFFFF");
                    inactiveSelectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#172554");
                    inactiveSelectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E2E8F0");
                    copiedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#065F46");
                    copiedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E6FFFA");

                    scrollBarTrack = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#161B26");
                    scrollBarThumb = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#475569");
                    scrollBarThumbHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#64748B");

                    toolTipBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E293B");
                    toolTipText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F8FAFC");
                    toolTipBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#3B82F6");

                    surfaceInset = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#121620");
                    infoSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#0E2240");
                    infoBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2563EB");
                    infoText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#93C5FD");
                    successSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#072E24");
                    successBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#059669");
                    successText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#6EE7B7");
                    warningSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#332006");
                    warningBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D97706");
                    warningText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FCD34D");
                    dangerSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#36121C");
                    dangerBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E11D48");
                    dangerText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FDA4AF");
                    highlightSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#24193D");
                    highlightBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#7C3AED");
                    highlightText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#C4B5FD");
                    badgeNeutralBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#262E3F");
                    badgeNeutralText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CBD5E1");
                }
                else if (normalizedTheme == "gray" || normalizedTheme == "pastel-gray")
                {
                    // Misty Mineral Slate: zero pure-white glare with deep ink slate text (~11.2:1)
                    bgDark = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CCD4DF");
                    bgCard = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DFE5EC");
                    bgCardHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D3DCE6");
                    textPrimary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#19222D");
                    textSecondary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2C3847");
                    borderColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#9CA9B9");
                    accentText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1A4673");
                    mutedText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#495667");

                    accentBlue = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#245687");
                    accentBlueHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1B446D");
                    accentGreen = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#16654B");
                    accentAmber = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#8A530B");
                    accentRose = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#B92B47");

                    selectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CBDCEE");
                    selectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#122030");
                    inactiveSelectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D4DFEC");
                    inactiveSelectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#19222D");
                    copiedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CCE2D8");
                    copiedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#133829");

                    scrollBarTrack = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CCD4DF");
                    scrollBarThumb = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#8A97A8");
                    scrollBarThumbHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#586678");

                    toolTipBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E293B");
                    toolTipText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#EEF2F6");
                    toolTipBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#495667");

                    surfaceInset = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D3DCE6");
                    infoSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D4E2F0");
                    infoBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2C5F8F");
                    infoText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#163F6B");
                    successSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CDE3D9");
                    successBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1B6B4F");
                    successText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#12503A");
                    warningSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#EBE0C6");
                    warningBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#A86914");
                    warningText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#734206");
                    dangerSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#EED4DA");
                    dangerBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#B92B47");
                    dangerText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#8F1F36");
                    highlightSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DDD6EC");
                    highlightBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#5E4396");
                    highlightText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#3D286B");
                    badgeNeutralBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#C7D1DE");
                    badgeNeutralText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1F2A37");
                }
                else if (normalizedTheme == "beige" || normalizedTheme == "pastel-beige")
                {
                    // Warm Oat Paper: low blue-light glare-free matte paper with espresso charcoal text (~11.6:1)
                    bgDark = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E6DFD1");
                    bgCard = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F1ECE1");
                    bgCardHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DDD5C5");
                    textPrimary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#24201B");
                    textSecondary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#3E3830");
                    borderColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#C4BAA7");
                    accentText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E4971");
                    mutedText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#595146");

                    accentBlue = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2C5A85");
                    accentBlueHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#21476B");
                    accentGreen = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E6B4F");
                    accentAmber = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#8A520A");
                    accentRose = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#B4324B");

                    selectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D6E2ED");
                    selectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#182430");
                    inactiveSelectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DCE4EC");
                    inactiveSelectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#24201B");
                    copiedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D5E6DA");
                    copiedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#193A27");

                    scrollBarTrack = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E6DFD1");
                    scrollBarThumb = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#A99F8D");
                    scrollBarThumbHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#746B5C");

                    toolTipBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2C2620");
                    toolTipText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F5F1E8");
                    toolTipBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#B88228");

                    surfaceInset = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E4DDD0");
                    infoSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DEE6EE");
                    infoBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#35608A");
                    infoText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1A426B");
                    successSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DAE8DE");
                    successBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#266D4F");
                    successText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#18543C");
                    warningSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#EFE3C8");
                    warningBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#AA6B14");
                    warningText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#754308");
                    dangerSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F1DAD9");
                    dangerBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#B4324B");
                    dangerText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#8F2337");
                    highlightSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E6DDEC");
                    highlightBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#6A4B9C");
                    highlightText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#442D6B");
                    badgeNeutralBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DDD5C5");
                    badgeNeutralText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2C2620");
                }
                else // white (pastel-white, classic)
                {
                    bgDark = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F8FAFC");
                    bgCard = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFFFFF");
                    bgCardHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F1F5F9");
                    textPrimary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#0F172A");
                    textSecondary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E293B");
                    borderColor = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#CBD5E1");
                    accentText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1D4ED8");
                    mutedText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#475569");

                    accentBlue = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2563EB");
                    accentBlueHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1D4ED8");
                    accentGreen = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#059669");
                    accentAmber = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#B45309");
                    accentRose = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E11D48");

                    selectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#DBEAFE");
                    selectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#0F172A");
                    inactiveSelectedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E2E8F0");
                    inactiveSelectedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#0F172A");
                    copiedRowBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D1FAE5");
                    copiedRowText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#065F46");

                    scrollBarTrack = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F1F5F9");
                    scrollBarThumb = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#94A3B8");
                    scrollBarThumbHover = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#475569");

                    toolTipBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#0F172A");
                    toolTipText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFFFFF");
                    toolTipBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2563EB");

                    surfaceInset = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F1F5F9");
                    infoSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#EFF6FF");
                    infoBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#3B82F6");
                    infoText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E40AF");
                    successSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#ECFDF5");
                    successBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#10B981");
                    successText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#065F46");
                    warningSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFFBEB");
                    warningBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D97706");
                    warningText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#92400E");
                    dangerSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#FFF1F2");
                    dangerBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E11D48");
                    dangerText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#9F1239");
                    highlightSurface = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F5F3FF");
                    highlightBorder = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#7C3AED");
                    highlightText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#5B21B6");
                    badgeNeutralBg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E2E8F0");
                    badgeNeutralText = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#1E293B");
                }

                res["BgDark"] = bgDark;
                res["BgCard"] = bgCard;
                res["BgCardHover"] = bgCardHover;
                res["TextPrimary"] = textPrimary;
                res["TextSecondary"] = textSecondary;
                res["BorderColor"] = borderColor;
                res["AccentBlue"] = accentBlue;
                res["AccentBlueHover"] = accentBlueHover;
                res["AccentGreen"] = accentGreen;
                res["AccentAmber"] = accentAmber;
                res["AccentRose"] = accentRose;
                res["SelectedRowBg"] = selectedRowBg;
                res["SelectedRowText"] = selectedRowText;
                res["InactiveSelectedRowBg"] = inactiveSelectedRowBg;
                res["InactiveSelectedRowText"] = inactiveSelectedRowText;
                res["CopiedRowBg"] = copiedRowBg;
                res["CopiedRowText"] = copiedRowText;
                res["ScrollBarTrack"] = scrollBarTrack;
                res["ScrollBarThumb"] = scrollBarThumb;
                res["ScrollBarThumbHover"] = scrollBarThumbHover;
                res["ToolTipBg"] = toolTipBg;
                res["ToolTipText"] = toolTipText;
                res["ToolTipBorder"] = toolTipBorder;

                res["SurfaceInset"] = surfaceInset;
                res["InfoSurface"] = infoSurface;
                res["InfoBorder"] = infoBorder;
                res["InfoText"] = infoText;
                res["SuccessSurface"] = successSurface;
                res["SuccessBorder"] = successBorder;
                res["SuccessText"] = successText;
                res["WarningSurface"] = warningSurface;
                res["WarningBorder"] = warningBorder;
                res["WarningText"] = warningText;
                res["DangerSurface"] = dangerSurface;
                res["DangerBorder"] = dangerBorder;
                res["DangerText"] = dangerText;
                res["HighlightSurface"] = highlightSurface;
                res["HighlightBorder"] = highlightBorder;
                res["HighlightText"] = highlightText;
                res["BadgeNeutralBg"] = badgeNeutralBg;
                res["BadgeNeutralText"] = badgeNeutralText;

                res["BgDarkBrush"] = new System.Windows.Media.SolidColorBrush(bgDark);
                res["BgCardBrush"] = new System.Windows.Media.SolidColorBrush(bgCard);
                res["BgCardHoverBrush"] = new System.Windows.Media.SolidColorBrush(bgCardHover);
                res["TextPrimaryBrush"] = new System.Windows.Media.SolidColorBrush(textPrimary);
                res["TextSecondaryBrush"] = new System.Windows.Media.SolidColorBrush(textSecondary);
                res["BorderBrush"] = new System.Windows.Media.SolidColorBrush(borderColor);
                res["AccentTextBrush"] = new System.Windows.Media.SolidColorBrush(accentText);
                res["MutedTextBrush"] = new System.Windows.Media.SolidColorBrush(mutedText);
                res["AccentBlueBrush"] = new System.Windows.Media.SolidColorBrush(accentBlue);
                res["AccentBlueHoverBrush"] = new System.Windows.Media.SolidColorBrush(accentBlueHover);
                res["AccentGreenBrush"] = new System.Windows.Media.SolidColorBrush(accentGreen);
                res["AccentAmberBrush"] = new System.Windows.Media.SolidColorBrush(accentAmber);
                res["AccentRoseBrush"] = new System.Windows.Media.SolidColorBrush(accentRose);
                res["SelectedRowBgBrush"] = new System.Windows.Media.SolidColorBrush(selectedRowBg);
                res["SelectedRowTextBrush"] = new System.Windows.Media.SolidColorBrush(selectedRowText);
                res["InactiveSelectedRowBgBrush"] = new System.Windows.Media.SolidColorBrush(inactiveSelectedRowBg);
                res["InactiveSelectedRowTextBrush"] = new System.Windows.Media.SolidColorBrush(inactiveSelectedRowText);
                res["CopiedRowBgBrush"] = new System.Windows.Media.SolidColorBrush(copiedRowBg);
                res["CopiedRowTextBrush"] = new System.Windows.Media.SolidColorBrush(copiedRowText);
                res["ScrollBarTrackBrush"] = new System.Windows.Media.SolidColorBrush(scrollBarTrack);
                res["ScrollBarThumbBrush"] = new System.Windows.Media.SolidColorBrush(scrollBarThumb);
                res["ScrollBarThumbHoverBrush"] = new System.Windows.Media.SolidColorBrush(scrollBarThumbHover);
                res["ToolTipBgBrush"] = new System.Windows.Media.SolidColorBrush(toolTipBg);
                res["ToolTipTextBrush"] = new System.Windows.Media.SolidColorBrush(toolTipText);
                res["ToolTipBorderBrush"] = new System.Windows.Media.SolidColorBrush(toolTipBorder);

                res["SurfaceInsetBrush"] = new System.Windows.Media.SolidColorBrush(surfaceInset);
                res["InfoSurfaceBrush"] = new System.Windows.Media.SolidColorBrush(infoSurface);
                res["InfoBorderBrush"] = new System.Windows.Media.SolidColorBrush(infoBorder);
                res["InfoTextBrush"] = new System.Windows.Media.SolidColorBrush(infoText);
                res["SuccessSurfaceBrush"] = new System.Windows.Media.SolidColorBrush(successSurface);
                res["SuccessBorderBrush"] = new System.Windows.Media.SolidColorBrush(successBorder);
                res["SuccessTextBrush"] = new System.Windows.Media.SolidColorBrush(successText);
                res["WarningSurfaceBrush"] = new System.Windows.Media.SolidColorBrush(warningSurface);
                res["WarningBorderBrush"] = new System.Windows.Media.SolidColorBrush(warningBorder);
                res["WarningTextBrush"] = new System.Windows.Media.SolidColorBrush(warningText);
                res["DangerSurfaceBrush"] = new System.Windows.Media.SolidColorBrush(dangerSurface);
                res["DangerBorderBrush"] = new System.Windows.Media.SolidColorBrush(dangerBorder);
                res["DangerTextBrush"] = new System.Windows.Media.SolidColorBrush(dangerText);
                res["HighlightSurfaceBrush"] = new System.Windows.Media.SolidColorBrush(highlightSurface);
                res["HighlightBorderBrush"] = new System.Windows.Media.SolidColorBrush(highlightBorder);
                res["HighlightTextBrush"] = new System.Windows.Media.SolidColorBrush(highlightText);
                res["BadgeNeutralBgBrush"] = new System.Windows.Media.SolidColorBrush(badgeNeutralBg);
                res["BadgeNeutralTextBrush"] = new System.Windows.Media.SolidColorBrush(badgeNeutralText);

                res[SystemColors.HighlightBrushKey] = new System.Windows.Media.SolidColorBrush(selectedRowBg);
                res[SystemColors.HighlightTextBrushKey] = new System.Windows.Media.SolidColorBrush(selectedRowText);
                res[SystemColors.InactiveSelectionHighlightBrushKey] = new System.Windows.Media.SolidColorBrush(inactiveSelectedRowBg);
                res[SystemColors.InactiveSelectionHighlightTextBrushKey] = new System.Windows.Media.SolidColorBrush(inactiveSelectedRowText);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ApplyTheme Error] {ex.Message}");
            }
        }

        public CertificateBackupService BackupService => _backupService;

        public ObservableCollection<CertificateItem> AllCertificates => _allCertificates;

        public ObservableCollection<CertificateItem> FilteredCertificates
        {
            get => _filteredCertificates;
            set => SetProperty(ref _filteredCertificates, value);
        }

        public ObservableCollection<DriveItem> RemovableDrives
        {
            get => _removableDrives;
            set
            {
                if (SetProperty(ref _removableDrives, value))
                {
                    OnPropertyChanged(nameof(HasUsbDrives));
                    OnPropertyChanged(nameof(ConnectedUsbCount));
                    OnPropertyChanged(nameof(DisplayedStatusDrives));
                }
            }
        }

        public IEnumerable<DriveItem> DisplayedStatusDrives
        {
            get
            {
                if (ShowAllDrivesInStatus)
                {
                    return AllDrives ?? new ObservableCollection<DriveItem>();
                }
                return RemovableDrives ?? new ObservableCollection<DriveItem>();
            }
        }

        public ObservableCollection<DriveItem> AvailableTargetDrives
        {
            get => _availableTargetDrives;
            set => SetProperty(ref _availableTargetDrives, value);
        }

        public ObservableCollection<BackupHistoryItem> BackupHistory
        {
            get => _backupHistory;
            set => SetProperty(ref _backupHistory, value);
        }

        public ObservableCollection<TrashItem> TrashItems
        {
            get => _trashItems;
            set
            {
                if (SetProperty(ref _trashItems, value))
                {
                    OnPropertyChanged(nameof(TrashCount));
                }
            }
        }

        public List<string> CustomSearchPaths
        {
            get => _customSearchPaths;
            set => _customSearchPaths = value;
        }

        public CertificateItem? SelectedCertificate
        {
            get => _selectedCertificate;
            set
            {
                if (SetProperty(ref _selectedCertificate, value))
                {
                    (BackupSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (DeleteSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (MoveSelectedCertToStandardCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (DeleteSingleCertificateCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public DriveItem? SelectedTargetDrive
        {
            get => _selectedTargetDrive;
            set
            {
                if (SetProperty(ref _selectedTargetDrive, value))
                {
                    (BackupSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (BackupAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public string SelectedFilter
        {
            get => _selectedFilter;
            set
            {
                if (SetProperty(ref _selectedFilter, value))
                {
                    ApplyFilter();
                }
            }
        }

        public string SearchKeyword
        {
            get => _searchKeyword;
            set
            {
                if (SetProperty(ref _searchKeyword, value))
                {
                    ApplyFilter();
                }
            }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set => SetProperty(ref _isBusy, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public bool CanUndo
        {
            get => _canUndo;
            set
            {
                if (SetProperty(ref _canUndo, value))
                {
                    (UndoDeleteCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public bool HasUsbDrives => _removableDrives?.Count > 0;
        public int ConnectedUsbCount => _removableDrives?.Count ?? 0;
        public int TotalCount => _allCertificates?.Count ?? 0;
        public int GpkiCount => _allCertificates?.Count(x => x != null && x.Category == CertCategory.GPKI) ?? 0;
        public int EpkiCount => _allCertificates?.Count(x => x != null && x.Category == CertCategory.EPKI) ?? 0;
        public int NpkiCount => _allCertificates?.Count(x => x != null && x.Category == CertCategory.NPKI) ?? 0;
        public int Class1Count => _allCertificates?.Count(x => x != null && x.IsClass1Path) ?? 0;
        public int ExpiredCount => _allCertificates?.Count(x => x != null && x.Status == ExpiryStatus.Expired) ?? 0;
        public int ComputerCount => _allCertificates?.Count(x => x != null && !x.IsRemovableMedia) ?? 0;
        public int UsbCount => _allCertificates?.Count(x => x != null && x.IsRemovableMedia) ?? 0;
        public int CustomPathCount => _allCertificates?.Count(x => x != null && x.IsCustomPath) ?? 0;
        public int MaintenanceIssueCount => CustomPathCount + ExpiredCount;
        public bool HasMaintenanceIssues => MaintenanceIssueCount > 0;
        public int SelectedCertificatesCount => _filteredCertificates?.Count(x => x != null && x.IsSelected) ?? 0;
        public bool HasCheckedCertificates => SelectedCertificatesCount > 0;
        public int TrashCount => _trashItems?.Count ?? 0;
        public int LogCount => ActivityLogService.Instance?.Logs?.Count ?? 0;

        public bool HasExpiryAlert
        {
            get
            {
                if (_isExpiryBannerDismissed || _allCertificates == null) return false;
                return _allCertificates.Any(x => x != null && (x.Status == ExpiryStatus.Expired || x.Status == ExpiryStatus.ExpiringSoon));
            }
        }

        public bool IsExpiryCritical =>
            _allCertificates != null &&
            _allCertificates.Any(x => x != null && (x.Status == ExpiryStatus.Expired || x.RemainingDays <= 7));

        public string ExpiryBannerMessage
        {
            get
            {
                if (_allCertificates == null) return string.Empty;
                var critical = _allCertificates.Where(x => x != null && x.Status == ExpiryStatus.ExpiringSoon && x.RemainingDays <= 7).ToList();
                var warning = _allCertificates.Where(x => x != null && x.Status == ExpiryStatus.ExpiringSoon && x.RemainingDays > 7).ToList();
                var expired = _allCertificates.Where(x => x != null && x.Status == ExpiryStatus.Expired).ToList();

                var parts = new List<string>();
                if (critical.Count > 0) parts.Add($"7일 이내 긴급 {critical.Count}건");
                if (warning.Count > 0) parts.Add($"{ExpiryWarningDays}일 이내 임박 {warning.Count}건");
                if (expired.Count > 0) parts.Add($"만료 {expired.Count}건");

                if (parts.Count == 0) return string.Empty;

                var earliest = critical.Concat(warning).Concat(expired)
                    .OrderBy(x => x.RemainingDays)
                    .FirstOrDefault();

                string summary = "만료 · 갱신 알림: " + string.Join(" · ", parts);
                if (earliest != null)
                {
                    summary += $" — 가장 빠른 만료: {earliest.CommonName} ({earliest.NotAfter:yyyy-MM-dd})";
                }
                return summary;
            }
        }

        #endregion

        #region Commands

        public ICommand RefreshCommand { get; }
        public ICommand BackupSelectedCommand { get; }
        public ICommand BackupAllCommand { get; }
        public ICommand DeleteSelectedCommand { get; }
        public ICommand CleanExpiredCommand { get; }
        public ICommand UndoDeleteCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand QuickBackupToDriveCommand { get; }
        public ICommand EjectDriveCommand { get; }
        public ICommand DismissExpiryBannerCommand { get; }
        public ICommand CheckUpdatesCommand { get; }
        public ICommand RestartToApplyUpdateCommand { get; }
        public ICommand DismissStagedUpdateBannerCommand { get; }
        public ICommand MoveSelectedCertToStandardCommand { get; }
        public ICommand DeleteSingleCertificateCommand { get; }

        #endregion

        #region Methods

        public Task RefreshCertificatesAsync(IEnumerable<string>? customPaths = null)
            => RefreshCertificatesInternalAsync(customPaths, waitForDeepPass: false);

        public Task RefreshAllCertificatesCompleteAsync()
            => RefreshCertificatesInternalAsync(null, waitForDeepPass: true);

        private async Task RefreshCertificatesInternalAsync(IEnumerable<string>? customPaths, bool waitForDeepPass)
        {
            int scanGen = Interlocked.Increment(ref _scanGeneration);
            var newCts = new CancellationTokenSource();
            var prevCts = Interlocked.Exchange(ref _scanCts, newCts);
            try
            {
                prevCts?.Cancel();
                prevCts?.Dispose();
            }
            catch { }

            var ct = newCts.Token;

            try
            {
                await DispatchSafeAsync(() =>
                {
                    if (scanGen != _scanGeneration) return;
                    IsBusy = true;
                    StatusMessage = "인증서 찾는 중...";
                });

                if (customPaths != null)
                {
                    var normalizedDefaults = CertLocationScanner.GetStandardRoots()
                        .Where(p => !string.IsNullOrWhiteSpace(p))
                        .Select(p => SafeGetFullPath(p)?.TrimEnd('\\', '/') ?? p.Trim())
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    _customSearchPaths = customPaths
                        .Where(p => !string.IsNullOrWhiteSpace(p))
                        .Select(p => SafeGetFullPath(p)?.TrimEnd('\\', '/') ?? p.Trim())
                        .Where(p => !string.IsNullOrWhiteSpace(p) && !normalizedDefaults.Contains(p))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }

                // =========================================================================
                // [0단계 Local Fast-Pass]: 네트워크/외부 드라이브 대기 없이 PC 로컬 표준 경로(LocalLow, C:\) 0.05초 즉시 표시
                // =========================================================================
                var localList = await _scannerService.ScanLocalFastPassAsync(ct);
                if (scanGen != _scanGeneration || ct.IsCancellationRequested) return;

                AttachCertEvents(localList);
                await DispatchUpdateCertificatesAsync(localList, scanGen);

                await DispatchSafeAsync(() =>
                {
                    if (scanGen != _scanGeneration) return;
                    IsBusy = false; // 사용자 UI 즉각 사용 가능하게 전환!
                    StatusMessage = localList.Count > 0
                        ? $"PC 인증서 {localList.Count}개 표시됨 (외장/추가 드라이브 확인 중...)"
                        : "표준 경로 및 외장 드라이브 인증서 확인 중...";
                });

                // =========================================================================
                // [1단계 Drive Fast-Pass + 사용자 추가 폴더]: 준비된 로컬 보조, USB 루트, 사용자 지정 폴더 병렬 탐색
                // =========================================================================
                var fastDriveList = await _scannerService.ScanFastPassAsync(ct);
                if (scanGen != _scanGeneration || ct.IsCancellationRequested) return;

                var customSnapshot = _customSearchPaths.ToList();
                var customScanList = customSnapshot.Count > 0
                    ? await Task.Run(() => _scannerService.ScanCertificates(customSnapshot, ct), ct)
                    : new List<CertificateItem>();
                if (scanGen != _scanGeneration || ct.IsCancellationRequested) return;

                var mergedFastMap = new Dictionary<string, CertificateItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in localList)
                {
                    var key = SafeGetFullPath(item.DerFilePath);
                    if (!string.IsNullOrEmpty(key))
                    {
                        mergedFastMap[key] = item;
                    }
                }
                foreach (var item in fastDriveList.Concat(customScanList))
                {
                    var key = SafeGetFullPath(item.DerFilePath);
                    if (!string.IsNullOrEmpty(key) && !mergedFastMap.ContainsKey(key))
                    {
                        AttachCertEvent(item);
                        mergedFastMap[key] = item;
                    }
                }

                var mergedFastList = mergedFastMap.Values.ToList();
                await DispatchUpdateCertificatesAsync(mergedFastList, scanGen);

                await DispatchSafeAsync(() =>
                {
                    if (scanGen != _scanGeneration) return;
                    StatusMessage = customSnapshot.Count > 0
                        ? $"인증서 {mergedFastList.Count}개 표시됨 (사용자 폴더 {customSnapshot.Count}개 포함 · 추가 폴더 확인 중...)"
                        : $"표준 인증서 {mergedFastList.Count}개 표시됨 (추가 폴더 확인 중...)";
                });

                // =========================================================================
                // [2단계 Deep-Pass]: 비표준 및 외장 디스크 심층 탐색 (일괄 배치 UI 반영)
                // =========================================================================
                var deepTask = Task.Run(async () =>
                {
                    try
                    {
                        var seenDers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var seenSigs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var x in mergedFastList)
                        {
                            var fullDer = SafeGetFullPath(x.DerFilePath);
                            if (string.IsNullOrEmpty(fullDer)) continue;
                            seenDers.Add(fullDer);
                            var dir = Path.GetDirectoryName(fullDer) ?? string.Empty;
                            seenSigs.Add($"{dir}|{x.SerialNumber}|{x.SubjectDn}");
                        }

                        var batchLock = new object();
                        var pendingBatch = new List<CertificateItem>();
                        var lastFlushUtc = DateTime.UtcNow;

                        void FlushPendingBatch()
                        {
                            List<CertificateItem> toAdd;
                            lock (batchLock)
                            {
                                if (pendingBatch.Count == 0) return;
                                toAdd = new List<CertificateItem>(pendingBatch);
                                pendingBatch.Clear();
                                lastFlushUtc = DateTime.UtcNow;
                            }

                            DispatchSafe(() =>
                            {
                                if (scanGen != _scanGeneration || ct.IsCancellationRequested) return;
                                bool addedAny = false;
                                foreach (var item in toAdd)
                                {
                                    var newDer = SafeGetFullPath(item.DerFilePath);
                                    if (newDer != null && _allCertificates.Any(x =>
                                        !string.IsNullOrWhiteSpace(x.DerFilePath) &&
                                        string.Equals(SafeGetFullPath(x.DerFilePath), newDer, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        continue;
                                    }
                                    _allCertificates.Add(item);
                                    addedAny = true;
                                }

                                if (addedAny)
                                {
                                    UpdateDriveCertificateCounts();
                                    ApplyFilter();
                                    UpdateCounts();
                                }
                            });
                        }

                        int newDiscovered = await _scannerService.ScanDeepPassBackgroundAsync(newItem =>
                        {
                            if (scanGen != _scanGeneration || ct.IsCancellationRequested) return;
                            AttachCertEvent(newItem);

                            bool shouldFlush;
                            lock (batchLock)
                            {
                                pendingBatch.Add(newItem);
                                shouldFlush = pendingBatch.Count >= 12 || (DateTime.UtcNow - lastFlushUtc).TotalMilliseconds >= 180;
                            }

                            if (shouldFlush)
                            {
                                FlushPendingBatch();
                            }
                        }, seenDers, seenSigs, ct);

                        if (scanGen != _scanGeneration || ct.IsCancellationRequested) return;

                        FlushPendingBatch();

                        int finalTotal = 0;
                        await DispatchSafeAsync(() =>
                        {
                            if (scanGen != _scanGeneration) return;
                            finalTotal = TotalCount;
                            StatusMessage = $"전체 스캔 완료: 총 {TotalCount}개 인증서 (PC: {ComputerCount}개, USB: {UsbCount}개" +
                                            (newDiscovered > 0 ? $", 비표준 {newDiscovered}개 추가 감지" : "") + ").";
                        });

                        if (scanGen == _scanGeneration && !ct.IsCancellationRequested)
                        {
                            ActivityLogService.Instance.Log(
                                LogCategory.SCAN,
                                LogLevel.SUCCESS,
                                "인증서 2단계 전체 스캔 완료",
                                $"총 {finalTotal}개 인증서 (Fast-Pass: {mergedFastList.Count}개, Deep-Pass 추가: {newDiscovered}개)",
                                "Local System",
                                "Memory",
                                finalTotal);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Deep Scan Error] {ex.Message}");
                    }
                }, ct);

                if (waitForDeepPass)
                {
                    await deepTask;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                await DispatchSafeAsync(() =>
                {
                    if (scanGen == _scanGeneration)
                    {
                        IsBusy = false;
                        StatusMessage = $"스캔 중 알림: {ex.Message}";
                    }
                });
                System.Diagnostics.Debug.WriteLine($"[RefreshCertificatesAsync Error] {ex.Message}");
            }
        }

        private void AttachCertEvents(IEnumerable<CertificateItem> items)
        {
            foreach (var item in items)
            {
                AttachCertEvent(item);
            }
        }

        private void OnCertItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(CertificateItem.IsSelected))
            {
                DispatchSafe(() =>
                {
                    OnPropertyChanged(nameof(SelectedCertificatesCount));
                    OnPropertyChanged(nameof(HasCheckedCertificates));
                    (BackupSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    (DeleteSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
                });
            }
        }

        private void AttachCertEvent(CertificateItem item)
        {
            item.PropertyChanged -= OnCertItemPropertyChanged;
            item.PropertyChanged += OnCertItemPropertyChanged;
        }

        private Task DispatchUpdateCertificatesAsync(List<CertificateItem> list, int scanGen)
        {
            return DispatchSafeAsync(() =>
            {
                if (scanGen != _scanGeneration) return;
                foreach (var existing in _allCertificates)
                {
                    existing.PropertyChanged -= OnCertItemPropertyChanged;
                }
                _allCertificates.Clear();
                foreach (var item in list)
                {
                    _allCertificates.Add(item);
                }
                UpdateDriveCertificateCounts();
                ApplyFilter();
                UpdateCounts();
            });
        }

        public void RefreshDrives()
        {
            _ = RefreshDrivesAsync();
        }

        public async Task RefreshDrivesAsync()
        {
            try
            {
                var all = await Task.Run(() =>
                {
                    UsbStorageGuard.InvalidateUsbCache();
                    CertLocationScanner.ClearRemovableDriveCache();
                    return UsbDriveWatcher.GetAvailableDrives();
                });

                await DispatchSafeAsync(() =>
                {
                    try
                    {
                        AllDrives = new ObservableCollection<DriveItem>(all);

                        // 1. 순수 이동식 USB 드라이브 (CD-ROM 및 빈 카드 리더 슬롯 배제)
                        var drives = all.Where(d => d.IsRemovable && !d.IsCdRom && d.IsReady).ToList();
                        RemovableDrives = new ObservableCollection<DriveItem>(drives);

                        // 2. 백업 및 복사 가능한 전체 대상 드라이브 (로컬 디스크 C:, D: 및 USB E:, F: 등 - CD-ROM 완전 배제)
                        var targetDrives = all.Where(d => !d.IsCdRom && d.IsReady).ToList();
                        AvailableTargetDrives = new ObservableCollection<DriveItem>(targetDrives);

                        UpdateDriveCertificateCounts();

                        if (AvailableTargetDrives.Count == 0)
                        {
                            SelectedTargetDrive = null;
                        }
                        else if (SelectedTargetDrive == null || !AvailableTargetDrives.Any(d => d.Name == SelectedTargetDrive.Name))
                        {
                            // USB 드라이브 우선 선택, 없으면 시스템 드라이브 외 보조 디스크(D: 등) 또는 첫 번째 사용 가능 디스크 선택
                            string sysDriveRoot = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\') + "\\";
                            SelectedTargetDrive = RemovableDrives.FirstOrDefault(d => d.IsReady)
                                               ?? AvailableTargetDrives.FirstOrDefault(d => !string.Equals(d.Name.TrimEnd('\\') + "\\", sysDriveRoot, StringComparison.OrdinalIgnoreCase))
                                               ?? AvailableTargetDrives.FirstOrDefault();
                        }
                        else
                        {
                            var current = AvailableTargetDrives.FirstOrDefault(d => d.Name == SelectedTargetDrive.Name);
                            SelectedTargetDrive = current ?? AvailableTargetDrives.FirstOrDefault();
                        }
                        OnPropertyChanged(nameof(DisplayedStatusDrives));
                    }
                    finally
                    {
                        (BackupSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
                        (BackupAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
                    }
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RefreshDrivesAsync Error] {ex.Message}");
            }
        }

        /// <summary>
        /// 윈도우 하드웨어 메시지(WM_DEVICECHANGE) 수신 시 드라이브 및 인증서를 즉시 동기화합니다.
        /// </summary>
        public void HandleDeviceChanged(string? hintDrive = null)
        {
            _driveWatcher.TriggerDeviceChange(hintDrive);
        }

        private static string GetCanonicalDriveKey(CertificateItem cert)
        {
            if (cert == null) return string.Empty;

            if (!string.IsNullOrWhiteSpace(cert.DirectoryPath))
            {
                try
                {
                    var root = Path.GetPathRoot(cert.DirectoryPath);
                    if (!string.IsNullOrWhiteSpace(root))
                    {
                        var trimmedRoot = root.TrimEnd('\\', '/').ToUpperInvariant();
                        if (trimmedRoot.Length == 2 && trimmedRoot[1] == ':' && char.IsLetter(trimmedRoot[0]))
                        {
                            return trimmedRoot;
                        }
                    }
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(cert.DriveLetter))
            {
                var dl = cert.DriveLetter.Trim().TrimEnd('\\', '/').ToUpperInvariant();
                if (dl.Length == 1 && char.IsLetter(dl[0])) dl += ":";
                return dl;
            }

            return string.Empty;
        }

        private void UpdateDriveCertificateCounts()
        {
            if (_allCertificates == null) return;

            var drivesToUpdate = new List<DriveItem>();
            if (_allDrives != null)
            {
                foreach (var d in _allDrives)
                {
                    if (d != null && !drivesToUpdate.Contains(d)) drivesToUpdate.Add(d);
                }
            }
            if (_removableDrives != null)
            {
                foreach (var d in _removableDrives)
                {
                    if (d != null && !drivesToUpdate.Contains(d)) drivesToUpdate.Add(d);
                }
            }
            if (_availableTargetDrives != null)
            {
                foreach (var d in _availableTargetDrives)
                {
                    if (d != null && !drivesToUpdate.Contains(d)) drivesToUpdate.Add(d);
                }
            }

            var countsByDrive = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in _allCertificates)
            {
                if (c == null) continue;
                var certDriveKey = GetCanonicalDriveKey(c);
                if (string.IsNullOrEmpty(certDriveKey)) continue;
                countsByDrive[certDriveKey] = countsByDrive.TryGetValue(certDriveKey, out int existing) ? existing + 1 : 1;
            }

            foreach (var drive in drivesToUpdate)
            {
                var driveLetter = (drive.Name ?? string.Empty).Trim().TrimEnd('\\', '/').ToUpperInvariant();
                if (driveLetter.Length == 1 && char.IsLetter(driveLetter[0])) driveLetter += ":";
                drive.CertificateCount = countsByDrive.TryGetValue(driveLetter, out int count) ? count : 0;
            }

            OnPropertyChanged(nameof(DisplayedStatusDrives));
            OnPropertyChanged(nameof(AvailableTargetDrives));
            OnPropertyChanged(nameof(ConnectedUsbCount));
        }

        public void RefreshTrash()
        {
            _ = RefreshTrashAsync();
        }

        public async Task RefreshTrashAsync()
        {
            try
            {
                var raw = await Task.Run(() => _backupService.GetTrashItems());
                await DispatchSafeAsync(() =>
                {
                    if (raw != null)
                    {
                        for (int i = 0; i < raw.Count; i++)
                        {
                            if (raw[i] != null)
                            {
                                raw[i].IndexNumber = i + 1;
                            }
                        }
                        TrashItems = new ObservableCollection<TrashItem>(raw.Where(x => x != null));
                        var activeIds = new HashSet<string>(
                            TrashItems.Select(t => t.Id),
                            StringComparer.OrdinalIgnoreCase);
                        _lastDeletedBatch.RemoveAll(b => b == null || !activeIds.Contains(b.Id));
                        CanUndo = _lastDeletedBatch.Count > 0;
                    }
                    else
                    {
                        TrashItems = new ObservableCollection<TrashItem>();
                        _lastDeletedBatch.Clear();
                        CanUndo = false;
                    }
                    OnPropertyChanged(nameof(TrashCount));
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RefreshTrashAsync Error] {ex.Message}");
            }
        }

        private void ApplyFilter()
        {
            var query = _allCertificates.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(SearchKeyword))
            {
                var kw = SearchKeyword.Trim();
                query = query.Where(x =>
                    x.CommonName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    x.IssuerName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    x.Organization.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    x.DirectoryPath.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    x.StorageLocationType.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    (kw.Equals("class1", StringComparison.OrdinalIgnoreCase) && x.IsClass1Path) ||
                    ((kw.Contains("기관", StringComparison.OrdinalIgnoreCase) || kw.Contains("관인", StringComparison.OrdinalIgnoreCase) || kw.Contains("특수", StringComparison.OrdinalIgnoreCase)) && (x.IsClass1Path || x.IsInstitutional)) ||
                    ((kw.Contains("공무원", StringComparison.OrdinalIgnoreCase) || kw.Contains("행정", StringComparison.OrdinalIgnoreCase)) && (x.IsClass1Path || x.IsInstitutional) && x.Category == CertCategory.GPKI) ||
                    ((kw.Contains("교육", StringComparison.OrdinalIgnoreCase) || kw.Contains("학교", StringComparison.OrdinalIgnoreCase)) && (x.IsClass1Path || x.IsInstitutional) && x.Category == CertCategory.EPKI) ||
                    (kw.Equals("usb", StringComparison.OrdinalIgnoreCase) && x.IsRemovableMedia) ||
                    (kw.Equals("컴퓨터", StringComparison.OrdinalIgnoreCase) && !x.IsRemovableMedia) ||
                    (kw.Equals("pc", StringComparison.OrdinalIgnoreCase) && !x.IsRemovableMedia));
            }

            query = SelectedFilter switch
            {
                "GPKI" => query.Where(x => x.Category == CertCategory.GPKI),
                "EPKI" => query.Where(x => x.Category == CertCategory.EPKI),
                "NPKI" => query.Where(x => x.Category == CertCategory.NPKI),
                "CLASS1" => query.Where(x => x.IsClass1Path),
                "EXPIRED" => query.Where(x => x.Status == ExpiryStatus.Expired),
                "PC" or "LOCAL" => query.Where(x => !x.IsRemovableMedia),
                "USB" or "REMOVABLE" => query.Where(x => x.IsRemovableMedia),
                "CUSTOM_PATH" or "NON_STANDARD" => query.Where(x => x.IsCustomPath),
                _ => query
            };

            if (!string.IsNullOrEmpty(_currentSortMember))
            {
                query = _currentSortMember switch
                {
                    "CategoryBadgeText" => _isSortAscending ? query.OrderBy(x => x.CategoryBadgeText) : query.OrderByDescending(x => x.CategoryBadgeText),
                    "StorageLocationBadge" => _isSortAscending ? query.OrderBy(x => x.StorageLocationBadge) : query.OrderByDescending(x => x.StorageLocationBadge),
                    "CommonName" => _isSortAscending ? query.OrderBy(x => x.CommonName) : query.OrderByDescending(x => x.CommonName),
                    "IssuerName" => _isSortAscending ? query.OrderBy(x => x.IssuerName) : query.OrderByDescending(x => x.IssuerName),
                    "NotAfter" => _isSortAscending ? query.OrderBy(x => x.NotAfter) : query.OrderByDescending(x => x.NotAfter),
                    "StatusDisplayText" => _isSortAscending ? query.OrderBy(x => x.StatusDisplayText) : query.OrderByDescending(x => x.StatusDisplayText),
                    _ => query
                };
            }

            FilteredCertificates = new ObservableCollection<CertificateItem>(query);
            var visibleSet = new HashSet<CertificateItem>(FilteredCertificates);
            foreach (var c in _allCertificates)
            {
                if (c != null && !visibleSet.Contains(c) && c.IsSelected)
                {
                    c.IsSelected = false;
                }
            }
            for (int i = 0; i < FilteredCertificates.Count; i++)
            {
                FilteredCertificates[i].IndexNumber = i + 1;
            }
            UpdateCounts();
            (BackupSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (BackupAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (DeleteSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }

        public void SortFilteredCertificates(string memberPath, bool ascending)
        {
            _currentSortMember = memberPath;
            _isSortAscending = ascending;
            ApplyFilter();
        }

        public void UpdateCounts()
        {
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(GpkiCount));
            OnPropertyChanged(nameof(EpkiCount));
            OnPropertyChanged(nameof(NpkiCount));
            OnPropertyChanged(nameof(Class1Count));
            OnPropertyChanged(nameof(ExpiredCount));
            OnPropertyChanged(nameof(ComputerCount));
            OnPropertyChanged(nameof(UsbCount));
            OnPropertyChanged(nameof(CustomPathCount));
            OnPropertyChanged(nameof(MaintenanceIssueCount));
            OnPropertyChanged(nameof(HasMaintenanceIssues));
            OnPropertyChanged(nameof(SelectedCertificatesCount));
            OnPropertyChanged(nameof(HasCheckedCertificates));
            OnPropertyChanged(nameof(TrashCount));
            OnPropertyChanged(nameof(LogCount));
            OnPropertyChanged(nameof(HasUsbDrives));
            OnPropertyChanged(nameof(ConnectedUsbCount));
            OnPropertyChanged(nameof(HasExpiryAlert));
            OnPropertyChanged(nameof(IsExpiryCritical));
            OnPropertyChanged(nameof(ExpiryBannerMessage));
        }

        private void ExecuteEjectDrive(DriveItem? drive)
        {
            if (drive == null || !drive.IsRemovable) return;

            var res = NativeStorageInterop.EjectUsbDrive(drive.Name);
            if (res.Success)
            {
                StatusMessage = res.Message;
                ShowToast($"🔌 {res.Message}");
                ActivityLogService.Instance.Log(
                    LogCategory.SECURITY,
                    LogLevel.SUCCESS,
                    $"{res.DriveLetter} USB 안전 제거 완료",
                    res.Message,
                    res.DriveLetter,
                    "Safely Ejected");
                RefreshDrives();
                _ = RefreshCertificatesAsync();
            }
            else if (res.IsLockedByOtherProcess)
            {
                var ask = ShowOwnedMessageBox(
                    $"{res.Message}\n\nWindows 기본 '하드웨어 안전하게 제거' 창을 열어 분리하시겠습니까?",
                    "USB 안전 제거 안내",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (ask == MessageBoxResult.Yes)
                {
                    NativeStorageInterop.OpenWindowsSafeRemovalDialog();
                }
            }
            else
            {
                ShowOwnedMessageBox(res.Message, "USB 안전 제거 안내", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private static MessageBoxResult ShowOwnedMessageBox(string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
        {
            var owner = UserFriendlyMessageHelper.ResolveEffectiveOwner();
            return owner != null
                ? MessageBox.Show(owner, message, title, buttons, icon)
                : MessageBox.Show(message, title, buttons, icon);
        }

        private async Task QuickBackupToDriveAsync(DriveItem? drive)
        {
            if (drive == null) return;
            if (drive.IsCdRom)
            {
                ShowOwnedMessageBox(
                    "선택하신 드라이브는 CD/DVD-ROM(읽기 전용 매체)이므로 백업이나 복사를 진행할 수 없습니다.\n\n" +
                    "로컬 디스크(C:, D: 등) 또는 USB 메모리를 대상 드라이브로 선택해 주세요.",
                    "CD-ROM 기록 불가", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SelectedTargetDrive = drive;

            var selected = FilteredCertificates.Where(x => x != null && x.IsSelected).ToList();

            if (!selected.Any())
            {
                ShowOwnedMessageBox(
                    "복사 또는 백업할 인증서 행을 클릭하거나 체크박스를 1개 이상 선택해 주세요.",
                    "선택된 인증서 없음",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            await RefreshDrivesAsync();

            Views.TargetDrivePickerDialog? dialog = null;
            bool? res = null;
            await DispatchSafeAsync(() =>
            {
                dialog = new Views.TargetDrivePickerDialog(selected, AvailableTargetDrives, drive.Name)
                {
                    Owner = Application.Current?.MainWindow
                };
                res = dialog.ShowDialog();
            });

            if (dialog != null && res == true && dialog.SelectedDrive != null)
            {
                SelectedTargetDrive = dialog.SelectedDrive;
                await ExecuteBackupWithConflictOptionAsync(selected, dialog.SelectedDrive, dialog.ConflictOption);
            }
        }

        private async Task BackupSelectedAsync()
        {
            var selected = FilteredCertificates.Where(x => x != null && x.IsSelected).ToList();

            if (!selected.Any())
            {
                ShowOwnedMessageBox(
                    "복사 또는 백업할 인증서 행을 클릭하거나 체크박스를 1개 이상 선택해 주세요.",
                    "선택된 인증서 없음",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            await RefreshDrivesAsync();

            Views.TargetDrivePickerDialog? dialog = null;
            bool? res = null;
            await DispatchSafeAsync(() =>
            {
                dialog = new Views.TargetDrivePickerDialog(selected, AvailableTargetDrives)
                {
                    Owner = Application.Current?.MainWindow
                };
                res = dialog.ShowDialog();
            });

            if (dialog != null && res == true && dialog.SelectedDrive != null)
            {
                SelectedTargetDrive = dialog.SelectedDrive;
                await ExecuteBackupWithConflictOptionAsync(selected, dialog.SelectedDrive, dialog.ConflictOption);
            }
        }

        public async Task ExecuteBackupWithConflictOptionAsync(List<CertificateItem> selected, DriveItem targetDrive, string conflictOption)
        {
            if (targetDrive == null || selected == null || !selected.Any()) return;

            try
            {
                var targetDriveName = targetDrive.Name ?? string.Empty;
                bool isTargetUsb = targetDrive.IsRemovable;

                // 0. 통합 전송 엔진으로 사전 실행 계획 수립 (자가 복사, 다중 디스크 경로 중복, 충돌 감지)
                var initialPlan = _backupService.BuildUnifiedTransferPlan(
                    selected,
                    targetDrive,
                    conflictOption,
                    _allCertificates,
                    checkPhysicalDiskForDuplicates: true);

                if (initialPlan.Summary.IsAllSelfCopy)
                {
                    PlayErrorSound();
                    if (IsGuidedWorkflowActive)
                    {
                        GuidedWorkflowStepTitle = "⚠️ 같은 위치 복사 불가";
                        GuidedWorkflowStepDescription = $"선택한 인증서가 이미 {targetDriveName}의 같은 폴더에 있습니다. 다른 드라이브를 선택하세요.";
                    }
                    UserFriendlyMessageHelper.ShowWarning(
                        $"선택한 인증서가 이미 대상 드라이브({targetDriveName})의 같은 폴더에 있습니다.\n\n다른 드라이브(USB 메모리 등)를 선택해 주세요.",
                        "같은 위치 복사 불가",
                        "• 원본과 같은 드라이브·폴더로는 자가 복사를 할 수 없습니다.\n• 다른 드라이브(예: USB 메모리)를 선택해 다시 시도하세요.");
                    return;
                }

                // 1. 사전 실행 계획에서 감지된 중복 충돌 항목 추출 (공유 GPKI/EPKI 폴더 충돌 방지를 위해 DerFilePath 우선 키 사용)
                static string GetCertLookupKey(CertificateItem c) =>
                    !string.IsNullOrWhiteSpace(c.DerFilePath) ? c.DerFilePath : (c.DirectoryPath ?? string.Empty);

                var selectedByKey = selected
                    .Where(c => c != null && !string.IsNullOrWhiteSpace(GetCertLookupKey(c)))
                    .GroupBy(c => GetCertLookupKey(c!), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                var duplicateConflicts = initialPlan.ConflictItems
                    .Select(item =>
                    {
                        selectedByKey.TryGetValue(item.Source.Id, out var certObj);
                        if (certObj == null && !string.IsNullOrWhiteSpace(item.Source.DerFilePath))
                        {
                            selectedByKey.TryGetValue(item.Source.DerFilePath, out certObj);
                        }
                        if (certObj == null && !string.IsNullOrWhiteSpace(item.Source.DirectoryPath))
                        {
                            certObj = selected.FirstOrDefault(c => string.Equals(c?.DirectoryPath, item.Source.DirectoryPath, StringComparison.OrdinalIgnoreCase));
                        }
                        return new Views.DuplicateConflictEntry
                        {
                            SourceCert = certObj ?? new CertificateItem
                            {
                                CommonName = item.Source.CommonName,
                                DirectoryPath = item.Source.DirectoryPath,
                                DerFilePath = item.Source.DerFilePath,
                                KeyFilePath = item.Source.KeyFilePath
                            },
                            TargetDirectoryPath = item.ExpectedDestinationDirectory,
                            TargetDriveLetter = targetDriveName
                        };
                    })
                    .ToList();

                string actualConflictOption = conflictOption;

                // 2. 충돌 항목이 있는 경우 '중복 방지 체크' 대화상자로 사용자 선택 확정
                if (duplicateConflicts.Any())
                {
                    Views.DuplicateConflictDialog? dupDialog = null;
                    bool? dupRes = null;
                    await DispatchSafeAsync(() =>
                    {
                        dupDialog = new Views.DuplicateConflictDialog(duplicateConflicts, targetDrive)
                        {
                            Owner = Application.Current?.MainWindow
                        };
                        dupRes = dupDialog.ShowDialog();
                    });

                    if (dupRes != true || dupDialog == null)
                    {
                        StatusMessage = $"[복사 취소] 대상 드라이브({targetDriveName})의 '중복 방지 체크'에서 사용자가 작업을 취소했습니다.";
                        return;
                    }

                    actualConflictOption = dupDialog.SelectedAction; // "overwrite" | "rename" | "skip"

                    if (IsGuidedWorkflowActive)
                    {
                        GuidedWorkflowStepTitle = $"🛡️ 같은 인증서 확인 ({duplicateConflicts.Count}건)";
                        GuidedWorkflowStepDescription = $"{targetDriveName}에 이미 있는 {duplicateConflicts.Count}건의 처리 방법을 선택해 복사를 진행합니다.";
                    }
                }

                // 3. 확정된 충돌 정책으로 최종 불변 TransferPlan 확정
                var finalPlan = string.Equals(actualConflictOption, conflictOption, StringComparison.OrdinalIgnoreCase)
                    ? initialPlan
                    : _backupService.BuildUnifiedTransferPlan(
                        selected,
                        targetDrive,
                        actualConflictOption,
                        _allCertificates,
                        checkPhysicalDiskForDuplicates: true);

                IsBusy = true;
                StatusMessage = $"{targetDrive.Name} 사전 계획 실행 중 ({finalPlan.Summary.PreviewSummaryText})...";

                TransferBatchExecutionResult? batchResult = null;
                await Task.Run(() =>
                {
                    batchResult = _backupService.ExecuteUnifiedTransferPlan(finalPlan);
                });

                int success = batchResult?.SuccessCount ?? 0;
                int skippedCount = batchResult?.SkippedCount ?? 0;
                int failedCount = batchResult?.FailedCount ?? 0;
                string? lastSuccessDestPath = batchResult?.LastSuccessDestinationPath;
                string? lastSuccessFileSize = batchResult?.LastSuccessFileSizeDetails;
                var copiedTargets = new List<CertificateItem>();
                var highlightDerPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var highlightDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (batchResult != null)
                {
                    foreach (var itemRes in batchResult.ItemResults)
                    {
                        var planItem = itemRes.PlanItem;
                        selectedByKey.TryGetValue(planItem.Source.Id, out var cert);
                        if (cert == null && !string.IsNullOrWhiteSpace(planItem.Source.DerFilePath))
                        {
                            selectedByKey.TryGetValue(planItem.Source.DerFilePath, out cert);
                        }
                        if (cert == null && !string.IsNullOrWhiteSpace(planItem.Source.DirectoryPath))
                        {
                            cert = selected.FirstOrDefault(c =>
                                string.Equals(c?.DirectoryPath, planItem.Source.DirectoryPath, StringComparison.OrdinalIgnoreCase) &&
                                (string.IsNullOrWhiteSpace(planItem.Source.CommonName) || string.Equals(c?.CommonName, planItem.Source.CommonName, StringComparison.OrdinalIgnoreCase)));
                        }
                        string opName = (planItem.Source.IsRemovableSource, isTargetUsb) switch
                        {
                            (false, true) => "디스크 ➔ USB 백업",
                            (true, false) => "USB ➔ 디스크 복원",
                            (true, true) => "USB ➔ USB 복사",
                            (false, false) => "디스크 ➔ 디스크 복사"
                        };

                        if (itemRes.WasSkipped)
                        {
                            if (planItem.Action == TransferPlanAction.SkipSelfCopy && IsGuidedWorkflowActive && cert != null)
                            {
                                GuidedWorkflowStepTitle = "⚠️ 같은 위치 복사 불가";
                                GuidedWorkflowStepDescription = $"'{cert.CommonName}'은(는) 이미 {targetDriveName}에 있어 건너뛰었습니다. 다른 드라이브를 선택하세요.";
                                PlayErrorSound();
                            }

                            var skipHist = new BackupHistoryItem
                            {
                                CertCommonName = planItem.Source.CommonName,
                                SourcePath = planItem.Source.DirectoryPath,
                                TargetDrive = targetDriveName,
                                DestinationPath = itemRes.DestinationDirectory,
                                IsSuccess = true,
                                Message = itemRes.Message
                            };
                            DispatchSafe(() =>
                            {
                                _backupHistory.Insert(0, skipHist);
                                UpdateBackupHistoryIndices();
                            });

                            if (planItem.Action == TransferPlanAction.SkipDuplicateConflict)
                            {
                                ActivityLogService.Instance.Log(
                                    LogCategory.BACKUP,
                                    LogLevel.INFO,
                                    "인증서 복사 건너뜀 (중복 보존)",
                                    $"소유자: {planItem.Source.CommonName}, 대상: {itemRes.DestinationDirectory}",
                                    planItem.Source.DirectoryPath,
                                    itemRes.DestinationDirectory);
                            }
                            continue;
                        }

                        if (!string.IsNullOrWhiteSpace(itemRes.BackupArchiveDirectory))
                        {
                            ActivityLogService.Instance.Log(
                                LogCategory.BACKUP,
                                LogLevel.INFO,
                                "기존 인증서 백업 폴더 보존",
                                $"기존 폴더를 안전하게 '{Path.GetFileName(itemRes.BackupArchiveDirectory)}'로 보존 후 최신 인증서를 복사합니다.",
                                itemRes.DestinationDirectory,
                                itemRes.BackupArchiveDirectory);
                        }

                        var histItem = new BackupHistoryItem
                        {
                            CertCommonName = planItem.Source.CommonName,
                            SourcePath = planItem.Source.DirectoryPath,
                            TargetDrive = targetDriveName,
                            DestinationPath = itemRes.DestinationDirectory,
                            IsSuccess = itemRes.IsSuccess,
                            Sha256Hash = itemRes.DerSha256,
                            Message = itemRes.Message,
                            TotalBytesCopied = itemRes.TotalBytesCopied,
                            FileSizeDetails = itemRes.FileSizeDetails
                        };
                        DispatchSafe(() =>
                        {
                            _backupHistory.Insert(0, histItem);
                            UpdateBackupHistoryIndices();
                        });

                        if (itemRes.IsSuccess)
                        {
                            if (cert != null) copiedTargets.Add(cert);
                            if (!string.IsNullOrWhiteSpace(planItem.Source.DerFilePath))
                            {
                                var srcDerNorm = UnifiedTransferPlanner.NormalizeFullDirectoryPath(planItem.Source.DerFilePath);
                                if (!string.IsNullOrEmpty(srcDerNorm)) highlightDerPaths.Add(srcDerNorm);
                                var dstDirNorm = UnifiedTransferPlanner.NormalizeFullDirectoryPath(itemRes.DestinationDirectory);
                                if (!string.IsNullOrEmpty(dstDirNorm))
                                {
                                    var dstDerNorm = UnifiedTransferPlanner.NormalizeFullDirectoryPath(
                                        Path.Combine(dstDirNorm, Path.GetFileName(planItem.Source.DerFilePath)));
                                    if (!string.IsNullOrEmpty(dstDerNorm)) highlightDerPaths.Add(dstDerNorm);
                                }
                            }
                            else
                            {
                                var srcNorm = UnifiedTransferPlanner.NormalizeFullDirectoryPath(planItem.Source.DirectoryPath);
                                if (!string.IsNullOrEmpty(srcNorm)) highlightDirs.Add(srcNorm);
                                var dstNorm = UnifiedTransferPlanner.NormalizeFullDirectoryPath(itemRes.DestinationDirectory);
                                if (!string.IsNullOrEmpty(dstNorm)) highlightDirs.Add(dstNorm);
                            }

                            string detailNote = planItem.Action == TransferPlanAction.Overwrite
                                ? " (기존 동일 인증서 덮어쓰기 갱신 완료)"
                                : string.Empty;
                            ActivityLogService.Instance.Log(
                                LogCategory.BACKUP,
                                LogLevel.SUCCESS,
                                $"인증서 {opName} 완료{detailNote}",
                                $"소유자: {planItem.Source.CommonName}, SHA-256: {itemRes.DerSha256}",
                                planItem.Source.DirectoryPath,
                                itemRes.DestinationDirectory);
                        }
                        else
                        {
                            ActivityLogService.Instance.Log(
                                LogCategory.BACKUP,
                                LogLevel.ERROR,
                                $"인증서 {opName} 실패",
                                itemRes.Message,
                                planItem.Source.DirectoryPath,
                                targetDriveName);
                        }
                    }
                }

                IsBusy = false;
                StatusMessage = $"완료: {selected.Count}개 중 {success}개 성공 ({targetDriveName}) - 자동 새로고침 진행 중...";
            
            // 복사작업 성공 후 인증서 목록 및 디스크 저장 현황(여유 공간/디스크별 보관 건수) 동시 새로고침
            await RefreshCertificatesAsync();
            await RefreshDrivesAsync();

            StatusMessage = $"복사/백업 및 자동 새로고침 완료: {selected.Count}개 중 {success}개 성공" +
                (skippedCount > 0 ? $", {skippedCount}개 건너뜀" : string.Empty) +
                (failedCount > 0 ? $", {failedCount}개 실패" : string.Empty) +
                $" ({targetDriveName})";

            string targetTypeName = isTargetUsb ? "이동식 USB" : "로컬 디스크";
            if (success > 0)
            {
                PlayCompletionSound();

                // 새로고침된 라이브 목록(_allCertificates)에서 복사된 원본/사본 행 찾아 1.8초간 강조 효과 적용
                var liveHighlighted = _allCertificates
                    .Where(c =>
                        (!string.IsNullOrWhiteSpace(c.DerFilePath) &&
                         highlightDerPaths.Contains(UnifiedTransferPlanner.NormalizeFullDirectoryPath(c.DerFilePath))) ||
                        (!string.IsNullOrWhiteSpace(c.DirectoryPath) &&
                         highlightDirs.Contains(UnifiedTransferPlanner.NormalizeFullDirectoryPath(c.DirectoryPath))))
                    .ToList();

                foreach (var liveCert in liveHighlighted)
                {
                    liveCert.IsRecentlyCopied = true;
                }
                _ = Task.Delay(1800).ContinueWith(_ =>
                {
                    DispatchSafe(() =>
                    {
                        foreach (var liveCert in liveHighlighted)
                        {
                            liveCert.IsRecentlyCopied = false;
                        }
                    });
                }, TaskScheduler.Default);
                
                // 마지막 성공 결과에서 대상 경로와 파일 사이즈 정보 추출
                string toastPath = !string.IsNullOrEmpty(lastSuccessDestPath) ? lastSuccessDestPath : $"{targetDriveName}\\";
                string toastSize = lastSuccessFileSize ?? "";

                // 복사 성공 시 SHA-256 무결성 검증 완료 배지 및 정확한 경로/사이즈 토스트 알림 표시
                ShowToast($"⚡ {targetDriveName}로 인증서 {success}건 복사 완료", hasIntegrityBadge: true, filePath: toastPath, fileSize: toastSize);

                if (IsGuidedWorkflowActive && GuidedWorkflowStep == 2)
                {
                    GuidedWorkflowStep = 3;
                    GuidedWorkflowStepTitle = "3단계: 복사 및 손상 검사 완료";
                    GuidedWorkflowStepDescription = $"{targetDriveName}에 복사를 마쳤습니다. 오른쪽 상세 패널에서 저장 위치와 검사 결과를 확인하세요.";
                }
            }

            if (failedCount == 0 && success > 0)
            {
                var completeItems = copiedTargets.Select(c => new OperationCompleteItem
                {
                    Name = !string.IsNullOrWhiteSpace(c.CommonName) ? c.CommonName : "공동인증서",
                    IssuerAndPolicy = $"{c.IssuerName} · 만료일: {c.NotAfter:yyyy-MM-dd}"
                }).ToList();

                string sourcePath = copiedTargets.FirstOrDefault()?.DirectoryPath ?? selected.FirstOrDefault()?.DirectoryPath ?? "내 컴퓨터 (NPKI/GPKI)";
                string targetPath = !string.IsNullOrEmpty(lastSuccessDestPath) ? lastSuccessDestPath : $"{targetDriveName}\\";

                string subtitle = skippedCount > 0
                    ? $"{targetTypeName}({targetDriveName})에 인증서 {success}개를 안전하게 복사했습니다. (중복·자가복사 {skippedCount}개 건너뜀)"
                    : $"{targetTypeName}({targetDriveName})에 인증서 {success}개를 안전하게 복사했습니다.";

                UserFriendlyMessageHelper.ShowOperationComplete(
                    "인증서 복사 완료!",
                    subtitle,
                    success,
                    sourcePath,
                    targetPath,
                    completeItems,
                    isTargetUsb
                        ? "• 다른 PC에서 USB를 꽂은 뒤 [이동식 디스크]를 선택해 로그인하세요.\n• 분리 전 작업 표시줄의 '하드웨어 안전하게 제거'를 눌러 주세요."
                        : "• 복사된 표준 폴더를 백업용으로 보관하세요.\n• 필요할 때 언제든 다시 복원할 수 있습니다.");
            }
            else if (failedCount == 0 && skippedCount > 0)
            {
                UserFriendlyMessageHelper.ShowInfo(
                    $"선택한 인증서 {skippedCount}개는 대상 드라이브({targetDriveName})에 이미 존재하여 중복 복사를 건너뛰었습니다.",
                    "중복 인증서 건너뜀 안내");
            }
            else
            {
                if (success == 0)
                {
                    PlayErrorSound();
                }
                var failedItems = _backupHistory.Take(selected.Count).Where(h => !h.IsSuccess).ToList();
                var firstFailMsg = failedItems.FirstOrDefault()?.Message ?? string.Empty;

                if (IsGuidedWorkflowActive)
                {
                    GuidedWorkflowStepTitle = "❌ 복사 오류 발생";
                    GuidedWorkflowStepDescription = $"복사 실패: {(string.IsNullOrEmpty(firstFailMsg) ? "쓰기 권한 또는 공간 부족" : firstFailMsg)} · USB 잠금 해제와 여유 공간을 확인하세요.";
                }

                string errorCategoryTitle = "인증서 복사 실패";
                string detailedTip = "• USB·디스크의 남은 용량과 쓰기 금지(잠금) 여부를 확인하세요.\n• 필요하면 앱을 관리자 권한으로 실행해 보세요.";

                if (firstFailMsg.IndexOf("write-protected", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    firstFailMsg.IndexOf("쓰기 금지", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    firstFailMsg.IndexOf("read-only", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    errorCategoryTitle = "USB 쓰기 금지 (Read-Only) 감지";
                    detailedTip = "1. USB 측면 잠금(Lock) 스위치를 해제하세요.\n" +
                                  "2. 드라이브 속성에서 [읽기 전용] 체크를 해제하세요.\n" +
                                  "3. 사내 보안 프로그램의 USB 쓰기 제한 여부를 확인하세요.";
                }
                else if (firstFailMsg.IndexOf("space", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         firstFailMsg.IndexOf("공간이 부족", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         firstFailMsg.IndexOf("disk full", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    errorCategoryTitle = "저장 공간 부족";
                    detailedTip = "1. 대상 드라이브의 불필요한 파일을 비워 공간을 확보하세요.\n" +
                                  "2. 여유 공간이 충분한 다른 USB를 선택하세요.";
                }
                else if (firstFailMsg.IndexOf("access", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         firstFailMsg.IndexOf("권한", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         firstFailMsg.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    errorCategoryTitle = "쓰기 권한 부족";
                    detailedTip = "1. 프로그램을 [관리자 권한으로 실행]해 보세요.\n" +
                                  "2. 백신·보안 프로그램이 폴더 쓰기를 막고 있는지 확인하세요.";
                }

                UserFriendlyMessageHelper.ShowWarning(
                    $"{targetDriveName}: {selected.Count}개 중 {success}개 성공, {failedCount}개 실패" +
                    (skippedCount > 0 ? $", {skippedCount}개 건너뜀" : string.Empty) +
                    $"\n원인: {(string.IsNullOrEmpty(firstFailMsg) ? "쓰기 권한 또는 입출력 오류" : firstFailMsg)}",
                    errorCategoryTitle,
                    detailedTip);
                }
            }
            catch (Exception ex)
            {
                PlayErrorSound();
                StatusMessage = $"인증서 복사 중 오류: {ex.Message}";
                UserFriendlyMessageHelper.ShowError(ex, "인증서 복사 처리");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task BackupAllAsync()
        {
            var list = _filteredCertificates.Where(x => x != null).ToList();

            if (!list.Any())
            {
                ShowOwnedMessageBox("현재 표시된 목록에 복사할 인증서가 없습니다.", "알림", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await RefreshDrivesAsync();

            Views.TargetDrivePickerDialog? dialog = null;
            bool? res = null;
            await DispatchSafeAsync(() =>
            {
                dialog = new Views.TargetDrivePickerDialog(list, AvailableTargetDrives)
                {
                    Owner = Application.Current?.MainWindow
                };
                res = dialog.ShowDialog();
            });

            if (dialog != null && res == true && dialog.SelectedDrive != null)
            {
                SelectedTargetDrive = dialog.SelectedDrive;
                await ExecuteBackupWithConflictOptionAsync(list, dialog.SelectedDrive, dialog.ConflictOption);
            }
        }

        /// <summary>
        /// Fix for partial deletion bug: Deletes ALL checked items if any are selected,
        /// or the highlighted SelectedCertificate if no checkboxes are active.
        /// </summary>
        private void DeleteSelected()
        {
            var toDelete = FilteredCertificates.Where(x => x != null && x.IsSelected).ToList();
            if (!toDelete.Any() && SelectedCertificate != null && FilteredCertificates.Contains(SelectedCertificate))
            {
                toDelete.Add(SelectedCertificate);
            }

            if (!toDelete.Any())
            {
                ShowOwnedMessageBox("삭제할 인증서를 선택해주세요.", "선택된 인증서 없음", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var promptMsg = toDelete.Count == 1
                ? $"[{toDelete[0].CommonName}] 인증서를 휴지통으로 옮기시겠습니까?\n(휴지통에서 언제든 복원 가능)"
                : $"선택한 인증서 {toDelete.Count}개를 휴지통으로 옮기시겠습니까?\n(휴지통에서 언제든 복원 가능)";

            var confirm = ShowOwnedMessageBox(promptMsg, "인증서 삭제 확인", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var batchResult = _backupService.MoveBatchToTrash(toDelete, "사용자 선택 삭제");
                if (!batchResult.IsSuccess)
                {
                    var firstFail = batchResult.Failures.FirstOrDefault();
                    string tip = firstFail != null && !string.IsNullOrWhiteSpace(firstFail.ActionTip)
                        ? $"• {firstFail.ActionTip}"
                        : "• 인증서 파일을 사용 중인 프로그램이나 탐색기 창을 닫고 다시 시도해 주세요.";

                    ActivityLogService.Instance.Log(
                        LogCategory.DELETE,
                        LogLevel.ERROR,
                        "인증서 휴지통 격리 실패" + (batchResult.RolledBack ? " (자동 롤백)" : ""),
                        batchResult.Message,
                        "Certificates",
                        "Trash",
                        batchResult.RequestedCount);

                    UserFriendlyMessageHelper.ShowErrorText(
                        batchResult.Message,
                        "인증서 휴지통 이동 오류",
                        tip);
                    return;
                }

                _lastDeletedBatch.Clear();
                foreach (var qItem in batchResult.Items)
                {
                    _lastDeletedBatch.Add(_backupService.ToUiTrashItem(qItem));
                }

                foreach (var cert in toDelete)
                {
                    _allCertificates.Remove(cert);
                    if (ReferenceEquals(SelectedCertificate, cert))
                    {
                        SelectedCertificate = null;
                    }
                }

                int deletedCount = batchResult.SucceededCount;
                ApplyFilter();
                UpdateCounts();
                RefreshTrash();
                UpdateDriveCertificateCounts();

                CanUndo = _lastDeletedBatch.Count > 0;
                StatusMessage = $"선택한 인증서 {deletedCount}개 휴지통으로 이동됨 (실행 취소 가능).";

                ActivityLogService.Instance.Log(
                    LogCategory.DELETE,
                    LogLevel.WARN,
                    "인증서 일괄 휴지통 격리",
                    $"총 {deletedCount}개 인증서 안전 격리 보관",
                    "Certificates",
                    "Trash",
                    deletedCount);
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "선택한 인증서 삭제 및 휴지통 격리");
            }
        }

        public Task MoveSelectedCertToStandardAsync() => MoveCertToStandardAsync(SelectedCertificate);

        public async Task MoveCertToStandardAsync(CertificateItem? cert)
        {
            if (cert == null || string.IsNullOrWhiteSpace(cert.DirectoryPath)) return;

            try
            {
                var diag = CertIntegrityDoctor.Diagnose(cert.DirectoryPath, cert.DerFilePath);
                if (diag.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.AmbiguousSystemType) ||
                    diag.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.AmbiguousTier))
                {
                    System.Diagnostics.Trace.WriteLine($"[KCert.UI.SingleGateBlocked][{diag.TraceId}] {cert.CommonName} | {diag.OidVerificationLog}");
                    ActivityLogService.Instance.LogRepairAudit(
                        LogLevel.WARN,
                        "OID 체계·등급 모호성으로 단건 자동 이동 보류",
                        cert.CommonName,
                        diag.TraceId,
                        diag.OidVerificationLog,
                        cert.DirectoryPath,
                        diag.CanonicalSubPath,
                        string.Join(" / ", diag.AmbiguityReasons));
                    var openDlg = ShowOwnedMessageBox(
                        $"[{cert.CommonName}] 인증서의 체계(NPKI/GPKI/EPKI) 또는 등급(class1/class2)이 자동 확정되지 않아 단건 자동 이동을 보류했습니다.\n\n" +
                        $"• 안내: {string.Join(" ", diag.AmbiguityReasons)}\n\n" +
                        $"[잘못된 폴더 자동 복구] 창을 열어 체계·등급을 직접 선택한 뒤 복구하시겠습니까?",
                        "분류 확인 필요 (자동 이동 보류)",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (openDlg == MessageBoxResult.Yes)
                    {
                        DiagnosticsRepairDialog? dialog = null;
                        await DispatchSafeAsync(() =>
                        {
                            dialog = new DiagnosticsRepairDialog(
                                _allCertificates,
                                _backupService,
                                () => RefreshAllCertificatesCompleteAsync(),
                                initialTabIndex: 1)
                            {
                                Owner = Application.Current?.MainWindow
                            };
                            dialog.ShowDialog();
                        });
                        if (dialog?.HasMadeChanges == true)
                        {
                            RefreshTrash();
                            UpdateDriveCertificateCounts();
                        }
                    }
                    return;
                }

                string destRoot = CertIntegrityDoctor.ResolveCanonicalDestinationRoot(
                    diag.SystemType,
                    cert.DirectoryPath,
                    cert.DriveLetter,
                    cert.IsRemovableMedia);

                string recommendedPath = !string.IsNullOrWhiteSpace(diag.CanonicalSubPath)
                    ? Path.Combine(destRoot, diag.CanonicalSubPath)
                    : (!string.IsNullOrWhiteSpace(cert.RecommendedStandardPath)
                        ? cert.RecommendedStandardPath
                        : cert.DirectoryPath);

                var conflict = CertIntegrityDoctor.InspectDestinationConflicts(cert.DirectoryPath, recommendedPath, cert.DerFilePath);
                bool forceOverwriteIdentical = false;

                if (conflict.HasConflict || conflict.HasIdenticalFiles)
                {
                    bool sourceHasKmPair = diag.FoundFiles.Any(f =>
                        f.StartsWith("kmCert", StringComparison.OrdinalIgnoreCase) ||
                        f.StartsWith("kmPri", StringComparison.OrdinalIgnoreCase) ||
                        f.Contains("_km.", StringComparison.OrdinalIgnoreCase) ||
                        f.Contains("_env.", StringComparison.OrdinalIgnoreCase));
                    string sourceSha256 = ComputeDerSha256Safe(cert.DerFilePath);
                    bool isIdentical = !conflict.HasConflict && conflict.HasIdenticalFiles;

                    ExistingCertConflictDecision decision = ExistingCertConflictDecision.Cancel;
                    await DispatchSafeAsync(() =>
                    {
                        var dlg = new Views.ConflictResolutionDialog(
                            cert.CommonName,
                            cert.AccurateIssuerName,
                            cert.NotAfter,
                            cert.HasPrivateKey,
                            sourceHasKmPair,
                            cert.DirectoryPath,
                            sourceSha256,
                            conflict.TargetSnapshot,
                            isIdentical,
                            remainingConflictCount: 1)
                        {
                            Owner = Application.Current?.MainWindow
                        };
                        if (dlg.ShowDialog() == true)
                        {
                            decision = dlg.Decision;
                        }
                    });

                    if (decision == ExistingCertConflictDecision.Cancel)
                    {
                        ActivityLogService.Instance.LogRepairAudit(
                            LogLevel.INFO,
                            "표준 위치 기존 인증서 충돌 확인 후 사용자 취소",
                            cert.CommonName,
                            diag.TraceId,
                            diag.OidVerificationLog,
                            cert.DirectoryPath,
                            recommendedPath,
                            "사용자 선택으로 작업 취소");
                        return;
                    }

                    if (decision == ExistingCertConflictDecision.KeepExistingAndTrashSource)
                    {
                        var keepTrashRes = _backupService.MoveBatchToTrash(
                            new[] { cert },
                            "표준 위치 기존 인증서 유지 후 비표준본 제거");

                        if (!keepTrashRes.IsSuccess)
                        {
                            UserFriendlyMessageHelper.ShowErrorText(
                                keepTrashRes.Message,
                                "비표준 인증서 제거 오류",
                                keepTrashRes.Failures.FirstOrDefault()?.ActionTip ?? "• 사용 중인 프로그램이나 탐색기 창을 닫고 다시 시도해 주세요.");
                            return;
                        }

                        _lastDeletedBatch.Clear();
                        foreach (var qItem in keepTrashRes.Items)
                        {
                            _lastDeletedBatch.Add(_backupService.ToUiTrashItem(qItem));
                        }
                        CanUndo = _lastDeletedBatch.Count > 0;

                        ActivityLogService.Instance.LogRepairAudit(
                            LogLevel.SUCCESS,
                            "표준 위치 기존 인증서 유지 후 비표준본 휴지통 제거",
                            cert.CommonName,
                            diag.TraceId,
                            diag.OidVerificationLog,
                            cert.DirectoryPath,
                            recommendedPath,
                            "기존 표준본 보존 · 비표준본 휴지통 이동");

                        await RefreshAllCertificatesCompleteAsync();
                        RefreshTrash();
                        UpdateDriveCertificateCounts();
                        StatusMessage = $"[{cert.CommonName}] 기존 표준 인증서를 유지하고 비표준본을 휴지통으로 정리했습니다.";
                        ShowToast($"🛡️ [{cert.CommonName}] 기존 인증서 유지 · 비표준본 정리 완료");
                        return;
                    }

                    forceOverwriteIdentical = true;
                }
                else
                {
                    string extraWarnings = diag.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.MissingOrAmbiguousKey)
                        ? "\n• 주의: 개인키(.key) 누락 또는 매칭 불명확 상태입니다 (공개키 파일 중심 이동)."
                        : string.Empty;

                    var confirm = ShowOwnedMessageBox(
                        $"[{cert.CommonName}] 인증서를 권장 표준 폴더로 안전 이동하시겠습니까?\n\n" +
                        $"• 진단 사유: {cert.LocationIssueTitle}\n" +
                        $"• 현재 위치: {cert.DirectoryPath}\n" +
                        $"• 이동 위치: {recommendedPath}{extraWarnings}\n\n" +
                        $"(표준 폴더에 SHA-256 검증 복사 후 기존 위치 파일은 휴지통으로 격리됩니다.)",
                        "표준 폴더로 이동 확인",
                        MessageBoxButton.YesNo,
                        diag.NeedsUserConfirmation ? MessageBoxImage.Warning : MessageBoxImage.Question);

                    if (confirm != MessageBoxResult.Yes) return;
                }

                var repairRes = CertIntegrityDoctor.RepairToStandardHierarchy(
                    cert.DirectoryPath,
                    destRoot,
                    cert.DerFilePath,
                    new RepairOptions
                    {
                        AllowMissingPrivateKey = true,
                        ForceOverwriteIdentical = forceOverwriteIdentical
                    });

                if (!repairRes.IsSuccess)
                {
                    ActivityLogService.Instance.LogRepairAudit(
                        LogLevel.WARN,
                        "위치 오류 인증서 표준 폴더 이동 보류/실패",
                        cert.CommonName,
                        repairRes.TraceId,
                        repairRes.OidVerificationLog,
                        cert.DirectoryPath,
                        recommendedPath,
                        repairRes.Message);
                    UserFriendlyMessageHelper.ShowErrorText(
                        repairRes.Message,
                        "표준 폴더 이동 실패",
                        repairRes.ActionTip);
                    return;
                }

                ActivityLogService.Instance.LogRepairAudit(
                    LogLevel.SUCCESS,
                    "위치 오류 인증서 표준 폴더 이동",
                    cert.CommonName,
                    repairRes.TraceId,
                    repairRes.OidVerificationLog,
                    cert.DirectoryPath,
                    repairRes.RepairedPath,
                    repairRes.Message + (!string.IsNullOrWhiteSpace(repairRes.ConflictBackupDirectory) ? $" | 충돌백업={repairRes.ConflictBackupDirectory}" : string.Empty));

                string normSrc = Path.GetFullPath(cert.DirectoryPath).TrimEnd('\\');
                string normDst = string.IsNullOrWhiteSpace(repairRes.RepairedPath)
                    ? string.Empty
                    : Path.GetFullPath(repairRes.RepairedPath).TrimEnd('\\');

                if (!string.Equals(normSrc, normDst, StringComparison.OrdinalIgnoreCase) && Directory.Exists(cert.DirectoryPath))
                {
                    var trashRes = _backupService.MoveBatchToTrash(new[] { cert }, "표준 폴더 이동 후 기존 비표준 위치 정리");
                    if (trashRes.IsSuccess)
                    {
                        System.Diagnostics.Trace.WriteLine($"[KCert.UI.SingleQuarantine][{repairRes.TraceId}] 원본격리={cert.CommonName} | {cert.DirectoryPath} -> SafetyTrash");
                        ActivityLogService.Instance.LogRepairAudit(
                            LogLevel.INFO,
                            "단건 표준 폴더 이동 후 원본 비표준 위치 휴지통 격리",
                            cert.CommonName,
                            repairRes.TraceId,
                            repairRes.OidVerificationLog,
                            cert.DirectoryPath,
                            "SafetyTrash",
                            $"격리항목={trashRes.Items.Count}건");
                        _lastDeletedBatch.Clear();
                        foreach (var qItem in trashRes.Items)
                        {
                            _lastDeletedBatch.Add(_backupService.ToUiTrashItem(qItem));
                        }
                        CanUndo = _lastDeletedBatch.Count > 0;
                    }
                    else
                    {
                        ActivityLogService.Instance.LogRepairAudit(
                            LogLevel.WARN,
                            "단건 표준 폴더 이동 후 원본 비표준 위치 격리 실패",
                            cert.CommonName,
                            repairRes.TraceId,
                            repairRes.OidVerificationLog,
                            cert.DirectoryPath,
                            "SafetyTrash",
                            trashRes.Message);
                        UserFriendlyMessageHelper.ShowWarning(
                            $"표준 폴더({repairRes.RepairedPath})로 복사는 완료되었으나, 기존 비표준 원본을 휴지통으로 옮기지 못했습니다.\n\n사유: {trashRes.Message}",
                            "원본 정리 일부 실패 안내",
                            trashRes.Failures.FirstOrDefault()?.ActionTip ?? "• 기존 폴더를 사용 중인 프로그램이나 탐색기 창을 닫은 뒤 필요하면 수동으로 정리해 주세요.");
                    }
                }

                await RefreshAllCertificatesCompleteAsync();
                RefreshTrash();
                UpdateDriveCertificateCounts();
                StatusMessage = $"[{cert.CommonName}] 표준 폴더로 안전 이동 완료 ({repairRes.RepairedPath}).";
                string toastExtra = repairRes.ArchivedConflictCount > 0
                    ? $" · 충돌 백업 {repairRes.ArchivedConflictCount}건"
                    : (repairRes.IdenticalSkippedCount > 0 ? $" · 동일 파일 생략 {repairRes.IdenticalSkippedCount}건" : string.Empty);
                ShowToast($"📁 [{cert.CommonName}] 표준 폴더 이동 완료 (SHA-256 검증됨{toastExtra})");
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "표준 폴더로 인증서 이동");
            }
        }

        private static string ComputeDerSha256Safe(string? derPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(derPath) || !File.Exists(derPath)) return string.Empty;
                using var sha = System.Security.Cryptography.SHA256.Create();
                using var stream = File.OpenRead(derPath);
                var hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "");
            }
            catch
            {
                return string.Empty;
            }
        }

        public void DeleteSingleCertificate() => DeleteCertificateWithConfirm(SelectedCertificate);

        public void DeleteCertificateWithConfirm(CertificateItem? cert)
        {
            if (cert == null) return;

            string reasonLine = cert.IsCustomPath
                ? $"\n• 위치 진단: {cert.LocationIssueTitle}"
                : string.Empty;

            var confirm = ShowOwnedMessageBox(
                $"[{cert.CommonName}] 인증서를 휴지통으로 옮기시겠습니까?{reasonLine}\n(휴지통에서 언제든 원래 위치로 복원 가능)",
                "인증서 삭제 확인",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                string reason = cert.IsCustomPath ? "위치 오류·비표준 폴더 인증서 삭제 정리" : "사용자 단건 삭제";
                var batchResult = _backupService.MoveBatchToTrash(new[] { cert }, reason);
                if (!batchResult.IsSuccess)
                {
                    var firstFail = batchResult.Failures.FirstOrDefault();
                    string tip = firstFail != null && !string.IsNullOrWhiteSpace(firstFail.ActionTip)
                        ? $"• {firstFail.ActionTip}"
                        : "• 인증서 파일을 사용 중인 프로그램이나 탐색기 창을 닫고 다시 시도해 주세요.";

                    UserFriendlyMessageHelper.ShowErrorText(batchResult.Message, "인증서 삭제 오류", tip);
                    return;
                }

                _lastDeletedBatch.Clear();
                foreach (var qItem in batchResult.Items)
                {
                    _lastDeletedBatch.Add(_backupService.ToUiTrashItem(qItem));
                }

                _allCertificates.Remove(cert);
                if (SelectedCertificate == cert)
                {
                    SelectedCertificate = null;
                }
                ApplyFilter();
                UpdateCounts();
                RefreshTrash();
                UpdateDriveCertificateCounts();
                CanUndo = _lastDeletedBatch.Count > 0;

                StatusMessage = $"[{cert.CommonName}] 인증서가 휴지통으로 이동됨 (실행 취소 가능).";
                ShowToast($"🗑️ [{cert.CommonName}] 휴지통으로 이동 완료");

                ActivityLogService.Instance.Log(
                    LogCategory.DELETE,
                    LogLevel.WARN,
                    cert.IsCustomPath ? "위치 오류 인증서 휴지통 삭제" : "인증서 단건 휴지통 삭제",
                    $"{cert.CommonName} ({cert.DirectoryPath})",
                    cert.DirectoryPath,
                    "Trash",
                    1);
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "인증서 삭제 및 휴지통 격리");
            }
        }

        private void CleanExpired()
        {
            try
            {
                var expired = _allCertificates.Where(x => x.Status == ExpiryStatus.Expired).ToList();
                if (!expired.Any())
                {
                    ShowOwnedMessageBox("현재 시스템에 만료된 인증서가 없습니다.", "알림", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var dialog = new Views.ExpiredCleanupDialog(expired);
                if (Application.Current?.MainWindow != null && Application.Current.MainWindow.IsVisible)
                {
                    dialog.Owner = Application.Current.MainWindow;
                }

                if (dialog.ShowDialog() != true)
                {
                    RestoreFilteredIndices();
                    return;
                }

                var targets = dialog.SelectedCertificates?.Where(c => c != null).ToList();
                if (targets == null || !targets.Any())
                {
                    RestoreFilteredIndices();
                    return;
                }

                var batchResult = _backupService.MoveBatchToTrash(targets, $"만료 인증서 안전 정리 ({dialog.SelectedMediumName})");
                if (!batchResult.IsSuccess)
                {
                    RestoreFilteredIndices();
                    var firstFail = batchResult.Failures.FirstOrDefault();
                    string tip = firstFail != null && !string.IsNullOrWhiteSpace(firstFail.ActionTip)
                        ? $"• {firstFail.ActionTip}"
                        : "• USB 연결 상태 및 쓰기 금지 여부를 확인한 뒤 다시 시도해 주세요.";

                    ActivityLogService.Instance.Log(
                        LogCategory.DELETE,
                        LogLevel.ERROR,
                        "만료 인증서 정리 실패" + (batchResult.RolledBack ? " (자동 롤백)" : ""),
                        batchResult.Message,
                        "Certificates",
                        "Trash",
                        batchResult.RequestedCount);

                    UserFriendlyMessageHelper.ShowErrorText(
                        batchResult.Message,
                        "만료 인증서 안전 정리 오류",
                        tip);
                    return;
                }

                _lastDeletedBatch.Clear();
                foreach (var qItem in batchResult.Items)
                {
                    _lastDeletedBatch.Add(_backupService.ToUiTrashItem(qItem));
                }

                foreach (var cert in targets)
                {
                    _allCertificates.Remove(cert);
                    if (ReferenceEquals(SelectedCertificate, cert))
                    {
                        SelectedCertificate = null;
                    }
                }

                int count = batchResult.SucceededCount;
                ApplyFilter();
                UpdateCounts();
                RefreshTrash();
                UpdateDriveCertificateCounts();
                CanUndo = _lastDeletedBatch.Count > 0;
                StatusMessage = $"[{dialog.SelectedMediumName}] 만료 인증서 {count}개 정리 완료 (휴지통 격리 보관).";

                ActivityLogService.Instance.Log(
                    LogCategory.DELETE,
                    LogLevel.INFO,
                    "만료 인증서 안전 정리",
                    $"[{dialog.SelectedMediumName}] {count}개 만료 인증서 휴지통 격리",
                    "Certificates",
                    "Trash",
                    count);
            }
            catch (Exception ex)
            {
                RestoreFilteredIndices();
                UserFriendlyMessageHelper.ShowError(ex, "만료된 인증서 안전 정리");
            }
        }

        private void RestoreFilteredIndices()
        {
            for (int i = 0; i < _filteredCertificates.Count; i++)
            {
                _filteredCertificates[i].IndexNumber = i + 1;
            }
        }

        private void UndoDelete()
        {
            if (!_lastDeletedBatch.Any()) return;

            try
            {
                var snapshot = _lastDeletedBatch.ToList();
                var restoreBatch = _backupService.RestoreBatchFromTrash(snapshot);

                var succeededIds = new HashSet<string>(
                    restoreBatch.Results.Where(r => r.IsSuccess).Select(r => r.TrashId),
                    StringComparer.OrdinalIgnoreCase);

                _lastDeletedBatch.RemoveAll(item => item != null && succeededIds.Contains(item.Id));
                CanUndo = _lastDeletedBatch.Count > 0;

                if (restoreBatch.SucceededCount > 0)
                {
                    StatusMessage = restoreBatch.ArchivedConflictCount > 0
                        ? $"삭제된 인증서 {restoreBatch.SucceededCount}개 복원 완료 (충돌 기존 파일 {restoreBatch.ArchivedConflictCount}건 안전 백업)."
                        : $"삭제된 인증서 {restoreBatch.SucceededCount}개 복원 완료.";

                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.SUCCESS,
                        "삭제 실행 취소(되돌리기)",
                        restoreBatch.Message,
                        "Trash",
                        "Certificates",
                        restoreBatch.SucceededCount);

                    _ = RefreshCertificatesAsync();
                    RefreshTrash();
                }

                if (restoreBatch.FailedCount > 0)
                {
                    var failLines = restoreBatch.Results
                        .Where(r => !r.IsSuccess)
                        .Take(5)
                        .Select(r => $"• [{r.CertCommonName}] {r.Message}" + (string.IsNullOrWhiteSpace(r.ActionTip) ? "" : $" ({r.ActionTip})"))
                        .ToList();

                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.ERROR,
                        "삭제 실행 취소 일부/전체 실패",
                        string.Join(" | ", failLines),
                        "Trash",
                        "Certificates",
                        restoreBatch.FailedCount);

                    UserFriendlyMessageHelper.ShowErrorText(
                        $"{restoreBatch.Message}\n\n" + string.Join("\n", failLines),
                        "삭제 실행 취소(되돌리기) 오류",
                        "• 복원되지 않은 인증서는 휴지통에 안전하게 유지됩니다. USB 연결 상태나 폴더 쓰기 권한 확인 후 휴지통에서 다시 복원해 주세요.");
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "삭제 실행 취소(되돌리기)");
            }
        }

        private void SelectAll(bool? select)
        {
            bool val = select ?? true;
            foreach (var c in _filteredCertificates)
            {
                c.IsSelected = val;
            }
            OnPropertyChanged(nameof(SelectedCertificatesCount));
            OnPropertyChanged(nameof(HasCheckedCertificates));
            (BackupSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
            (DeleteSelectedCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }

        private void ExecuteRestartToApplyStagedUpdate()
        {
            if (_stagedUpdateInfo == null || string.IsNullOrWhiteSpace(_stagedUpdateFilePath) || !File.Exists(_stagedUpdateFilePath))
            {
                UserFriendlyMessageHelper.ShowInfo("설치할 다운로드 완료 패키지를 찾을 수 없습니다. 다시 업데이트를 확인해 주세요.", "셀프 업데이트");
                StagedUpdateInfo = null;
                StagedUpdateFilePath = null;
                return;
            }

            var confirm = MessageBox.Show(
                Application.Current?.MainWindow,
                $"새 버전(v{_stagedUpdateInfo.LatestVersion})을 지금 설치하고 앱을 다시 시작할까요?\n\n" +
                $"• 현재 버전: v{_stagedUpdateInfo.CurrentVersion}\n" +
                $"• 무결성 확인: {(StagedUpdateShaVerified ? "SHA-256 검증 완료" : "기본 형식 확인 완료")}",
                "새 버전 재시작 설치",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (confirm != MessageBoxResult.Yes) return;

            StatusMessage = $"새 버전(v{_stagedUpdateInfo.LatestVersion}) 설치 준비 중...";
            var applyRes = UpdateCheckerService.ApplyDownloadedPackageAndPrepareRestart(
                _stagedUpdateInfo,
                _stagedUpdateFilePath,
                StagedUpdateShaVerified);

            if (applyRes.Success && applyRes.ShouldShutdownForInstall)
            {
                ActivityLogService.Instance.Log(
                    LogCategory.SECURITY,
                    LogLevel.SUCCESS,
                    $"셀프 업데이트 재시작 설치 실행 (v{_stagedUpdateInfo.LatestVersion})",
                    applyRes.Message,
                    "SelfUpdate",
                    "ApplyStaged",
                    1);
                Application.Current?.Shutdown();
            }
            else
            {
                ActivityLogService.Instance.Log(
                    LogCategory.SECURITY,
                    LogLevel.WARN,
                    "셀프 업데이트 재시작 설치 실패",
                    applyRes.Message,
                    "SelfUpdate",
                    "ApplyStagedFailed",
                    1);
                MessageBox.Show(
                    Application.Current?.MainWindow,
                    applyRes.Message,
                    "자동 업데이트 오류",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        public async Task<bool> CheckForAppUpdatesAsync(bool isSilentWhenUpToDate = false, bool allowSilentBackgroundDownload = false)
        {
            if (IsUpdateCheckRunning) return false;
            DispatchSafe(() => IsUpdateCheckRunning = true);
            _didShowUpdateDialogLastCheck = false;

            if (!isSilentWhenUpToDate)
            {
                DispatchSafe(() => StatusMessage = "최신 버전 확인 중...");
            }

            try
            {
                var info = await UpdateCheckerService.CheckForUpdatesAsync();
                SettingsService.Instance.LastUpdateCheckTimeUtc = DateTime.UtcNow;
                DispatchSafe(() => OnPropertyChanged(nameof(LastUpdateCheckDisplay)));

                if (info.HasUpdate)
                {
                    // 이미 동일 버전 패키지가 다운로드·스테이징되어 있는 경우
                    if (!isSilentWhenUpToDate &&
                        _stagedUpdateInfo != null &&
                        string.Equals(_stagedUpdateInfo.LatestVersion, info.LatestVersion, StringComparison.OrdinalIgnoreCase) &&
                        HasStagedUpdateReady)
                    {
                        _didShowUpdateDialogLastCheck = true;
                        await DispatchSafeAsync(() =>
                        {
                            _isStagedUpdateBannerDismissed = false;
                            OnPropertyChanged(nameof(HasStagedUpdate));
                            ExecuteRestartToApplyStagedUpdate();
                        });
                        return true;
                    }

                    // 백그라운드 무음 다운로드 후 재시작 배지 안내 모드
                    if (isSilentWhenUpToDate && allowSilentBackgroundDownload)
                    {
                        DispatchSafe(() => StatusMessage = $"새 버전(v{info.LatestVersion}) 백그라운드 다운로드 중...");
                        var dlRes = await UpdateCheckerService.DownloadPackageOnlyAsync(info);
                        if (dlRes.Success && !string.IsNullOrWhiteSpace(dlRes.DownloadedFilePath))
                        {
                            DispatchSafe(() =>
                            {
                                _isStagedUpdateBannerDismissed = false;
                                StagedUpdateShaVerified = dlRes.Sha256Verified;
                                StagedUpdateFilePath = dlRes.DownloadedFilePath;
                                StagedUpdateInfo = info;
                                StatusMessage = $"새 버전(v{info.LatestVersion}) 설치 준비 완료 (재시작 대기)";
                                ShowToast($"🚀 새 버전 v{info.LatestVersion} 다운로드 완료 — 상단 배지에서 재시작해 설치하세요.");
                            });
                            ActivityLogService.Instance.Log(
                                LogCategory.SECURITY,
                                LogLevel.INFO,
                                $"새 버전 백그라운드 다운로드 완료 (v{info.LatestVersion})",
                                dlRes.Sha256Verified ? "SHA-256 무결성 검증 통과 · 재시작 대기 중" : "기본 형식 검증 통과 · 재시작 대기 중",
                                "SelfUpdate",
                                "BackgroundStaged",
                                1);
                            return true;
                        }

                        ActivityLogService.Instance.Log(
                            LogCategory.SECURITY,
                            LogLevel.WARN,
                            $"새 버전 백그라운드 다운로드 실패 (v{info.LatestVersion})",
                            dlRes.Message,
                            "SelfUpdate",
                            "BackgroundDownloadFailed",
                            1);
                    }

                    DispatchSafe(() => StatusMessage = $"새 버전(v{info.LatestVersion}) 감지됨");

                    bool runFallbackSelfUpdate = false;
                    _didShowUpdateDialogLastCheck = true;
                    await DispatchSafeAsync(() =>
                    {
                        try
                        {
                            var dialog = new KCertManager.Wpf.Views.UpdateNotificationDialog(info)
                            {
                                Owner = Application.Current?.MainWindow
                            };
                            dialog.ShowDialog();
                        }
                        catch
                        {
                            // Fallback if dialog creation fails: execute silent self-update directly without opening GitHub
                            var res = ShowOwnedMessageBox(
                                $"새 버전(v{info.LatestVersion})이 있습니다. (현재: v{info.CurrentVersion})\n\n확인 시 앱에서 바로 다운받아 자동 설치합니다.",
                                "새 버전 업데이트",
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Information);

                            runFallbackSelfUpdate = res == MessageBoxResult.Yes;
                        }
                    });

                    if (runFallbackSelfUpdate)
                    {
                        DispatchSafe(() => StatusMessage = $"새 버전(v{info.LatestVersion}) 다운로드 및 설치 중...");
                        var selfRes = await UpdateCheckerService.DownloadAndInstallAsync(info);
                        if (selfRes.Success && selfRes.ShouldShutdownForInstall)
                        {
                            await DispatchSafeAsync(() => Application.Current?.Shutdown());
                        }
                        else if (!selfRes.Success)
                        {
                            await DispatchSafeAsync(() =>
                                ShowOwnedMessageBox(selfRes.Message, "자동 업데이트 오류", MessageBoxButton.OK, MessageBoxImage.Warning));
                        }
                    }
                    return true;
                }
                else
                {
                    if (!isSilentWhenUpToDate)
                    {
                        DispatchSafe(() => StatusMessage = $"현재 버전(v{info.CurrentVersion})이 최신 버전입니다.");
                        await DispatchSafeAsync(() =>
                        {
                            ShowOwnedMessageBox(
                                $"현재 최신 버전(v{info.CurrentVersion})을 사용 중입니다.",
                                "업데이트 확인",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        });
                    }
                    else
                    {
                        DispatchSafe(() => StatusMessage = "준비 완료 (최신 버전 확인됨)");
                    }
                    return false;
                }
            }
            catch (Exception ex)
            {
                if (!isSilentWhenUpToDate)
                {
                    DispatchSafe(() => StatusMessage = "업데이트 확인 실패");
                    await DispatchSafeAsync(() =>
                    {
                        ShowOwnedMessageBox($"업데이트 확인 중 오류가 발생했습니다:\n{ex.Message}", "업데이트 확인", MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
                }
                return false;
            }
            finally
            {
                DispatchSafe(() => IsUpdateCheckRunning = false);
            }
        }

        public void Dispose()
        {
            try
            {
                _scanCts?.Cancel();
                _scanCts?.Dispose();
                _scanCts = null;
                _toastCts?.Cancel();
                _toastCts?.Dispose();
                _toastCts = null;
                _driveWatcher.Dispose();
            }
            catch { }
        }

        private void UpdateBackupHistoryIndices()
        {
            if (_backupHistory == null) return;
            for (int i = 0; i < _backupHistory.Count; i++)
            {
                _backupHistory[i].IndexNumber = i + 1;
            }
        }

        #endregion
    }
}
