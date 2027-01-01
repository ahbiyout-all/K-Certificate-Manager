using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KCert.Core.Vault;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;

namespace KCertManager.Wpf.Views
{
    public partial class TrashDialog : Window
    {
        private bool _isInitializing = true;
        private bool _isUpdatingDateControls = false;
        private string _deletedTypeFilter = "ALL"; // ALL | CONFLICT | REGULAR
        private bool _isDeletedTabActive = true;
        private readonly CertificateBackupService _backupService = new();
        private ObservableCollection<TrashItem> _items = new();
        private List<TrashItem> _rawTrashList = new();
        private ObservableCollection<RestoredTrashItem> _restoredItems = new();
        private List<RestoredTrashItem> _rawRestoredList = new();

        public bool AnyItemRestored { get; private set; }

        public TrashDialog(bool openConflictBackupsOnly = false)
        {
            try
            {
                if (openConflictBackupsOnly)
                {
                    _deletedTypeFilter = "CONFLICT";
                }
                InitializeComponent();
                UpdateDeletedTypeFilterButtons();
                LoadTrashItems();
                LoadRestoredItems();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[TrashDialog Init Error] {ex.Message}");
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void LoadTrashItems()
        {
            _rawTrashList = _backupService.GetTrashItems() ?? new List<TrashItem>();
            ApplyDeletedFilter();
        }

        private static bool MatchesDateRange(DateTime localDateTime, DateTime? start, DateTime? end)
        {
            if (!start.HasValue && !end.HasValue) return true;
            DateTime itemDate = localDateTime.Date;
            DateTime? minDate = start?.Date;
            DateTime? maxDate = end?.Date;
            if (minDate.HasValue && maxDate.HasValue && minDate.Value > maxDate.Value)
            {
                (minDate, maxDate) = (maxDate, minDate);
            }
            if (minDate.HasValue && itemDate < minDate.Value) return false;
            if (maxDate.HasValue && itemDate > maxDate.Value) return false;
            return true;
        }

        private void ApplyDatePresetToPickers(int presetIndex, DatePicker? startPicker, DatePicker? endPicker)
        {
            if (startPicker == null || endPicker == null) return;
            _isUpdatingDateControls = true;
            try
            {
                DateTime today = DateTime.Today;
                switch (presetIndex)
                {
                    case 0: // 전체 기간
                        startPicker.SelectedDate = null;
                        endPicker.SelectedDate = null;
                        break;
                    case 1: // 오늘
                        startPicker.SelectedDate = today;
                        endPicker.SelectedDate = today;
                        break;
                    case 2: // 최근 7일
                        startPicker.SelectedDate = today.AddDays(-6);
                        endPicker.SelectedDate = today;
                        break;
                    case 3: // 최근 30일
                        startPicker.SelectedDate = today.AddDays(-29);
                        endPicker.SelectedDate = today;
                        break;
                    case 4: // 이번 달
                        startPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
                        endPicker.SelectedDate = today;
                        break;
                    case 5: // 직접 지정
                        if (!startPicker.SelectedDate.HasValue && !endPicker.SelectedDate.HasValue)
                        {
                            startPicker.SelectedDate = today;
                            endPicker.SelectedDate = today;
                        }
                        break;
                }
            }
            finally
            {
                _isUpdatingDateControls = false;
            }
        }

        private void UpdateDeletedTypeFilterButtons()
        {
            int total = _rawTrashList?.Count(x => x != null) ?? 0;
            int conflictCount = _rawTrashList?.Count(x => x != null && x.IsConflictBackup) ?? 0;
            int regularCount = total - conflictCount;

            if (BtnFilterAllDeleted != null)
            {
                BtnFilterAllDeleted.Content = $"전체 ({total})";
                if (TryFindResource(_deletedTypeFilter == "ALL" ? "PrimaryButton" : "SecondaryButton") is Style st)
                    BtnFilterAllDeleted.Style = st;
            }
            if (BtnFilterConflictBackups != null)
            {
                BtnFilterConflictBackups.Content = $"🛡️ 충돌 백업 ({conflictCount})";
                if (TryFindResource(_deletedTypeFilter == "CONFLICT" ? "PrimaryButton" : "SecondaryButton") is Style st)
                    BtnFilterConflictBackups.Style = st;
            }
            if (BtnFilterRegularDeleted != null)
            {
                BtnFilterRegularDeleted.Content = $"일반 삭제 ({regularCount})";
                if (TryFindResource(_deletedTypeFilter == "REGULAR" ? "PrimaryButton" : "SecondaryButton") is Style st)
                    BtnFilterRegularDeleted.Style = st;
            }
        }

        private void ApplyDeletedFilter()
        {
            _items.Clear();
            if (_rawTrashList == null) _rawTrashList = new List<TrashItem>();

            string search = TxtSearchDeleted?.Text?.Trim().ToLowerInvariant() ?? string.Empty;
            DateTime? startDate = DpDeletedStart?.SelectedDate;
            DateTime? endDate = DpDeletedEnd?.SelectedDate;
            bool hasDateFilter = startDate.HasValue || endDate.HasValue || (CmbDeletedDatePreset?.SelectedIndex ?? 0) != 0;
            bool hasTypeFilter = _deletedTypeFilter != "ALL";
            bool isFiltered = hasDateFilter || !string.IsNullOrEmpty(search) || hasTypeFilter;

            var filtered = _rawTrashList.Where(x => x != null).AsEnumerable();

            if (_deletedTypeFilter == "CONFLICT")
            {
                filtered = filtered.Where(x => x.IsConflictBackup);
            }
            else if (_deletedTypeFilter == "REGULAR")
            {
                filtered = filtered.Where(x => !x.IsConflictBackup);
            }

            if (!string.IsNullOrEmpty(search))
            {
                filtered = filtered.Where(x =>
                    (x.CertCommonName ?? "").ToLowerInvariant().Contains(search) ||
                    (x.IssuerName ?? "").ToLowerInvariant().Contains(search) ||
                    (x.OriginalDirectoryPath ?? "").ToLowerInvariant().Contains(search) ||
                    (x.DeleteReason ?? "").ToLowerInvariant().Contains(search));
            }

            if (startDate.HasValue || endDate.HasValue)
            {
                filtered = filtered.Where(x => MatchesDateRange(x.DeletedAt, startDate, endDate));
            }

            var list = filtered.ToList();
            var visibleSet = new HashSet<TrashItem>(list);
            foreach (var raw in _rawTrashList)
            {
                if (raw != null && !visibleSet.Contains(raw))
                {
                    raw.IsSelected = false;
                }
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null)
                {
                    list[i].IndexNumber = i + 1;
                    _items.Add(list[i]);
                }
            }

            if (GridTrash != null) GridTrash.ItemsSource = _items;
            if (BtnTabDeleted != null) BtnTabDeleted.Content = $"🗑️ 삭제된 항목 ({_rawTrashList.Count}건)";
            if (BtnClearDeletedFilter != null) BtnClearDeletedFilter.Visibility = isFiltered ? Visibility.Visible : Visibility.Collapsed;
            if (TxtDeletedFilterSummary != null)
            {
                TxtDeletedFilterSummary.Text = isFiltered ? $"필터 결과: {_items.Count} / {_rawTrashList.Count}건" : string.Empty;
            }
            if (TxtDeletedEmptyHint != null)
            {
                if (_isDeletedTabActive && _items.Count == 0)
                {
                    TxtDeletedEmptyHint.Text = _deletedTypeFilter == "CONFLICT"
                        ? "보관된 충돌 백업이 없습니다.\n기존 인증서를 백업 후 덮어쓰기하면 이곳에 자동으로 표시됩니다."
                        : (isFiltered ? "조건에 맞는 항목이 없습니다." : "휴지통이 비어 있습니다.");
                    TxtDeletedEmptyHint.Visibility = Visibility.Visible;
                }
                else
                {
                    TxtDeletedEmptyHint.Visibility = Visibility.Collapsed;
                }
            }
            UpdateDeletedTypeFilterButtons();
            UpdateFooterCount();
            UpdateSelectedState();
        }

        private void LoadRestoredItems()
        {
            _rawRestoredList = _backupService.GetRestoredTrashItems() ?? new List<RestoredTrashItem>();
            ApplyRestoredFilter();
            UpdateVaultDiagnosticsText();
        }

        private void ApplyRestoredFilter()
        {
            _restoredItems.Clear();
            if (_rawRestoredList == null) _rawRestoredList = new List<RestoredTrashItem>();

            string search = TxtSearchRestored?.Text?.Trim().ToLowerInvariant() ?? string.Empty;
            int catIdx = CmbRestoredCategory?.SelectedIndex ?? 0;
            DateTime? startDate = DpRestoredStart?.SelectedDate;
            DateTime? endDate = DpRestoredEnd?.SelectedDate;
            bool hasDateFilter = startDate.HasValue || endDate.HasValue || (CmbRestoredDatePreset?.SelectedIndex ?? 0) != 0;
            bool isFiltered = hasDateFilter || !string.IsNullOrEmpty(search) || catIdx != 0;

            var filtered = _rawRestoredList.Where(x => x != null).AsEnumerable();

            if (!string.IsNullOrEmpty(search))
            {
                filtered = filtered.Where(x => 
                    (x.CertCommonName ?? "").ToLowerInvariant().Contains(search) ||
                    (x.IssuerName ?? "").ToLowerInvariant().Contains(search) ||
                    (x.OriginalDirectoryPath ?? "").ToLowerInvariant().Contains(search) ||
                    (x.DeleteReason ?? "").ToLowerInvariant().Contains(search));
            }

            if (catIdx == 1) // NPKI
            {
                filtered = filtered.Where(x => x.Category.ToString().StartsWith("NPKI", StringComparison.OrdinalIgnoreCase));
            }
            else if (catIdx == 2) // GPKI
            {
                filtered = filtered.Where(x => x.Category.ToString().StartsWith("GPKI", StringComparison.OrdinalIgnoreCase));
            }
            else if (catIdx == 3) // EPKI
            {
                filtered = filtered.Where(x => x.Category.ToString().StartsWith("EPKI", StringComparison.OrdinalIgnoreCase));
            }

            if (startDate.HasValue || endDate.HasValue)
            {
                filtered = filtered.Where(x => MatchesDateRange(x.RestoredAt, startDate, endDate));
            }

            var list = filtered.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null)
                {
                    list[i].IndexNumber = i + 1;
                    _restoredItems.Add(list[i]);
                }
            }

            if (ListRestoredCards != null) ListRestoredCards.ItemsSource = _restoredItems;
            if (BtnTabRestored != null) BtnTabRestored.Content = $"🔄 복원된 항목 ({_rawRestoredList.Count}건)";
            if (BtnClearRestoredDateFilter != null) BtnClearRestoredDateFilter.Visibility = hasDateFilter ? Visibility.Visible : Visibility.Collapsed;
            if (TxtRestoredFilterSummary != null)
            {
                TxtRestoredFilterSummary.Text = isFiltered ? $"필터 결과: {_restoredItems.Count} / {_rawRestoredList.Count}건" : string.Empty;
            }
            UpdateFooterCount();
        }

        private void UpdateVaultDiagnosticsText()
        {
            try
            {
                if (TxtVaultDiagnostics != null)
                {
                    var status = _backupService.GetVaultSecurityStatus();
                    if (status != null)
                    {
                        string checksum = status.Sha256Checksum ?? string.Empty;
                        string hashSample = checksum.Length >= 16 
                            ? checksum.Substring(0, 16) + "..." 
                            : checksum;
                        TxtVaultDiagnostics.Text = $"보관 기록 크기: {status.FileSizeBytes:N0} 바이트 | 검사값(SHA-256): {hashSample} | {status.DiagnosticMessage}";
                    }
                }
            }
            catch { }
        }

        private void TxtSearchDeleted_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing) return;
            ApplyDeletedFilter();
        }

        private void CmbDeletedDatePreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _isUpdatingDateControls) return;
            ApplyDatePresetToPickers(CmbDeletedDatePreset?.SelectedIndex ?? 0, DpDeletedStart, DpDeletedEnd);
            ApplyDeletedFilter();
        }

        private void DpDeletedDate_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _isUpdatingDateControls) return;
            _isUpdatingDateControls = true;
            try
            {
                if (CmbDeletedDatePreset != null)
                {
                    bool hasAny = DpDeletedStart?.SelectedDate.HasValue == true || DpDeletedEnd?.SelectedDate.HasValue == true;
                    CmbDeletedDatePreset.SelectedIndex = hasAny ? 5 : 0;
                }
            }
            finally
            {
                _isUpdatingDateControls = false;
            }
            ApplyDeletedFilter();
        }

        private void BtnFilterAllDeleted_Click(object sender, RoutedEventArgs e)
        {
            _deletedTypeFilter = "ALL";
            ApplyDeletedFilter();
        }

        private void BtnFilterConflictBackups_Click(object sender, RoutedEventArgs e)
        {
            _deletedTypeFilter = "CONFLICT";
            ApplyDeletedFilter();
        }

        private void BtnFilterRegularDeleted_Click(object sender, RoutedEventArgs e)
        {
            _deletedTypeFilter = "REGULAR";
            ApplyDeletedFilter();
        }

        private void BtnClearDeletedFilter_Click(object sender, RoutedEventArgs e)
        {
            _isUpdatingDateControls = true;
            try
            {
                _deletedTypeFilter = "ALL";
                if (TxtSearchDeleted != null) TxtSearchDeleted.Text = string.Empty;
                if (CmbDeletedDatePreset != null) CmbDeletedDatePreset.SelectedIndex = 0;
                if (DpDeletedStart != null) DpDeletedStart.SelectedDate = null;
                if (DpDeletedEnd != null) DpDeletedEnd.SelectedDate = null;
            }
            finally
            {
                _isUpdatingDateControls = false;
            }
            ApplyDeletedFilter();
        }

        private void TxtSearchRestored_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing) return;
            ApplyRestoredFilter();
        }

        private void CmbRestoredCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing) return;
            ApplyRestoredFilter();
        }

        private void CmbRestoredDatePreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _isUpdatingDateControls) return;
            ApplyDatePresetToPickers(CmbRestoredDatePreset?.SelectedIndex ?? 0, DpRestoredStart, DpRestoredEnd);
            ApplyRestoredFilter();
        }

        private void DpRestoredDate_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _isUpdatingDateControls) return;
            _isUpdatingDateControls = true;
            try
            {
                if (CmbRestoredDatePreset != null)
                {
                    bool hasAny = DpRestoredStart?.SelectedDate.HasValue == true || DpRestoredEnd?.SelectedDate.HasValue == true;
                    CmbRestoredDatePreset.SelectedIndex = hasAny ? 5 : 0;
                }
            }
            finally
            {
                _isUpdatingDateControls = false;
            }
            ApplyRestoredFilter();
        }

        private void BtnClearRestoredDateFilter_Click(object sender, RoutedEventArgs e)
        {
            _isUpdatingDateControls = true;
            try
            {
                if (CmbRestoredDatePreset != null) CmbRestoredDatePreset.SelectedIndex = 0;
                if (DpRestoredStart != null) DpRestoredStart.SelectedDate = null;
                if (DpRestoredEnd != null) DpRestoredEnd.SelectedDate = null;
            }
            finally
            {
                _isUpdatingDateControls = false;
            }
            ApplyRestoredFilter();
        }

        private void BtnVaultSelfTest_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var status = _backupService.GetVaultSecurityStatus();
                string lastModifiedText = (status.FileSizeBytes > 0 && status.LastModifiedUtc != default)
                    ? status.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
                    : "신규 (기록 없음)";
                string details = 
                    $"• 암호화 방식: {status.EncryptionAlgorithm}\n" +
                    $"• 기록 파일 위치: {status.ManifestFilePath}\n" +
                    $"• 파일 크기: {status.FileSizeBytes:N0} 바이트\n" +
                    $"• 마지막 저장 시각: {lastModifiedText}\n" +
                    $"• 파일 검사값 (SHA-256): {status.Sha256Checksum}\n" +
                    $"• 보관된 복원 기록: {status.TotalItemsCount}건\n" +
                    $"• 보안 점검 결과: {(status.IsSelfTestPassed ? "✓ 파일 손상 검사 통과" : "⚠️ 점검 필요")}\n\n" +
                    $"안내: 복원 기록은 Windows 사용자 암호화(DPAPI) + AES-256으로 이중 보호되어 다른 사람이나 외부 프로그램이 열어볼 수 없습니다.";

                UserFriendlyMessageHelper.ShowInfo(details, "암호화 보관함 보안 점검 결과", this);
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "보관함 보안 점검 오류", this);
            }
        }

        private void BtnExportVaultBackup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_rawRestoredList.Count == 0)
                {
                    UserFriendlyMessageHelper.ShowInfo("내보낼 복원 기록이 없습니다.", "안내", this);
                    return;
                }

                var sfd = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = $"protected_vault_backup_{DateTime.Now:yyyyMMdd_HHmmss}.dat",
                    Filter = "암호화 보관함 백업 파일 (*.dat)|*.dat|모든 파일 (*.*)|*.*",
                    Title = "암호화 백업 파일(.dat) 내보내기"
                };

                if (sfd.ShowDialog(this) == true)
                {
                    var (success, msg) = _backupService.ExportVaultBackup(sfd.FileName);
                    if (success)
                    {
                        UserFriendlyMessageHelper.ShowInfo(msg, "백업 내보내기 완료", this);
                    }
                    else
                    {
                        UserFriendlyMessageHelper.ShowErrorText(msg, "내보내기 실패", "• 파일 쓰기 권한이 있는 폴더를 선택해 주세요.", this);
                    }
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "백업 내보내기 오류", this);
            }
        }

        private void BtnOpenVaultFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string archivesDir = _backupService.GetRestoredArchivesDir();
                if (!System.IO.Directory.Exists(archivesDir))
                {
                    var di = System.IO.Directory.CreateDirectory(archivesDir);
                    try { di.Attributes |= System.IO.FileAttributes.Hidden; } catch { }
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{archivesDir}\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowErrorText($"보관 폴더를 여는 중 오류가 발생했습니다: {ex.Message}", "폴더 열기 실패", "• 파일 탐색기 권한을 확인해 주세요.", this);
            }
        }

        private void BtnOpenItemVaultFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is RestoredTrashItem item)
            {
                try
                {
                    string targetPath = item.EncryptedZipPath;
                    if (System.IO.File.Exists(targetPath))
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = $"/select,\"{targetPath}\"",
                            UseShellExecute = true
                        });
                    }
                    else
                    {
                        string archivesDir = _backupService.GetRestoredArchivesDir();
                        if (System.IO.Directory.Exists(archivesDir))
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = "explorer.exe",
                                Arguments = $"\"{archivesDir}\"",
                                UseShellExecute = true
                            });
                        }
                        else
                        {
                            UserFriendlyMessageHelper.ShowInfo("암호화 백업 파일이 아직 생성되지 않았습니다.", "안내", this);
                        }
                    }
                }
                catch (Exception ex)
                {
                    UserFriendlyMessageHelper.ShowErrorText($"보관 폴더를 여는 중 오류가 발생했습니다: {ex.Message}", "폴더 열기 실패", "• 파일 탐색기 권한을 확인해 주세요.", this);
                }
            }
        }

        private void BtnVerifyArchive_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is RestoredTrashItem item)
            {
                try
                {
                    string zipPath = item.EncryptedZipPath;
                    string trashId = !string.IsNullOrEmpty(item.TrashId) ? item.TrashId : item.Id;

                    if (string.IsNullOrEmpty(zipPath) || !System.IO.File.Exists(zipPath))
                    {
                        UserFriendlyMessageHelper.ShowErrorText(
                            $"암호화 백업 파일이 없습니다.\n({zipPath})",
                            "파일 없음",
                            "• '보안 점검'을 실행해 보관 파일을 다시 확인해 주세요.",
                            this);
                        return;
                    }

                    var (isValid, message, metadata, fileSize, sha256) = _backupService.VerifyRestoredVaultArchive(zipPath, trashId);
                    if (isValid)
                    {
                        string details = 
                            $"[🔒 AES-256 암호화 백업 검사 통과]\n" +
                            $"• 인증서 소유자명: {item.CertCommonName}\n" +
                            $"• 암호화 백업 파일: {System.IO.Path.GetFileName(zipPath)}\n" +
                            $"• 저장 폴더: {System.IO.Path.GetDirectoryName(zipPath)}\n" +
                            $"• 파일 크기: {fileSize:N0} 바이트 ({item.FormattedCompressedSize})\n" +
                            $"• 파일 검사값 (SHA-256): {sha256}\n" +
                            $"• 암호화 방식: Windows 사용자 암호화(DPAPI) + AES-256\n" +
                            $"• 검사 결과: {message}\n\n" +
                            $"안내: 이 파일은 이중 암호화로 보호되어 임의로 열어볼 수 없습니다.";

                        UserFriendlyMessageHelper.ShowInfo(details, "✓ 암호화 백업 파일 검사 완료", this);
                    }
                    else
                    {
                        UserFriendlyMessageHelper.ShowErrorText(
                            $"파일 검사 경고: {message}",
                            "파일 검사 실패",
                            "• 보관 파일이 손상되었거나 암호화 키가 일치하지 않습니다.",
                            this);
                    }
                }
                catch (Exception ex)
                {
                    UserFriendlyMessageHelper.ShowError(ex, "파일 손상 여부 검사 중 오류", this);
                }
            }
        }

        private void BtnShowProof_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is RestoredTrashItem item)
            {
                string proofDetails = 
                    $"[인증서 기본 정보]\n" +
                    $"• 소유자명: {item.CertCommonName}\n" +
                    $"• 발급기관: {item.IssuerName}\n" +
                    $"• 구분: {item.Category}\n" +
                    $"• 만료일: {item.NotAfter:yyyy-MM-dd}\n\n" +
                    $"[복원 및 파일 손상 검사 기록]\n" +
                    $"• 복원 완료 시각: {item.RestoredAt:yyyy-MM-dd HH:mm:ss}\n" +
                    $"• 이전 삭제 사유: {item.DeleteReason}\n" +
                    $"• 복구 전 검사: {item.IntegrityBefore}\n" +
                    $"• 복구 후 검사: {item.IntegrityAfter}\n\n" +
                    $"[암호화 보관 정보]\n" +
                    $"• 암호화 백업 파일: {item.EncryptedZipPath}\n" +
                    $"• 압축 파일 크기: {item.FormattedCompressedSize}\n" +
                    $"• 복원된 위치: {item.OriginalDirectoryPath}\n" +
                    $"• 보호 방식: Windows 사용자 암호화(DPAPI) + AES-256\n" +
                    $"• 검사 상태: {item.StatusBadge}";

                UserFriendlyMessageHelper.ShowInfo(proofDetails, "🔒 복원 파일 검사 기록", this);
            }
        }

        private void UpdateFooterCount()
        {
            if (TxtTrashCount != null)
            {
                int conflictCount = _rawTrashList?.Count(x => x != null && x.IsConflictBackup) ?? 0;
                TxtTrashCount.Text = conflictCount > 0
                    ? $"휴지통: {_rawTrashList?.Count ?? 0}개 (충돌 백업 {conflictCount}건) | 복원 보관함: {_rawRestoredList?.Count ?? 0}개"
                    : $"휴지통: {_rawTrashList?.Count ?? 0}개 | 복원 보관함: {_rawRestoredList?.Count ?? 0}개";
            }
        }

        private void BtnTabDeleted_Click(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _isDeletedTabActive = true;
            if (BtnTabDeleted != null && TryFindResource("PrimaryButton") is Style s1) BtnTabDeleted.Style = s1;
            if (BtnTabRestored != null && TryFindResource("SecondaryButton") is Style s2) BtnTabRestored.Style = s2;

            if (PanelDeletedToolbar != null) PanelDeletedToolbar.Visibility = Visibility.Visible;
            if (PanelDeletedContent != null) PanelDeletedContent.Visibility = Visibility.Visible;

            if (PanelRestoredToolbar != null) PanelRestoredToolbar.Visibility = Visibility.Collapsed;
            if (PanelRestoredContent != null) PanelRestoredContent.Visibility = Visibility.Collapsed;
            LoadTrashItems();
        }

        private void BtnTabRestored_Click(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _isDeletedTabActive = false;
            if (BtnTabDeleted != null && TryFindResource("SecondaryButton") is Style s1) BtnTabDeleted.Style = s1;
            if (BtnTabRestored != null && TryFindResource("PrimaryButton") is Style s2) BtnTabRestored.Style = s2;

            if (PanelDeletedToolbar != null) PanelDeletedToolbar.Visibility = Visibility.Collapsed;
            if (PanelDeletedContent != null) PanelDeletedContent.Visibility = Visibility.Collapsed;
            if (TxtDeletedEmptyHint != null) TxtDeletedEmptyHint.Visibility = Visibility.Collapsed;

            if (PanelRestoredToolbar != null) PanelRestoredToolbar.Visibility = Visibility.Visible;
            if (PanelRestoredContent != null) PanelRestoredContent.Visibility = Visibility.Visible;
            LoadRestoredItems();
            UpdateVaultDiagnosticsText();
        }

        private void BtnClearRestored_Click(object sender, RoutedEventArgs e)
        {
            if (_rawRestoredList.Count == 0)
            {
                UserFriendlyMessageHelper.ShowInfo("복원 기록이 이미 비어 있습니다.", "안내", this);
                return;
            }

            var confirm = MessageBox.Show(
                this,
                "복원된 인증서 기록을 모두 지우시겠습니까?",
                "복원 기록 전체 비우기 확인",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == MessageBoxResult.Yes)
            {
                _backupService.ClearRestoredTrashHistory();
                LoadRestoredItems();
                UserFriendlyMessageHelper.ShowInfo("복원 기록을 모두 비웠습니다.", "비우기 완료", this);
            }
        }

        private void BtnDeleteRestoredItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is RestoredTrashItem item)
            {
                if (_backupService.DeleteRestoredTrashItem(item.Id))
                {
                    LoadRestoredItems();
                }
            }
        }

        private void BtnRestoreRestoredToUsb_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is RestoredTrashItem item)
            {
                var targetDrives = UsbDriveWatcher.GetAvailableDrives().Where(d => d.IsReady && (d.IsRemovable || string.Equals(d.BusType, "USB", StringComparison.OrdinalIgnoreCase))).ToList();
                if (!targetDrives.Any())
                {
                    UserFriendlyMessageHelper.ShowErrorText(
                        "연결된 USB 메모리가 없습니다.",
                        "USB 복구 안내",
                        "• 안전을 위해 USB 메모리로만 복원할 수 있습니다.\n• USB 메모리를 PC에 연결한 뒤 다시 시도해 주세요.",
                        this);
                    return;
                }

                var usbDrive = targetDrives[0];
                if (targetDrives.Count > 1)
                {
                    var previewCert = new CertificateItem
                    {
                        CommonName = string.IsNullOrWhiteSpace(item.CertCommonName) ? "공동인증서" : item.CertCommonName,
                        IssuerName = item.IssuerName,
                        Category = item.Category,
                        NotAfter = item.NotAfter,
                        DirectoryPath = item.OriginalDirectoryPath,
                        DerFilePath = item.OriginalDerFilePath
                    };

                    var picker = new TargetDrivePickerDialog(
                        new List<CertificateItem> { previewCert },
                        targetDrives,
                        preferredDriveName: null,
                        usbOnlyRestoreMode: true)
                    {
                        Owner = this
                    };

                    if (picker.ShowDialog() != true || picker.SelectedDrive == null)
                    {
                        return;
                    }

                    usbDrive = picker.SelectedDrive;
                }

                string subFolder = item.Category.ToString().StartsWith("GPKI") ? "GPKI" : item.Category.ToString().StartsWith("EPKI") ? "EPKI" : "NPKI";
                string safeCommonName = KCert.Core.Common.CertSanitizer.SanitizeFileSystemName(item.CertCommonName);
                string destDir = System.IO.Path.Combine(usbDrive.Name, subFolder, safeCommonName);

                string sourceToCopy = item.OriginalDirectoryPath;
                string? tempDirToDelete = null;

                // 암호화 백업 파일(.zip.dat)이 있으면 격리 당시의 단일 인증서 파일 세트만 정확히 추출하여 공유 폴더 혼합 복사를 방지
                if (System.IO.File.Exists(item.EncryptedZipPath))
                {
                    string trashId = !string.IsNullOrEmpty(item.TrashId) ? item.TrashId : item.Id;
                    string pass = "KCert_Protected_Vault_Pass_2026_" + trashId;
                    string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "KCert_UsbRecover_" + Guid.NewGuid().ToString("N"));
                    var unpack = CertVaultPacker.Unpack(item.EncryptedZipPath, pass, tempDir);
                    if (unpack.IsSuccess && System.IO.Directory.Exists(tempDir))
                    {
                        var hasDirectCert = System.IO.Directory.GetFiles(tempDir)
                            .Any(f => f.EndsWith(".der", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cer", StringComparison.OrdinalIgnoreCase));
                        if (!hasDirectCert)
                        {
                            var nestedCert = System.IO.Directory.GetFiles(tempDir, "*.*", System.IO.SearchOption.AllDirectories)
                                .FirstOrDefault(f => f.EndsWith(".der", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cer", StringComparison.OrdinalIgnoreCase));
                            sourceToCopy = !string.IsNullOrEmpty(nestedCert)
                                ? (System.IO.Path.GetDirectoryName(nestedCert) ?? tempDir)
                                : tempDir;
                        }
                        else
                        {
                            sourceToCopy = tempDir;
                        }
                        tempDirToDelete = tempDir;
                    }
                    else if (System.IO.Directory.Exists(tempDir))
                    {
                        try { System.IO.Directory.Delete(tempDir, true); } catch { }
                    }
                }

                if (string.IsNullOrEmpty(tempDirToDelete) && !System.IO.Directory.Exists(sourceToCopy))
                {
                    UserFriendlyMessageHelper.ShowErrorText(
                        $"복원할 인증서 폴더 또는 암호화 백업 파일을 찾을 수 없습니다.\n({item.OriginalDirectoryPath})",
                        "복구 오류",
                        "• 원래 위치에 인증서가 있거나 암호화 백업 파일(.zip.dat)이 남아 있어야 복원할 수 있습니다.",
                        this);
                    return;
                }

                try
                {
                    string safeRel = CertTransferEngine.ResolveRelativePath(
                        item.OriginalDirectoryPath,
                        item.Category.ToString(),
                        item.CertCommonName,
                        item.OriginalDerFilePath);
                    if (string.IsNullOrWhiteSpace(safeRel) || string.Equals(safeRel, "NPKI", StringComparison.OrdinalIgnoreCase))
                    {
                        safeRel = System.IO.Path.Combine(subFolder, safeCommonName);
                    }

                    string? specificDer = null;
                    if (!string.IsNullOrWhiteSpace(item.OriginalDerFilePath))
                    {
                        string derFileName = System.IO.Path.GetFileName(item.OriginalDerFilePath);
                        bool hasMatchingFile = !string.IsNullOrWhiteSpace(derFileName) &&
                            System.IO.Directory.GetFiles(sourceToCopy)
                                .Any(f => string.Equals(System.IO.Path.GetFileName(f), derFileName, StringComparison.OrdinalIgnoreCase));
                        if (hasMatchingFile || string.IsNullOrEmpty(tempDirToDelete))
                        {
                            specificDer = item.OriginalDerFilePath;
                        }
                    }
                    var transferResult = CertTransferEngine.Transfer(sourceToCopy, usbDrive.Name, safeRel, specificDer);
                    if (!transferResult.IsSuccess)
                    {
                        UserFriendlyMessageHelper.ShowErrorText(
                            transferResult.Message,
                            "USB 복구 실패",
                            "• USB 드라이브의 쓰기 금지 여부 또는 저장 공간을 확인해 주세요.",
                            this);
                        return;
                    }
                    destDir = transferResult.DestinationDirectory;

                    AnyItemRestored = true;
                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.SUCCESS,
                        "보관함 ➔ USB 복원 완료",
                        $"인증서 [{item.CertCommonName}]를 USB ({usbDrive.Name})로 복원했습니다.",
                        item.OriginalDirectoryPath,
                        destDir,
                        1);

                    UserFriendlyMessageHelper.ShowOperationComplete(
                        "USB 복원 완료!",
                        1,
                        usbDrive.Name,
                        destDir,
                        item.OriginalDirectoryPath,
                        new[] { item.CertCommonName },
                        this);

                    LoadRestoredItems();
                }
                catch (Exception ex)
                {
                    UserFriendlyMessageHelper.ShowErrorText(
                        $"USB 복원 실패: {ex.Message}",
                        "복구 오류",
                        "• USB 쓰기 금지 해제 여부를 확인해 주세요.\n• 관리자 권한으로 실행해 보세요.",
                        this);
                }
                finally
                {
                    if (!string.IsNullOrEmpty(tempDirToDelete) && System.IO.Directory.Exists(tempDirToDelete))
                    {
                        try { System.IO.Directory.Delete(tempDirToDelete, true); } catch { }
                    }
                }
            }
        }

        private void UpdateSelectedState()
        {
            int selectedCount = _items?.Count(x => x != null && x.IsSelected) ?? 0;
            if (TxtSelectedCount != null)
            {
                TxtSelectedCount.Text = $"{selectedCount}개 선택됨";
            }
            if (BtnRestoreSelected != null)
            {
                BtnRestoreSelected.IsEnabled = selectedCount > 0;
                BtnRestoreSelected.Content = selectedCount > 0 
                    ? $"↩️ 선택 항목 복원 ({selectedCount}건)" 
                    : "↩️ 선택 항목 복원";
            }
        }

        private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items)
            {
                if (item != null) item.IsSelected = true;
            }
            UpdateSelectedState();
        }

        private void BtnDeselectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items)
            {
                if (item != null) item.IsSelected = false;
            }
            UpdateSelectedState();
        }

        private void ChkItem_Click(object sender, RoutedEventArgs e)
        {
            UpdateSelectedState();
        }

        private async void BtnRestoreSelected_Click(object sender, RoutedEventArgs e)
        {
            try
            {
            var selected = _items.Where(x => x != null && x.IsSelected).ToList();
            if (!selected.Any()) return;

            RestoreBatchResult? batchResult = null;
            Exception? restoreEx = null;

            Mouse.OverrideCursor = Cursors.Wait;
            IsEnabled = false;

            try
            {
                batchResult = await Task.Run(() => _backupService.RestoreBatchFromTrash(selected));
                if (batchResult.SucceededCount > 0)
                {
                    AnyItemRestored = true;
                }
                LoadTrashItems();
                LoadRestoredItems();
            }
            catch (Exception ex)
            {
                restoreEx = ex;
            }
            finally
            {
                IsEnabled = true;
                Mouse.OverrideCursor = null;
            }

            if (restoreEx != null)
            {
                UserFriendlyMessageHelper.ShowError(restoreEx, "선택한 인증서 복원", this);
                return;
            }

            if (batchResult == null) return;

            var lookup = selected.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var res in batchResult.Results)
            {
                lookup.TryGetValue(res.TrashId, out var uiItem);
                string srcTrash = uiItem?.TrashDirectoryPath ?? "SafetyTrash";
                string dstOrig = !string.IsNullOrWhiteSpace(res.RestoredDirectoryPath)
                    ? res.RestoredDirectoryPath
                    : (uiItem?.OriginalDirectoryPath ?? res.OriginalDirectoryPath);

                if (res.IsSuccess)
                {
                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.SUCCESS,
                        "휴지통에서 선택 복원 완료",
                        $"인증서: {res.CertCommonName}" + (res.HadConflictArchive ? $" (기존 충돌 파일 보관: {res.ArchivedConflictDirectory})" : ""),
                        srcTrash,
                        dstOrig);
                }
                else
                {
                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.ERROR,
                        "휴지통 선택 복원 실패",
                        string.IsNullOrWhiteSpace(res.ActionTip) ? res.Message : $"{res.Message} ({res.ActionTip})",
                        srcTrash,
                        dstOrig);
                }
            }

            if (batchResult.SucceededCount > 0)
            {
                var succeededResults = batchResult.Results.Where(r => r.IsSuccess).ToList();
                string firstOrigPath = succeededResults.FirstOrDefault()?.RestoredDirectoryPath ?? "원래 저장 디렉터리";
                string guideTip = batchResult.ArchivedConflictCount > 0
                    ? $"• 복원된 인증서는 원래 폴더에서 바로 사용할 수 있습니다.\n• 기존에 존재하던 충돌 파일 {batchResult.ArchivedConflictCount}건은 보호 보관소(ConflictBackups)에 안전 백업되었습니다."
                    : "• 복원된 인증서는 내 PC 목록과 원래 폴더에서 바로 사용할 수 있습니다.";

                UserFriendlyMessageHelper.ShowOperationComplete(
                    "🎉 선택한 인증서 복원 완료",
                    batchResult.Message,
                    batchResult.SucceededCount,
                    "휴지통 (임시 보관함)",
                    firstOrigPath,
                    succeededResults.Select(r => new OperationCompleteItem
                    {
                        Name = r.CertCommonName,
                        IssuerAndPolicy = r.HadConflictArchive
                            ? $"병합 복원 완료 (충돌 백업: {r.ArchivedConflictDirectory})"
                            : $"원래 경로: {r.RestoredDirectoryPath}"
                    }),
                    guideTip,
                    this);
            }

            if (batchResult.FailedCount > 0)
            {
                var failedResults = batchResult.Results.Where(r => !r.IsSuccess).ToList();
                var failDetails = string.Join("\n", failedResults.Take(5).Select(r => $"• [{r.CertCommonName}] {r.Message}"));
                string firstTip = failedResults.Select(r => r.ActionTip).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                    ?? "대상 드라이브 연결 상태와 폴더 쓰기 권한을 확인해 주세요.";

                UserFriendlyMessageHelper.ShowErrorText(
                    $"{batchResult.Message}\n\n{failDetails}",
                    batchResult.SucceededCount > 0 ? "일부 인증서 복원 실패 안내" : "복원 오류 안내",
                    $"• {firstTip}\n• 복원되지 않은 항목은 휴지통에 안전하게 유지됩니다.",
                    this);
            }
            }
            catch (Exception outerEx)
            {
                IsEnabled = true;
                Mouse.OverrideCursor = null;
                UserFriendlyMessageHelper.ShowError(outerEx, "선택한 인증서 복원", this);
            }
        }

        private async void BtnRestoreAll_Click(object sender, RoutedEventArgs e)
        {
            try
            {
            var itemsToRestore = _items.Where(x => x != null).ToList();
            if (itemsToRestore.Count == 0)
            {
                UserFriendlyMessageHelper.ShowInfo("복원할 인증서가 없습니다.", "안내", this);
                return;
            }

            string scopeLabel = _deletedTypeFilter == "CONFLICT"
                ? "충돌 백업"
                : (_deletedTypeFilter == "REGULAR" ? "일반 삭제" : "현재 목록");

            var confirm = MessageBox.Show(
                this,
                $"{scopeLabel}에 표시된 {itemsToRestore.Count}개의 인증서를 원래 위치로 일괄 복원하시겠습니까?",
                "일괄 복원 확인",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            RestoreBatchResult? batchResult = null;
            Exception? restoreEx = null;

            Mouse.OverrideCursor = Cursors.Wait;
            IsEnabled = false;

            try
            {
                batchResult = await Task.Run(() => _backupService.RestoreBatchFromTrash(itemsToRestore));
                if (batchResult.SucceededCount > 0)
                {
                    AnyItemRestored = true;
                }
                LoadTrashItems();
                LoadRestoredItems();
            }
            catch (Exception ex)
            {
                restoreEx = ex;
            }
            finally
            {
                IsEnabled = true;
                Mouse.OverrideCursor = null;
            }

            if (restoreEx != null)
            {
                UserFriendlyMessageHelper.ShowError(restoreEx, "휴지통 전체 일괄 복원", this);
                return;
            }

            if (batchResult == null) return;

            var lookup = itemsToRestore.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var res in batchResult.Results)
            {
                lookup.TryGetValue(res.TrashId, out var uiItem);
                string srcTrash = uiItem?.TrashDirectoryPath ?? "SafetyTrash";
                string dstOrig = !string.IsNullOrWhiteSpace(res.RestoredDirectoryPath)
                    ? res.RestoredDirectoryPath
                    : (uiItem?.OriginalDirectoryPath ?? res.OriginalDirectoryPath);

                if (res.IsSuccess)
                {
                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.SUCCESS,
                        "휴지통 전체 복원 완료",
                        $"인증서: {res.CertCommonName}" + (res.HadConflictArchive ? $" (충돌 백업: {res.ArchivedConflictDirectory})" : ""),
                        srcTrash,
                        dstOrig);
                }
                else
                {
                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.ERROR,
                        "휴지통 전체 복원 항목 실패",
                        string.IsNullOrWhiteSpace(res.ActionTip) ? res.Message : $"{res.Message} ({res.ActionTip})",
                        srcTrash,
                        dstOrig);
                }
            }

            if (batchResult.SucceededCount > 0)
            {
                var succeededResults = batchResult.Results.Where(r => r.IsSuccess).ToList();
                string firstOrigPath = succeededResults.FirstOrDefault()?.RestoredDirectoryPath ?? "원래 저장 디렉터리";
                string guideTip = batchResult.ArchivedConflictCount > 0
                    ? $"• 복원된 인증서는 원래 폴더에서 바로 사용할 수 있습니다.\n• 기존 충돌 파일 {batchResult.ArchivedConflictCount}건은 보호 보관소(ConflictBackups)에 안전 백업되었습니다."
                    : "• 복원된 인증서는 내 PC 목록과 원래 폴더에서 바로 사용할 수 있습니다.";

                UserFriendlyMessageHelper.ShowOperationComplete(
                    "🎉 휴지통 인증서 전체 복원 완료",
                    batchResult.Message,
                    batchResult.SucceededCount,
                    "휴지통 (임시 보관함)",
                    firstOrigPath,
                    succeededResults.Select(r => new OperationCompleteItem
                    {
                        Name = r.CertCommonName,
                        IssuerAndPolicy = r.HadConflictArchive
                            ? $"병합 복원 완료 (충돌 백업: {r.ArchivedConflictDirectory})"
                            : $"원래 경로: {r.RestoredDirectoryPath}"
                    }),
                    guideTip,
                    this);
            }

            if (batchResult.FailedCount > 0)
            {
                var failedResults = batchResult.Results.Where(r => !r.IsSuccess).ToList();
                var failDetails = string.Join("\n", failedResults.Take(5).Select(r => $"• [{r.CertCommonName}] {r.Message}"));
                string firstTip = failedResults.Select(r => r.ActionTip).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))
                    ?? "대상 드라이브 연결 상태와 폴더 쓰기 권한을 확인해 주세요.";

                UserFriendlyMessageHelper.ShowErrorText(
                    $"{batchResult.Message}\n\n{failDetails}",
                    batchResult.SucceededCount > 0 ? "일부 인증서 복원 실패 안내" : "복원 오류 안내",
                    $"• {firstTip}\n• 실패한 항목은 휴지통에 안전하게 유지됩니다.",
                    this);
            }
            }
            catch (Exception outerEx)
            {
                IsEnabled = true;
                Mouse.OverrideCursor = null;
                UserFriendlyMessageHelper.ShowError(outerEx, "휴지통 전체 일괄 복원", this);
            }
        }

        private async void BtnRestoreItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
            if (sender is Button btn && btn.DataContext is TrashItem item)
            {
                RestoreItemResult? res = null;
                Exception? restoreEx = null;

                Mouse.OverrideCursor = Cursors.Wait;
                IsEnabled = false;

                try
                {
                    res = await Task.Run(() => _backupService.RestoreItemFromTrash(item));
                    if (res.IsSuccess)
                    {
                        AnyItemRestored = true;
                    }
                    LoadTrashItems();
                    LoadRestoredItems();
                }
                catch (Exception ex)
                {
                    restoreEx = ex;
                }
                finally
                {
                    IsEnabled = true;
                    Mouse.OverrideCursor = null;
                }

                if (restoreEx != null)
                {
                    UserFriendlyMessageHelper.ShowError(restoreEx, "개별 인증서 복원", this);
                    return;
                }

                if (res == null) return;

                if (res.IsSuccess)
                {
                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.SUCCESS,
                        "휴지통에서 복원 완료",
                        $"인증서: {res.CertCommonName}" + (res.HadConflictArchive ? $" (충돌 백업: {res.ArchivedConflictDirectory})" : ""),
                        item.TrashDirectoryPath,
                        res.RestoredDirectoryPath);

                    string guideTip = res.HadConflictArchive
                        ? $"• 원래 위치의 기존 충돌 파일은 안전하게 백업되었습니다.\n  백업 위치: {res.ArchivedConflictDirectory}"
                        : "• 복원된 인증서는 내 PC 목록에서 바로 사용할 수 있습니다.";

                    UserFriendlyMessageHelper.ShowOperationComplete(
                        "🎉 인증서 복원 완료",
                        res.Message,
                        1,
                        "휴지통 (임시 보관함)",
                        res.RestoredDirectoryPath,
                        new[]
                        {
                            new OperationCompleteItem
                            {
                                Name = res.CertCommonName,
                                IssuerAndPolicy = res.HadConflictArchive
                                    ? $"병합 복원 완료 (충돌 백업 보관)"
                                    : $"원래 경로: {res.RestoredDirectoryPath}"
                            }
                        },
                        guideTip,
                        this);
                }
                else
                {
                    ActivityLogService.Instance.Log(
                        LogCategory.RESTORE,
                        LogLevel.ERROR,
                        "휴지통 복원 실패",
                        string.IsNullOrWhiteSpace(res.ActionTip) ? res.Message : $"{res.Message} ({res.ActionTip})",
                        item.TrashDirectoryPath,
                        item.OriginalDirectoryPath);

                    string tip = !string.IsNullOrWhiteSpace(res.ActionTip)
                        ? $"• {res.ActionTip}"
                        : "• 대상 디렉터리의 쓰기 권한 및 USB 연결 상태를 확인해 주세요.\n• 관리자 권한으로 프로그램을 실행해 보세요.";

                    UserFriendlyMessageHelper.ShowErrorText(
                        $"인증서를 원래 경로로 복원하지 못했습니다.\n\n{res.Message}",
                        "복원 오류 안내",
                        tip,
                        this);
                }
            }
            }
            catch (Exception outerEx)
            {
                IsEnabled = true;
                Mouse.OverrideCursor = null;
                UserFriendlyMessageHelper.ShowError(outerEx, "개별 인증서 복원", this);
            }
        }

        private void BtnEmptyTrash_Click(object sender, RoutedEventArgs e)
        {
            var regularTrashItems = _rawTrashList.Where(x => x != null && !string.Equals(x.SourceKind, "ConflictBackup", StringComparison.OrdinalIgnoreCase)).ToList();
            var conflictItems = _rawTrashList.Where(x => x != null && string.Equals(x.SourceKind, "ConflictBackup", StringComparison.OrdinalIgnoreCase)).ToList();
            int preservedConflictCount = conflictItems.Count;
            bool keepConflicts = SettingsService.Instance.KeepConflictBackupsOnEmptyTrash;

            if (regularTrashItems.Count == 0 && (keepConflicts || preservedConflictCount == 0))
            {
                string msg = preservedConflictCount > 0
                    ? $"비울 일반 휴지통 항목이 없습니다.\n(충돌 백업 {preservedConflictCount}건은 복구 보호 설정에 따라 유지됩니다.)"
                    : "휴지통이 이미 비어 있습니다.";
                UserFriendlyMessageHelper.ShowInfo(msg, "안내", this);
                return;
            }

            string confirmText;
            if (keepConflicts)
            {
                string preservedNote = preservedConflictCount > 0
                    ? $"\n\n🛡️ 충돌 백업 {preservedConflictCount}건은 안전 설정에 따라 자동 보존됩니다."
                    : string.Empty;
                confirmText = $"휴지통에 있는 {regularTrashItems.Count}개의 일반 삭제 인증서를 완전히 삭제하시겠습니까?{preservedNote}\n\n※ 영구 삭제 후에는 되돌릴 수 없습니다.";
            }
            else
            {
                confirmText = $"일반 삭제 {regularTrashItems.Count}건과 충돌 백업 {preservedConflictCount}건을 모두 완전히 삭제하시겠습니까?\n\n※ 영구 삭제 후에는 되돌릴 수 없습니다.";
            }

            var confirm = MessageBox.Show(
                this,
                confirmText,
                "휴지통 영구 비우기 확인",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm == MessageBoxResult.Yes)
            {
                var deletedEvidenceItems = new List<string>(
                    regularTrashItems.Select(x => $"인증서: {x.CertCommonName}, 원본경로: {x.OriginalDirectoryPath}"));
                var emptyRes = _backupService.EmptyTrashWithResult();
                int purgedConflicts = 0;
                var conflictFailures = new List<(string CommonName, string Message)>();

                if (!keepConflicts && conflictItems.Count > 0)
                {
                    foreach (var ci in conflictItems)
                    {
                        if (_backupService.DeleteConflictBackup(ci.TrashDirectoryPath, out var conflictErr))
                        {
                            purgedConflicts++;
                            deletedEvidenceItems.Add($"충돌백업: {ci.CertCommonName}, 경로: {ci.TrashDirectoryPath}");
                        }
                        else
                        {
                            conflictFailures.Add((
                                ci.CertCommonName ?? "충돌 백업",
                                string.IsNullOrWhiteSpace(conflictErr) ? "충돌 백업 폴더 삭제 실패" : conflictErr));
                        }
                    }
                }

                var evidenceSummary = string.Join("; ", deletedEvidenceItems);
                bool allSucceeded = emptyRes.IsSuccess && conflictFailures.Count == 0;

                string finalMessage;
                if (regularTrashItems.Count == 0 && !keepConflicts && conflictItems.Count > 0)
                {
                    finalMessage = conflictFailures.Count == 0
                        ? $"충돌 백업 {purgedConflicts}건이 영구 삭제되었습니다."
                        : $"충돌 백업 {purgedConflicts}건 삭제 완료 / {conflictFailures.Count}건 삭제 실패";
                }
                else
                {
                    var parts = new List<string> { emptyRes.Message };
                    if (purgedConflicts > 0)
                    {
                        parts.Add($"충돌 백업 {purgedConflicts}건도 영구 삭제되었습니다.");
                    }
                    if (conflictFailures.Count > 0)
                    {
                        parts.Add($"충돌 백업 {conflictFailures.Count}건은 삭제하지 못했습니다.");
                    }
                    finalMessage = string.Join("\n", parts);
                }

                ActivityLogService.Instance.Log(
                    LogCategory.DELETE,
                    allSucceeded ? LogLevel.WARN : LogLevel.ERROR,
                    "휴지통 영구 비우기",
                    $"{finalMessage.Replace("\n", " / ")} ({evidenceSummary})",
                    "Trash",
                    "Permanent Purge",
                    emptyRes.DeletedCount + purgedConflicts);

                LoadTrashItems();

                if (allSucceeded)
                {
                    UserFriendlyMessageHelper.ShowInfo(finalMessage, "휴지통 비우기 완료", this);
                }
                else
                {
                    var combinedFailures = emptyRes.FailedItems
                        .Select(f => $"• [{f.CommonName}] {f.Message}")
                        .Concat(conflictFailures.Select(f => $"• [충돌 백업: {f.CommonName}] {f.Message}"))
                        .Take(5);
                    var failDetails = string.Join("\n", combinedFailures);
                    UserFriendlyMessageHelper.ShowWarning(
                        $"{finalMessage}\n\n{failDetails}",
                        "휴지통 일부 항목 삭제 실패",
                        "• 사용 중이거나 잠긴 폴더는 데이터 유실 방지를 위해 휴지통 목록에 유지되었습니다.\n• 관련 프로그램이나 탐색기 창을 닫고 다시 시도해 주세요.",
                        this);
                }
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = AnyItemRestored;
            Close();
        }
    }
}
