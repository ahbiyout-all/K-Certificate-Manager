using System;
using System.IO;
using System.Text.Json;
using KCert.Core.Discovery;
using KCertManager.Wpf.Models;

namespace KCertManager.Wpf.Services
{
    public class AppSettingsData
    {
        public bool IsSoundEnabled { get; set; } = true;
        public int SoundVolume { get; set; } = 40;
        public bool ShowHeaderSoundBar { get; set; } = false;
        public bool DontShowStartupWorkflowAgain { get; set; } = false;
        public string Theme { get; set; } = "dark";
        public bool IsSimpleMode { get; set; } = true;
        public bool ExcludeLocalLowGpkiScan { get; set; } = true;
        public bool AutoOpenUsbFolderOnComplete { get; set; } = false;
        public bool AutoCheckUpdatesOnStartup { get; set; } = true;
        public bool AutoDownloadUpdatesInBackground { get; set; } = true;
        public bool ShowMaintenanceReminderOnStartup { get; set; } = true;
        public int ExpiryWarningDays { get; set; } = 30;
        public bool KeepConflictBackupsOnEmptyTrash { get; set; } = true;
        public DateTime? LastUpdateCheckTimeUtc { get; set; }
    }

    public class SettingsService
    {
        private static readonly Lazy<SettingsService> _instance = new(() => new SettingsService());
        public static SettingsService Instance => _instance.Value;

        private readonly string _settingsFilePath;
        private readonly object _lock = new();
        private AppSettingsData _currentSettings;

        public AppSettingsData Settings => _currentSettings;

        public SettingsService()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appDir = Path.Combine(appData, "KCertManager");
            if (!Directory.Exists(appDir))
            {
                Directory.CreateDirectory(appDir);
            }
            _settingsFilePath = Path.Combine(appDir, "kcert_settings.json");
            _currentSettings = LoadSettings();
            _currentSettings.ExpiryWarningDays = Math.Clamp(_currentSettings.ExpiryWarningDays, 1, 365);
            CertLocationScanner.ExcludeLocalLowGpkiScan = _currentSettings.ExcludeLocalLowGpkiScan;
            CertificateItem.ExpiryWarningDays = _currentSettings.ExpiryWarningDays;
        }

        public AppSettingsData LoadSettings()
        {
            lock (_lock)
            {
                try
                {
                    if (File.Exists(_settingsFilePath))
                    {
                        var json = File.ReadAllText(_settingsFilePath);
                        var data = JsonSerializer.Deserialize<AppSettingsData>(json);
                        if (data != null)
                        {
                            return data;
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[SettingsService.LoadSettings Error] {ex.Message}");
                }
                return new AppSettingsData();
            }
        }

        public void SaveSettings(Action<AppSettingsData>? updateAction = null)
        {
            lock (_lock)
            {
                try
                {
                    updateAction?.Invoke(_currentSettings);
                    var json = JsonSerializer.Serialize(_currentSettings, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(_settingsFilePath, json);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[SettingsService.SaveSettings Error] {ex.Message}");
                }
            }
        }

        public bool DontShowStartupWorkflowAgain
        {
            get => _currentSettings.DontShowStartupWorkflowAgain;
            set
            {
                if (_currentSettings.DontShowStartupWorkflowAgain != value)
                {
                    _currentSettings.DontShowStartupWorkflowAgain = value;
                    SaveSettings();
                }
            }
        }

        public bool IsSoundEnabled
        {
            get => _currentSettings.IsSoundEnabled;
            set
            {
                if (_currentSettings.IsSoundEnabled != value)
                {
                    _currentSettings.IsSoundEnabled = value;
                    SaveSettings();
                }
            }
        }

        public int SoundVolume
        {
            get => _currentSettings.SoundVolume;
            set
            {
                if (_currentSettings.SoundVolume != value)
                {
                    _currentSettings.SoundVolume = value;
                    SaveSettings();
                }
            }
        }

        public bool ShowHeaderSoundBar
        {
            get => _currentSettings.ShowHeaderSoundBar;
            set
            {
                if (_currentSettings.ShowHeaderSoundBar != value)
                {
                    _currentSettings.ShowHeaderSoundBar = value;
                    SaveSettings();
                }
            }
        }

        public string Theme
        {
            get => _currentSettings.Theme;
            set
            {
                if (_currentSettings.Theme != value)
                {
                    _currentSettings.Theme = value;
                    SaveSettings();
                }
            }
        }

        public bool IsSimpleMode
        {
            get => _currentSettings.IsSimpleMode;
            set
            {
                if (_currentSettings.IsSimpleMode != value)
                {
                    _currentSettings.IsSimpleMode = value;
                    SaveSettings();
                }
            }
        }

        public bool ExcludeLocalLowGpkiScan
        {
            get => _currentSettings.ExcludeLocalLowGpkiScan;
            set
            {
                if (_currentSettings.ExcludeLocalLowGpkiScan != value)
                {
                    _currentSettings.ExcludeLocalLowGpkiScan = value;
                    CertLocationScanner.ExcludeLocalLowGpkiScan = value;
                    SaveSettings();
                }
            }
        }

        public bool AutoOpenUsbFolderOnComplete
        {
            get => _currentSettings.AutoOpenUsbFolderOnComplete;
            set
            {
                if (_currentSettings.AutoOpenUsbFolderOnComplete != value)
                {
                    _currentSettings.AutoOpenUsbFolderOnComplete = value;
                    SaveSettings();
                }
            }
        }

        public bool AutoCheckUpdatesOnStartup
        {
            get => _currentSettings.AutoCheckUpdatesOnStartup;
            set
            {
                if (_currentSettings.AutoCheckUpdatesOnStartup != value)
                {
                    _currentSettings.AutoCheckUpdatesOnStartup = value;
                    SaveSettings();
                }
            }
        }

        public bool AutoDownloadUpdatesInBackground
        {
            get => _currentSettings.AutoDownloadUpdatesInBackground;
            set
            {
                if (_currentSettings.AutoDownloadUpdatesInBackground != value)
                {
                    _currentSettings.AutoDownloadUpdatesInBackground = value;
                    SaveSettings();
                }
            }
        }

        public bool ShowMaintenanceReminderOnStartup
        {
            get => _currentSettings.ShowMaintenanceReminderOnStartup;
            set
            {
                if (_currentSettings.ShowMaintenanceReminderOnStartup != value)
                {
                    _currentSettings.ShowMaintenanceReminderOnStartup = value;
                    SaveSettings();
                }
            }
        }

        public int ExpiryWarningDays
        {
            get => _currentSettings.ExpiryWarningDays;
            set
            {
                int clamped = Math.Clamp(value, 1, 365);
                if (_currentSettings.ExpiryWarningDays != clamped)
                {
                    _currentSettings.ExpiryWarningDays = clamped;
                    CertificateItem.ExpiryWarningDays = clamped;
                    SaveSettings();
                }
            }
        }

        public bool KeepConflictBackupsOnEmptyTrash
        {
            get => _currentSettings.KeepConflictBackupsOnEmptyTrash;
            set
            {
                if (_currentSettings.KeepConflictBackupsOnEmptyTrash != value)
                {
                    _currentSettings.KeepConflictBackupsOnEmptyTrash = value;
                    SaveSettings();
                }
            }
        }

        public DateTime? LastUpdateCheckTimeUtc
        {
            get => _currentSettings.LastUpdateCheckTimeUtc;
            set
            {
                if (_currentSettings.LastUpdateCheckTimeUtc != value)
                {
                    _currentSettings.LastUpdateCheckTimeUtc = value;
                    SaveSettings();
                }
            }
        }
    }
}
