using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using KCert.Core.Diagnostics;
using KCert.Core.Parser;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;

namespace KCertManager.Wpf.Views
{
    public class DuplicateCopyVm : INotifyPropertyChanged
    {
        private bool _isChecked;
        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                }
            }
        }

        public bool DefaultRecommended { get; set; }
        public CertificateItem Cert { get; set; } = null!;
        public string LocationLabel { get; set; } = string.Empty;
        public string DirectoryPath { get; set; } = string.Empty;
        public string SizeDisplay { get; set; } = string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public class DuplicateGroupVm
    {
        public string CommonName { get; set; } = string.Empty;
        public string MetaInfo { get; set; } = string.Empty;
        public string CopyCountBadge { get; set; } = string.Empty;
        public string PrimaryLabel { get; set; } = string.Empty;
        public string PrimaryPath { get; set; } = string.Empty;
        public ObservableCollection<DuplicateCopyVm> RedundantCopies { get; set; } = new();
    }

    public class RepairCandidateVm : INotifyPropertyChanged
    {
        private bool _isChecked = true;
        private string _selectedSystemOverride = "AUTO";
        private string _selectedTierOverride = "AUTO";
        private string _destinationRoot = string.Empty;
        private string _canonicalPreviewPath = string.Empty;
        private string _ambiguitySummary = string.Empty;
        private string _conflictSummary = string.Empty;
        private string _oidVerificationSummary = string.Empty;
        private bool _hasAmbiguityNotice;
        private bool _hasConflictNotice;
        private bool _needsConfirmation;
        private bool _showTierSelector;

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    OnPropertyChanged();
                }
            }
        }

        public string SelectedSystemOverride
        {
            get => _selectedSystemOverride;
            set
            {
                var next = string.IsNullOrWhiteSpace(value) ? "AUTO" : value;
                if (_selectedSystemOverride != next)
                {
                    _selectedSystemOverride = next;
                    OnPropertyChanged();
                    RecalculatePreview();
                }
            }
        }

        public string SelectedTierOverride
        {
            get => _selectedTierOverride;
            set
            {
                var next = string.IsNullOrWhiteSpace(value) ? "AUTO" : value;
                if (_selectedTierOverride != next)
                {
                    _selectedTierOverride = next;
                    OnPropertyChanged();
                    RecalculatePreview();
                }
            }
        }

        public CertificateItem Cert { get; set; } = null!;
        public CertDiagnosisReport Diagnosis { get; set; } = null!;
        public string CommonName { get; set; } = string.Empty;
        public string IssueTitle { get; set; } = string.Empty;
        public string IssueDescription { get; set; } = string.Empty;
        public string SourcePath { get; set; } = string.Empty;
        public bool ShowSystemSelector { get; set; }
        public bool HasSharedFolderNotice { get; set; }
        public string SharedFolderNotice { get; set; } = string.Empty;

        public bool ShowTierSelector
        {
            get => _showTierSelector;
            set { if (_showTierSelector != value) { _showTierSelector = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShowOverrideRow)); } }
        }

        public bool ShowOverrideRow => ShowSystemSelector || ShowTierSelector;

        public string DestinationRoot
        {
            get => _destinationRoot;
            set { if (_destinationRoot != value) { _destinationRoot = value; OnPropertyChanged(); } }
        }

        public string CanonicalPreviewPath
        {
            get => _canonicalPreviewPath;
            set { if (_canonicalPreviewPath != value) { _canonicalPreviewPath = value; OnPropertyChanged(); } }
        }

        public bool NeedsConfirmation
        {
            get => _needsConfirmation;
            set { if (_needsConfirmation != value) { _needsConfirmation = value; OnPropertyChanged(); } }
        }

        public bool HasAmbiguityNotice
        {
            get => _hasAmbiguityNotice;
            set { if (_hasAmbiguityNotice != value) { _hasAmbiguityNotice = value; OnPropertyChanged(); } }
        }

        public string AmbiguitySummary
        {
            get => _ambiguitySummary;
            set { if (_ambiguitySummary != value) { _ambiguitySummary = value; OnPropertyChanged(); } }
        }

        public bool HasConflictNotice
        {
            get => _hasConflictNotice;
            set { if (_hasConflictNotice != value) { _hasConflictNotice = value; OnPropertyChanged(); } }
        }

        public string ConflictSummary
        {
            get => _conflictSummary;
            set { if (_conflictSummary != value) { _conflictSummary = value; OnPropertyChanged(); } }
        }

        public string OidVerificationSummary
        {
            get => _oidVerificationSummary;
            set { if (_oidVerificationSummary != value) { _oidVerificationSummary = value; OnPropertyChanged(); } }
        }

        public CertSystemType? GetOverrideSystemType() => SelectedSystemOverride switch
        {
            "NPKI" => CertSystemType.NPKI,
            "GPKI" => CertSystemType.GPKI,
            "EPKI" => CertSystemType.EPKI,
            _ => null
        };

        public bool? GetOverrideIsClass1() => SelectedTierOverride switch
        {
            "class1" => true,
            "class2" => false,
            _ => null
        };

        public bool HasUnresolvedSystemAmbiguity =>
            Diagnosis != null &&
            Diagnosis.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.AmbiguousSystemType) &&
            GetOverrideSystemType() == null;

        public bool HasUnresolvedTierAmbiguity
        {
            get
            {
                if (Diagnosis == null) return false;
                var effectiveSys = GetOverrideSystemType() ?? Diagnosis.SystemType;
                if (effectiveSys != CertSystemType.GPKI && effectiveSys != CertSystemType.EPKI) return false;

                bool dynamicAmbiguous = CertIntegrityDoctor.IsTierAmbiguousForSystem(
                    effectiveSys,
                    SourcePath,
                    Diagnosis.IsSystemCa,
                    Diagnosis.IsInstitutionalCert,
                    Diagnosis.IsExplicitPersonalCert);

                return (Diagnosis.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.AmbiguousTier) || dynamicAmbiguous) &&
                       GetOverrideIsClass1() == null;
            }
        }

        public bool HasMissingPrivateKeyRisk =>
            Diagnosis != null &&
            Diagnosis.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.MissingOrAmbiguousKey);

        public void RecalculatePreview()
        {
            if (Cert == null || Diagnosis == null) return;

            var overrideSys = GetOverrideSystemType();
            var overrideTier = GetOverrideIsClass1();
            var effectiveSys = overrideSys ?? Diagnosis.SystemType;

            string destRoot = CertIntegrityDoctor.ResolveCanonicalDestinationRoot(
                effectiveSys,
                SourcePath,
                Cert.DriveLetter,
                Cert.IsRemovableMedia);

            string subPath = (overrideSys.HasValue || overrideTier.HasValue)
                ? CertIntegrityDoctor.PreviewCanonicalSubPath(SourcePath, Cert.DerFilePath, overrideSys, overrideTier)
                : Diagnosis.CanonicalSubPath;
            if (string.IsNullOrWhiteSpace(subPath))
            {
                subPath = Diagnosis.CanonicalSubPath;
            }

            DestinationRoot = destRoot;
            CanonicalPreviewPath = !string.IsNullOrWhiteSpace(subPath)
                ? Path.Combine(destRoot, subPath)
                : SourcePath;

            var conflict = CertIntegrityDoctor.InspectDestinationConflicts(SourcePath, CanonicalPreviewPath, Cert.DerFilePath);
            ConflictSummary = conflict.SummaryText;
            HasConflictNotice = conflict.HasConflict || conflict.HasIdenticalFiles;

            ShowTierSelector = effectiveSys == CertSystemType.GPKI ||
                               effectiveSys == CertSystemType.EPKI ||
                               Diagnosis.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.AmbiguousTier);

            var activeReasons = new List<string>();
            if (HasUnresolvedSystemAmbiguity)
            {
                activeReasons.Add("체계(NPKI/GPKI/EPKI) 판별 불명확 — 아래에서 대상 체계를 선택해 주세요.");
            }
            if (HasUnresolvedTierAmbiguity)
            {
                activeReasons.Add($"{effectiveSys} 등급(class1 기관 / class2 개인) 불명확 — 아래에서 용도 등급을 선택해 주세요.");
            }
            if (HasMissingPrivateKeyRisk)
            {
                activeReasons.Add(Diagnosis.HasMultipleSiblingsInFolder
                    ? "공유 폴더 내 개인키(.key) 자동 매칭이 불명확합니다 (확인 후 이동 권장)."
                    : "개인키(signPri.key)가 누락되어 공개키 파일만 이동됩니다.");
            }

            NeedsConfirmation = activeReasons.Count > 0;
            HasAmbiguityNotice = activeReasons.Count > 0;
            AmbiguitySummary = activeReasons.Count > 0
                ? "⚠️ 확인 필요: " + string.Join(" / ", activeReasons)
                : string.Empty;

            string baseVerify = !string.IsNullOrWhiteSpace(Diagnosis.OidVerificationLog)
                ? Diagnosis.OidVerificationLog
                : $"[{Diagnosis.OidDetectionStage}] 체계={effectiveSys}";
            var overrideNotes = new List<string>();
            if (overrideSys.HasValue) overrideNotes.Add($"적용체계={overrideSys.Value}(수동)");
            if (overrideTier.HasValue) overrideNotes.Add($"적용등급={(overrideTier.Value ? "class1" : "class2")}(수동)");
            OidVerificationSummary = overrideNotes.Count > 0
                ? $"OID 판별 검증: {baseVerify} | {string.Join(", ", overrideNotes)}"
                : $"OID 판별 검증: {baseVerify}";
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    public class CryptoAuditVm
    {
        public string CommonName { get; set; } = string.Empty;
        public string PublicKeySpecText { get; set; } = string.Empty;
        public string MetaSummary { get; set; } = string.Empty;
        public string Recommendation { get; set; } = string.Empty;
        public string PostureLabel { get; set; } = string.Empty;
        public string PostureColorHex { get; set; } = "#F59E0B";
        public CryptoSecurityPosture Posture { get; set; }
    }

    public partial class DiagnosticsRepairDialog : Window
    {
        private readonly ObservableCollection<CertificateItem> _allCerts;
        private readonly CertificateBackupService _backupService;
        private readonly Func<Task> _refreshCallback;
        private readonly List<DuplicateGroupVm> _dupGroups = new();
        private readonly List<RepairCandidateVm> _repairCandidates = new();
        private readonly List<CryptoAuditVm> _cryptoAuditItems = new();
        private string _cryptoFilterMode = "ALL";
        private int _cryptoCount3072;
        private int _cryptoCount2048;
        private int _cryptoCountWeak;

        public bool HasMadeChanges { get; private set; }

        public DiagnosticsRepairDialog(
            ObservableCollection<CertificateItem> allCerts,
            CertificateBackupService backupService,
            Func<Task> refreshCallback,
            int initialTabIndex = 0)
        {
            InitializeComponent();
            _allCerts = allCerts;
            _backupService = backupService;
            _refreshCallback = refreshCallback;

            RebuildDiagnostics();
            if (initialTabIndex > 0 && initialTabIndex <= 2)
            {
                SwitchTab(initialTabIndex);
            }
        }

        private void RebuildDiagnostics()
        {
            _dupGroups.Clear();
            _repairCandidates.Clear();
            _cryptoAuditItems.Clear();

            var certs = _allCerts.Where(c => c != null).ToList();

            // 1. Group duplicates by SHA-256 hash of signCert.der (fallback to Serial+Issuer+CN)
            var grouped = certs.GroupBy(GetFingerprintKey, StringComparer.OrdinalIgnoreCase);

            int totalRedundant = 0;
            foreach (var grp in grouped)
            {
                var list = grp.ToList();
                if (list.Count <= 1) continue;

                var ordered = list
                    .OrderByDescending(ScorePrimaryPriority)
                    .ToList();
                var primary = ordered[0];
                var redundant = ordered.Skip(1).ToList();
                totalRedundant += redundant.Count;

                string primaryDrive = string.IsNullOrWhiteSpace(primary.DriveLetter)
                    ? (primary.IsRemovableMedia ? "USB" : "C:")
                    : primary.DriveLetter;

                var groupVm = new DuplicateGroupVm
                {
                    CommonName = !string.IsNullOrWhiteSpace(primary.CommonName) ? primary.CommonName : "공동인증서",
                    MetaInfo = $"· {primary.AccurateIssuerName} · 만료 {primary.NotAfter:yyyy-MM-dd}",
                    CopyCountBadge = $"총 {list.Count}개 사본",
                    PrimaryLabel = $"🛡️ 표준 원본 · 자동 보존 (삭제 불가) — {primary.StorageLocationType} ({primaryDrive})",
                    PrimaryPath = primary.DirectoryPath
                };

                foreach (var copy in redundant)
                {
                    bool isStd = copy.IsStandardPath;
                    bool isUsb = copy.IsRemovableMedia;
                    bool recommend = !isStd || (!isUsb && !primary.IsRemovableMedia) || (isUsb && primary.IsRemovableMedia && string.Equals(copy.DriveLetter, primary.DriveLetter, StringComparison.OrdinalIgnoreCase));

                    string reason = !isStd
                        ? "비표준 폴더 중복"
                        : isUsb
                            ? (string.Equals(copy.DriveLetter, primary.DriveLetter, StringComparison.OrdinalIgnoreCase) && primary.IsRemovableMedia ? "동일 USB 중복 사본" : "USB 백업 사본 (유지 권장)")
                            : "PC 내 중복 사본";

                    long bytes = Math.Max(copy.DerFileSize + copy.KeyFileSize, 2048);
                    groupVm.RedundantCopies.Add(new DuplicateCopyVm
                    {
                        IsChecked = recommend,
                        DefaultRecommended = recommend,
                        Cert = copy,
                        LocationLabel = $"{copy.StorageLocationIcon} {copy.StorageLocationType} ({copy.DriveLetter}) · {reason}",
                        DirectoryPath = copy.DirectoryPath,
                        SizeDisplay = bytes >= 1024 ? $"{bytes / 1024.0:F1} KB" : $"{bytes} B"
                    });
                }

                _dupGroups.Add(groupVm);
            }

            ListDuplicateGroups.ItemsSource = null;
            ListDuplicateGroups.ItemsSource = _dupGroups;

            // 2. Scan non-standard or broken folder paths via CertIntegrityDoctor
            foreach (var cert in certs)
            {
                if (!cert.IsCustomPath && !cert.IsRareLocalLowGpkiPath) continue;
                if (string.IsNullOrWhiteSpace(cert.DirectoryPath)) continue;

                var diag = CertIntegrityDoctor.Diagnose(cert.DirectoryPath, cert.DerFilePath);
                string destRoot = CertIntegrityDoctor.ResolveCanonicalDestinationRoot(
                    diag.SystemType,
                    cert.DirectoryPath,
                    cert.DriveLetter,
                    cert.IsRemovableMedia);
                string previewPath = !string.IsNullOrWhiteSpace(diag.CanonicalSubPath)
                    ? Path.Combine(destRoot, diag.CanonicalSubPath)
                    : cert.DirectoryPath;

                if (string.Equals(
                    previewPath.TrimEnd('\\'),
                    cert.DirectoryPath.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string issueTitle = !string.IsNullOrWhiteSpace(cert.LocationIssueTitle)
                    ? cert.LocationIssueTitle
                    : cert.IsRareLocalLowGpkiPath
                        ? "GPKI 비권장 위치 (AppData\\LocalLow\\GPKI)"
                        : (diag.Anomalies & CertAnomalyFlags.NestedFolderError) != 0
                            ? "중첩 폴더 오류 (GPKI\\GPKI / NPKI\\NPKI)"
                            : "비표준 보관 위치 (프로그램 미인식)";

                string issueDesc = diag.DetailedIssues != null && diag.DetailedIssues.Count > 0
                    ? string.Join(" ", diag.DetailedIssues)
                    : cert.LocationNoticeText;

                bool hasShared = diag.HasMultipleSiblingsInFolder && diag.PlannedRepairFileNames.Count > 0;
                string sharedNotice = hasShared
                    ? $"공유 폴더 격리 모드 · 이 인증서 구성 파일만 선별 이동: {string.Join(", ", diag.PlannedRepairFileNames)}"
                    : string.Empty;

                var candidate = new RepairCandidateVm
                {
                    IsChecked = !diag.NeedsUserConfirmation,
                    Cert = cert,
                    Diagnosis = diag,
                    CommonName = !string.IsNullOrWhiteSpace(cert.CommonName) ? cert.CommonName : "공동인증서",
                    IssueTitle = $"· {issueTitle}",
                    IssueDescription = issueDesc,
                    SourcePath = cert.DirectoryPath,
                    ShowSystemSelector = diag.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.AmbiguousSystemType),
                    HasSharedFolderNotice = hasShared,
                    SharedFolderNotice = sharedNotice
                };
                candidate.RecalculatePreview();
                _repairCandidates.Add(candidate);
            }

            ListRepairCandidates.ItemsSource = null;
            ListRepairCandidates.ItemsSource = _repairCandidates;

            if (_repairCandidates.Count > 0)
            {
                string oidSample = string.Join(" || ", _repairCandidates
                    .Take(5)
                    .Select(c => $"{c.CommonName}: {c.OidVerificationSummary}"));
                ActivityLogService.Instance.Log(
                    LogCategory.SCAN,
                    LogLevel.INFO,
                    "비표준 폴더 OID 판별 검증 진단",
                    $"복구 후보 {_repairCandidates.Count}건 OID·경로 검증 완료 — {oidSample}",
                    "Auto-Repair Scanner",
                    "Diagnostics",
                    _repairCandidates.Count);
            }

            // 3. Crypto Strength Audit (2027.02 RSA 3072-bit readiness)
            _cryptoCount3072 = 0;
            _cryptoCount2048 = 0;
            _cryptoCountWeak = 0;

            foreach (var cert in certs.OrderBy(c => c.SecurityPosture == CryptoSecurityPosture.LegacyWeak ? 0 : c.SecurityPosture == CryptoSecurityPosture.Standard2048Transition ? 1 : 2).ThenBy(c => c.RemainingDays))
            {
                if (cert.SecurityPosture == CryptoSecurityPosture.Recommended3072) _cryptoCount3072++;
                else if (cert.SecurityPosture == CryptoSecurityPosture.LegacyWeak) _cryptoCountWeak++;
                else _cryptoCount2048++;

                _cryptoAuditItems.Add(new CryptoAuditVm
                {
                    CommonName = !string.IsNullOrWhiteSpace(cert.CommonName) ? cert.CommonName : "공동인증서",
                    PublicKeySpecText = cert.PublicKeySpecText,
                    MetaSummary = $"{cert.AccurateIssuerName} · {cert.StorageLocationType} ({cert.DriveLetter}) · 만료일 {cert.NotAfter:yyyy-MM-dd}",
                    Recommendation = cert.CryptoPostureDetailText,
                    PostureLabel = cert.CryptoPostureLabel,
                    PostureColorHex = cert.CryptoPostureColorHex,
                    Posture = cert.SecurityPosture
                });
            }

            TxtCryptoCount3072.Text = $"{_cryptoCount3072}건";
            TxtCryptoCount2048.Text = $"{_cryptoCount2048}건";
            TxtCryptoCountWeak.Text = $"{_cryptoCountWeak}건";

            TxtTabDupCount.Text = $"({totalRedundant})";
            TxtTabRepairCount.Text = $"({_repairCandidates.Count})";
            TxtTabCryptoCount.Text = _cryptoCountWeak > 0
                ? $"({_cryptoCountWeak} 취약)"
                : $"({_cryptoCount3072}/{certs.Count})";
            TxtSummaryStats.Text = $"전체 {certs.Count}건 · 중복 {totalRedundant}건 · 복구 {_repairCandidates.Count}건 · 3072-bit+ {_cryptoCount3072}건";

            bool hasDups = _dupGroups.Count > 0;
            EmptyDuplicatesState.Visibility = hasDups ? Visibility.Collapsed : Visibility.Visible;
            ScrollDuplicates.Visibility = hasDups ? Visibility.Visible : Visibility.Collapsed;

            bool hasRepairs = _repairCandidates.Count > 0;
            EmptyRepairsState.Visibility = hasRepairs ? Visibility.Collapsed : Visibility.Visible;
            ScrollRepairs.Visibility = hasRepairs ? Visibility.Visible : Visibility.Collapsed;

            ApplyCryptoFilter();
        }

        private static string GetFingerprintKey(CertificateItem cert)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(cert.DerFilePath) && File.Exists(cert.DerFilePath))
                {
                    var fi = new FileInfo(cert.DerFilePath);
                    if (fi.Length > 0 && fi.Length <= 512 * 1024)
                    {
                        using var sha = SHA256.Create();
                        using var stream = File.OpenRead(cert.DerFilePath);
                        var hash = sha.ComputeHash(stream);
                        return "SHA:" + BitConverter.ToString(hash).Replace("-", "");
                    }
                }
            }
            catch { }

            string serial = (cert.SerialNumber ?? string.Empty).Trim();
            string expirySuffix = string.IsNullOrWhiteSpace(serial) ? $"|{cert.NotAfter:yyyyMMdd}" : string.Empty;
            return $"SIG:{serial}|{cert.IssuerName}|{cert.CommonName}{expirySuffix}";
        }

        private static int ScorePrimaryPriority(CertificateItem cert)
        {
            int score = 0;
            if (cert.IsStandardPath) score += 100;
            if (!cert.IsRemovableMedia) score += 40;
            if (cert.Status != ExpiryStatus.Expired) score += 20;
            if (cert.HasPrivateKey) score += 10;
            return score;
        }

        private void SwitchTab(int tabIndex)
        {
            PanelDuplicates.Visibility = tabIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            PanelRepairs.Visibility = tabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            PanelCrypto.Visibility = tabIndex == 2 ? Visibility.Visible : Visibility.Collapsed;

            BtnExecuteDuplicates.Visibility = tabIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            BtnDeleteMisplaced.Visibility = tabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            BtnExecuteRepairs.Visibility = tabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;

            var primary = TryFindResource("PrimaryButton") as Style;
            var secondary = TryFindResource("SecondaryButton") as Style;
            if (primary != null && secondary != null)
            {
                BtnTabDuplicates.Style = tabIndex == 0 ? primary : secondary;
                BtnTabRepairs.Style = tabIndex == 1 ? primary : secondary;
                BtnTabCrypto.Style = tabIndex == 2 ? primary : secondary;
            }

            TxtFooterHint.Text = tabIndex switch
            {
                0 => "표준 원본은 자동 보존되며, 선택한 중복 사본은 휴지통으로 안전 격리됩니다.",
                1 => "표준 위치로 안전 이동·복구하거나 불필요한 오배치 인증서를 휴지통으로 삭제할 수 있습니다.",
                _ => $"2027.02 보안강도 상향 점검: 3072-bit+ {_cryptoCount3072}건 · 2048-bit {_cryptoCount2048}건 · 취약 {_cryptoCountWeak}건"
            };
        }

        private void ApplyCryptoFilter()
        {
            var filtered = _cryptoAuditItems.Where(item => _cryptoFilterMode switch
            {
                "WEAK" => item.Posture == CryptoSecurityPosture.LegacyWeak,
                "2048" => item.Posture == CryptoSecurityPosture.Standard2048Transition,
                "3072" => item.Posture == CryptoSecurityPosture.Recommended3072,
                _ => true
            }).ToList();

            ListCryptoAudit.ItemsSource = null;
            ListCryptoAudit.ItemsSource = filtered;

            bool hasItems = filtered.Count > 0;
            EmptyCryptoState.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
            ScrollCrypto.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;

            var primary = TryFindResource("PrimaryButton") as Style;
            var secondary = TryFindResource("SecondaryButton") as Style;
            if (primary != null && secondary != null)
            {
                BtnCryptoFilterAll.Style = _cryptoFilterMode == "ALL" ? primary : secondary;
                BtnCryptoFilterWeak.Style = _cryptoFilterMode == "WEAK" ? primary : secondary;
                BtnCryptoFilter2048.Style = _cryptoFilterMode == "2048" ? primary : secondary;
                BtnCryptoFilter3072.Style = _cryptoFilterMode == "3072" ? primary : secondary;
            }
        }

        private void BtnCryptoFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                _cryptoFilterMode = tag;
                ApplyCryptoFilter();
            }
        }

        private void BtnCopyCryptoReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var lines = new List<string>
                {
                    "[K-인증서 매니저 - 2027.02 보안강도(RSA 3072-bit) 점검 결과]",
                    $"전체 {_cryptoAuditItems.Count}건 · 3072-bit+ {_cryptoCount3072}건 · 2048-bit {_cryptoCount2048}건 · 취약 {_cryptoCountWeak}건",
                    string.Empty
                };
                for (int i = 0; i < _cryptoAuditItems.Count; i++)
                {
                    var item = _cryptoAuditItems[i];
                    lines.Add($"{i + 1}. {item.CommonName} | {item.PublicKeySpecText} | {item.PostureLabel} | {item.MetaSummary}");
                }
                Clipboard.SetText(string.Join(Environment.NewLine, lines));
                ShowFeedback("✅ RSA 3072-bit 보안강도 점검 리포트를 클립보드에 복사했습니다.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"클립보드 복사 중 오류: {ex.Message}", "복사 안내", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnTabDuplicates_Click(object sender, RoutedEventArgs e) => SwitchTab(0);
        private void BtnTabRepairs_Click(object sender, RoutedEventArgs e) => SwitchTab(1);
        private void BtnTabCrypto_Click(object sender, RoutedEventArgs e) => SwitchTab(2);

        private void BtnSelectRecommendedDups_Click(object sender, RoutedEventArgs e)
        {
            foreach (var grp in _dupGroups)
                foreach (var copy in grp.RedundantCopies)
                    copy.IsChecked = copy.DefaultRecommended;
        }

        private void BtnDeselectAllDups_Click(object sender, RoutedEventArgs e)
        {
            foreach (var grp in _dupGroups)
                foreach (var copy in grp.RedundantCopies)
                    copy.IsChecked = false;
        }

        private async void BtnExecuteDuplicates_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var targets = _dupGroups
                    .SelectMany(g => g.RedundantCopies)
                    .Where(c => c.IsChecked)
                    .ToList();

                if (!targets.Any())
                {
                    MessageBox.Show(this, "휴지통으로 이동할 중복 사본을 1개 이상 선택해 주세요.", "안내", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var batchResult = _backupService.MoveBatchToTrash(
                    targets.Select(t => t.Cert),
                    "중복 인증서 사본 정리");

                if (batchResult.IsSuccess)
                {
                    int moved = batchResult.SucceededCount;
                    HasMadeChanges = true;
                    ActivityLogService.Instance.Log(
                        LogCategory.DELETE,
                        LogLevel.INFO,
                        "중복 인증서 사본 휴지통 정리",
                        $"중복 사본 {moved}건 안전 격리 보관 (원본 자동 보존)",
                        "Duplicate Scan",
                        "Trash",
                        moved);

                    await _refreshCallback();
                    RebuildDiagnostics();
                    ShowFeedback($"✅ 중복 사본 {moved}건을 안전하게 휴지통으로 이동했습니다.");
                }
                else
                {
                    var firstFail = batchResult.Failures.FirstOrDefault();
                    string tip = firstFail != null && !string.IsNullOrWhiteSpace(firstFail.ActionTip)
                        ? $"• {firstFail.ActionTip}"
                        : "• 사용 중인 프로그램이나 탐색기 창을 닫고 다시 시도해 주세요.";

                    ActivityLogService.Instance.Log(
                        LogCategory.DELETE,
                        LogLevel.ERROR,
                        "중복 인증서 사본 정리 실패" + (batchResult.RolledBack ? " (자동 롤백)" : ""),
                        batchResult.Message,
                        "Duplicate Scan",
                        "Trash",
                        batchResult.RequestedCount);

                    UserFriendlyMessageHelper.ShowErrorText(
                        batchResult.Message,
                        "중복 정리 오류 안내",
                        tip,
                        this);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"중복 인증서 정리 중 오류가 발생했습니다:\n{ex.Message}",
                    "중복 정리 오류 안내",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private async void BtnExecuteRepairs_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var targets = _repairCandidates.Where(r => r.IsChecked).ToList();
                if (!targets.Any())
                {
                    MessageBox.Show(this, "표준 위치로 복구할 인증서를 1개 이상 선택해 주세요.", "안내", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                // Ambiguity Gate: Block blind execution if SystemType or Tier is still unresolved
                var unresolvedItems = targets
                    .Where(t => t.HasUnresolvedSystemAmbiguity || t.HasUnresolvedTierAmbiguity)
                    .ToList();
                if (unresolvedItems.Any())
                {
                    string gateTrace = $"gate-{Guid.NewGuid().ToString("N").Substring(0, 8)}";
                    var lines = unresolvedItems.Select(u =>
                    {
                        var missing = new List<string>();
                        if (u.HasUnresolvedSystemAmbiguity) missing.Add("대상 체계(NPKI/GPKI/EPKI)");
                        if (u.HasUnresolvedTierAmbiguity) missing.Add("용도 등급(class1/class2)");
                        System.Diagnostics.Trace.WriteLine($"[KCert.UI.GateBlocked][{gateTrace}] {u.CommonName} | 누락=[{string.Join(",", missing)}] | {u.OidVerificationSummary}");
                        return $"• {u.CommonName}: {string.Join(", ", missing)} 선택 필요";
                    });
                    ActivityLogService.Instance.LogRepairAudit(
                        LogLevel.WARN,
                        "OID 체계·등급 모호성으로 자동 이동 보류",
                        string.Join(", ", unresolvedItems.Select(u => u.CommonName)),
                        gateTrace,
                        string.Join(" || ", unresolvedItems.Select(u => $"{u.CommonName}: {u.OidVerificationSummary}")),
                        unresolvedItems.FirstOrDefault()?.SourcePath ?? "Auto-Repair Gate",
                        "PendingUserSelection",
                        $"보류항목={unresolvedItems.Count}건",
                        unresolvedItems.Count);
                    MessageBox.Show(
                        this,
                        "체계 또는 등급이 자동 확정되지 않은 인증서가 선택되어 있습니다.\n" +
                        "각 항목 카드의 선택 상자에서 대상 체계/등급을 지정한 뒤 다시 실행해 주세요.\n\n" +
                        string.Join("\n", lines),
                        "분류 확인 필요 (자동 실행 보류)",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                // Explicit confirmation for missing private keys
                var missingKeyItems = targets.Where(t => t.HasMissingPrivateKeyRisk).ToList();
                if (missingKeyItems.Any())
                {
                    var confirmProceed = MessageBox.Show(
                        this,
                        $"개인키(.key) 미확정/누락 항목이 {missingKeyItems.Count}건 포함되어 있습니다.\n\n" +
                        "공개키 인증서 파일만 표준 위치로 이동됩니다. 계속 진행하시겠습니까?",
                        "개인키 누락 항목 확인",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (confirmProceed != MessageBoxResult.Yes)
                    {
                        string cancelTrace = $"risk-{Guid.NewGuid().ToString("N").Substring(0, 8)}";
                        System.Diagnostics.Trace.WriteLine($"[KCert.UI.RiskCancelled][{cancelTrace}] 사용자 사전확인 취소 (개인키누락={missingKeyItems.Count})");
                        ActivityLogService.Instance.LogRepairAudit(
                            LogLevel.INFO,
                            "개인키 누락 확인 단계에서 사용자 복구 취소",
                            string.Join(", ", targets.Select(t => t.CommonName).Take(3)),
                            cancelTrace,
                            $"개인키누락={missingKeyItems.Count}건",
                            targets.FirstOrDefault()?.SourcePath ?? string.Empty,
                            targets.FirstOrDefault()?.CanonicalPreviewPath ?? string.Empty,
                            "사용자 취소",
                            targets.Count);
                        return;
                    }
                }

                // Count upfront how many targets have an existing canonical certificate so ApplyToRemaining label is clear
                var conflictMap = new Dictionary<RepairCandidateVm, RepairConflictSummary>();
                foreach (var t in targets)
                {
                    t.RecalculatePreview();
                    var c = CertIntegrityDoctor.InspectDestinationConflicts(t.SourcePath, t.CanonicalPreviewPath, t.Cert?.DerFilePath);
                    if (c.HasConflict || c.HasIdenticalFiles)
                    {
                        conflictMap[t] = c;
                    }
                }

                bool trashOld = ChkTrashSourceAfterRepair.IsChecked == true;
                int repairedCount = 0;
                int keptExistingCount = 0;
                int skippedByUserCount = 0;
                int totalCopiedFiles = 0;
                int totalSkippedIdentical = 0;
                int totalConflictBackups = 0;
                var backupDirs = new List<string>();
                var failMessages = new List<string>();
                var succeededRepairs = new List<(RepairCandidateVm Item, string RepairedPath)>();
                var keepExistingTrashTargets = new List<RepairCandidateVm>();
                var batchProcessedHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                ExistingCertConflictDecision? batchConflictDecision = null;
                int remainingConflicts = conflictMap.Count;

                // Pass 1: Copy all selected non-standard certificates (or handle destination conflicts interactively)
                foreach (var item in targets)
                {
                    item.RecalculatePreview();
                    string normalizedPreview = (item.CanonicalPreviewPath ?? string.Empty).TrimEnd('\\', '/');
                    string currentDerHash = GetFingerprintKey(item.Cert);

                    bool forceOverwriteIdentical = false;
                    if (conflictMap.TryGetValue(item, out var conflict))
                    {
                        ExistingCertConflictDecision decision;
                        if (batchConflictDecision.HasValue)
                        {
                            decision = batchConflictDecision.Value;
                        }
                        else
                        {
                            bool srcHasKmPair = item.Diagnosis.FoundFiles.Any(f =>
                                f.StartsWith("kmCert", StringComparison.OrdinalIgnoreCase) ||
                                f.StartsWith("kmPri", StringComparison.OrdinalIgnoreCase) ||
                                f.Contains("_km.", StringComparison.OrdinalIgnoreCase) ||
                                f.Contains("_env.", StringComparison.OrdinalIgnoreCase));
                            string srcSha = ComputeDerSha256(item.Cert?.DerFilePath);
                            bool isIdentical = !conflict.HasConflict && conflict.HasIdenticalFiles;

                            var dlg = new ConflictResolutionDialog(
                                item.CommonName,
                                item.Cert?.AccurateIssuerName ?? string.Empty,
                                item.Cert?.NotAfter,
                                item.Cert?.HasPrivateKey ?? false,
                                srcHasKmPair,
                                item.SourcePath,
                                srcSha,
                                conflict.TargetSnapshot,
                                isIdentical,
                                remainingConflictCount: remainingConflicts)
                            {
                                Owner = this
                            };

                            bool? dlgRes = dlg.ShowDialog();
                            decision = dlgRes == true ? dlg.Decision : ExistingCertConflictDecision.Cancel;
                            if (dlgRes == true && dlg.ApplyToRemaining)
                            {
                                batchConflictDecision = decision;
                            }
                        }

                        remainingConflicts = Math.Max(0, remainingConflicts - 1);

                        if (decision == ExistingCertConflictDecision.Cancel)
                        {
                            skippedByUserCount++;
                            continue;
                        }

                        if (decision == ExistingCertConflictDecision.KeepExistingAndTrashSource)
                        {
                            keptExistingCount++;
                            if (item.Cert != null)
                            {
                                keepExistingTrashTargets.Add(item);
                            }
                            ActivityLogService.Instance.LogRepairAudit(
                                LogLevel.INFO,
                                "기존 표준 인증서 유지 선택 (비표준본 제거 예정)",
                                item.CommonName,
                                item.Diagnosis.TraceId,
                                item.OidVerificationSummary,
                                item.SourcePath,
                                item.CanonicalPreviewPath,
                                "표준 위치 기존 인증서 보존 후 비표준본 휴지통 이동");
                            continue;
                        }

                        forceOverwriteIdentical = true;
                    }

                    if (!forceOverwriteIdentical &&
                        !string.IsNullOrEmpty(normalizedPreview) &&
                        batchProcessedHashes.TryGetValue(normalizedPreview, out var seenHash) &&
                        string.Equals(seenHash, currentDerHash, StringComparison.OrdinalIgnoreCase))
                    {
                        repairedCount++;
                        totalSkippedIdentical++;
                        succeededRepairs.Add((item, item.CanonicalPreviewPath));
                        continue;
                    }

                    var options = new RepairOptions
                    {
                        OverrideSystemType = item.GetOverrideSystemType(),
                        OverrideIsClass1 = item.GetOverrideIsClass1(),
                        AllowMissingPrivateKey = true,
                        ForceOverwriteIdentical = forceOverwriteIdentical
                    };

                    var res = CertIntegrityDoctor.RepairToStandardHierarchy(
                        item.SourcePath,
                        item.DestinationRoot,
                        item.Cert?.DerFilePath,
                        options);

                    if (res.IsSuccess)
                    {
                        if (!string.IsNullOrEmpty(normalizedPreview))
                        {
                            batchProcessedHashes[normalizedPreview] = currentDerHash;
                        }
                        repairedCount++;
                        totalCopiedFiles += res.RepairedFileCount;
                        totalSkippedIdentical += res.IdenticalSkippedCount;
                        totalConflictBackups += res.ArchivedConflictCount;
                        if (!string.IsNullOrWhiteSpace(res.ConflictBackupDirectory))
                        {
                            backupDirs.Add(res.ConflictBackupDirectory);
                        }
                        succeededRepairs.Add((item, res.RepairedPath));

                        ActivityLogService.Instance.LogRepairAudit(
                            LogLevel.SUCCESS,
                            "비표준 인증서 폴더 자동 복구",
                            item.CommonName,
                            res.TraceId,
                            res.OidVerificationLog,
                            item.SourcePath,
                            res.RepairedPath,
                            res.Message + (!string.IsNullOrWhiteSpace(res.ConflictBackupDirectory) ? $" | 충돌백업={res.ConflictBackupDirectory}" : string.Empty));
                    }
                    else
                    {
                        ActivityLogService.Instance.LogRepairAudit(
                            LogLevel.ERROR,
                            "비표준 인증서 폴더 복구 실패",
                            item.CommonName,
                            res.TraceId,
                            res.OidVerificationLog,
                            item.SourcePath,
                            item.DestinationRoot,
                            res.Message + (res.RolledBack ? " (롤백완료)" : string.Empty));
                        failMessages.Add($"{item.CommonName}: {res.Message}" +
                            (!string.IsNullOrWhiteSpace(res.ActionTip) ? $" ({res.ActionTip})" : string.Empty));
                    }
                }

                // Pass 2A: Trash non-standard sources where user chose to keep existing canonical cert
                if (keepExistingTrashTargets.Any())
                {
                    var keepTrashCerts = keepExistingTrashTargets
                        .Where(k => k.Cert != null)
                        .Select(k => k.Cert!)
                        .Distinct()
                        .ToList();

                    if (keepTrashCerts.Count > 0)
                    {
                        var keepTrashRes = _backupService.MoveBatchToTrash(keepTrashCerts, "표준 위치 기존 인증서 유지 후 비표준본 제거");
                        if (!keepTrashRes.IsSuccess)
                        {
                            failMessages.Add(keepTrashRes.Message);
                        }
                    }
                }

                // Pass 2B: Quarantine repaired original files/folders atomically without disturbing unrepaired sibling certs
                if (trashOld && succeededRepairs.Any())
                {
                    var queuedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var repairedCertSet = new HashSet<CertificateItem>(succeededRepairs.Select(s => s.Item.Cert));
                    var certsToTrash = new List<CertificateItem>();

                    foreach (var (item, repairedPath) in succeededRepairs)
                    {
                        if (string.IsNullOrWhiteSpace(item.SourcePath) || !Directory.Exists(item.SourcePath)) continue;

                        try
                        {
                            string normSrc = Path.GetFullPath(item.SourcePath).TrimEnd('\\');
                            string normDst = string.IsNullOrWhiteSpace(repairedPath)
                                ? string.Empty
                                : Path.GetFullPath(repairedPath).TrimEnd('\\');

                            if (string.Equals(normSrc, normDst, StringComparison.OrdinalIgnoreCase)) continue;

                            bool hasUnrepairedSibling = _allCerts.Any(c =>
                                c != null &&
                                !repairedCertSet.Contains(c) &&
                                !string.IsNullOrWhiteSpace(c.DirectoryPath) &&
                                string.Equals(Path.GetFullPath(c.DirectoryPath).TrimEnd('\\'), normSrc, StringComparison.OrdinalIgnoreCase));

                            if (hasUnrepairedSibling && string.IsNullOrWhiteSpace(item.Cert?.DerFilePath))
                            {
                                failMessages.Add($"{item.CommonName}: 동일 폴더({item.SourcePath}) 내 미복구 인증서가 함께 있어 원본 폴더는 보존했습니다.");
                                continue;
                            }

                            string dedupeKey = !string.IsNullOrWhiteSpace(item.Cert?.DerFilePath)
                                ? Path.GetFullPath(item.Cert.DerFilePath)
                                : normSrc;
                            if (!queuedKeys.Add(dedupeKey)) continue;

                            if (item.Cert != null)
                            {
                                certsToTrash.Add(item.Cert);
                            }
                        }
                        catch (Exception ex)
                        {
                            failMessages.Add($"{item.CommonName} 원본 휴지통 준비 실패: {ex.Message}");
                        }
                    }

                    if (certsToTrash.Count > 0)
                    {
                        var trashResult = _backupService.MoveBatchToTrash(certsToTrash, "정위치 복구 후 원본 비표준 파일 정리");
                        if (trashResult.IsSuccess)
                        {
                            foreach (var qItem in trashResult.Items)
                            {
                                System.Diagnostics.Trace.WriteLine($"[KCert.UI.Quarantine] 원본격리={qItem.CertCommonName} | {qItem.OriginalDirectoryPath} -> SafetyTrash");
                                ActivityLogService.Instance.Log(
                                    LogCategory.DELETE,
                                    LogLevel.INFO,
                                    "정위치 복구 후 원본 비표준 항목 휴지통 이동",
                                    $"{qItem.CertCommonName}: {qItem.OriginalDirectoryPath} (대상={qItem.QuarantinedFiles.Count}개 파일)",
                                    qItem.OriginalDirectoryPath,
                                    "SafetyTrash");
                            }
                        }
                        else
                        {
                            System.Diagnostics.Trace.WriteLine($"[KCert.UI.QuarantineError] {trashResult.Message}");
                            failMessages.Add(trashResult.Message);
                        }
                    }
                }

                if (repairedCount > 0 || keptExistingCount > 0)
                {
                    HasMadeChanges = true;
                    await _refreshCallback();
                    RebuildDiagnostics();
                    var summaryParts = new List<string>();
                    if (repairedCount > 0) summaryParts.Add($"표준 복구 {repairedCount}건(복사 {totalCopiedFiles}개)");
                    if (totalSkippedIdentical > 0) summaryParts.Add($"동일 생략 {totalSkippedIdentical}개");
                    if (totalConflictBackups > 0) summaryParts.Add($"백업 덮어쓰기 {totalConflictBackups}개");
                    if (keptExistingCount > 0) summaryParts.Add($"기존 유지·비표준 제거 {keptExistingCount}건");
                    if (skippedByUserCount > 0) summaryParts.Add($"건너뜀 {skippedByUserCount}건");
                    ShowFeedback($"✅ 비표준 인증서 처리 완료: {string.Join(" · ", summaryParts)}.");
                }
                else if (skippedByUserCount > 0)
                {
                    ShowFeedback($"ℹ️ 충돌 확인에서 {skippedByUserCount}건을 건너뛰어 변경된 항목이 없습니다.");
                }

                if (failMessages.Any())
                {
                    MessageBox.Show(
                        this,
                        "일부 항목 복구 중 안내:\n\n" + string.Join("\n", failMessages),
                        "복구 결과 안내",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"폴더 정위치 복구 처리 중 오류가 발생했습니다:\n{ex.Message}",
                    "복구 오류 안내",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private static string ComputeDerSha256(string? derPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(derPath) || !File.Exists(derPath)) return string.Empty;
                using var sha = SHA256.Create();
                using var stream = File.OpenRead(derPath);
                var hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "");
            }
            catch
            {
                return string.Empty;
            }
        }

        private async void BtnOpenTreeCleanup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new FolderTreeCleanupDialog(refreshCallback: async () =>
                {
                    await _refreshCallback();
                    RebuildDiagnostics();
                })
                {
                    Owner = this
                };
                if (dlg.ShowDialog() == true || dlg.HasMadeChanges)
                {
                    HasMadeChanges = true;
                    await _refreshCallback();
                    RebuildDiagnostics();
                    ShowFeedback("🧹 인증서 폴더 트리 구조 정리를 완료했습니다.");
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "인증서 폴더 트리 정리 창 열기");
            }
        }

        private async void BtnDeleteMisplaced_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var targets = _repairCandidates.Where(r => r.IsChecked && r.Cert != null).ToList();
                if (!targets.Any())
                {
                    MessageBox.Show(this, "휴지통으로 삭제할 인증서를 1개 이상 선택해 주세요.", "안내", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var confirm = MessageBox.Show(
                    this,
                    $"선택한 위치 오류·비표준 인증서 {targets.Count}건을 휴지통으로 삭제(격리)하시겠습니까?\n(휴지통에서 언제든 원래 위치로 복원할 수 있습니다.)",
                    "위치 오류 인증서 삭제 확인",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes) return;

                var batchResult = _backupService.MoveBatchToTrash(
                    targets.Select(t => t.Cert),
                    "위치 오류·비표준 폴더 인증서 삭제 정리");

                if (batchResult.IsSuccess)
                {
                    int moved = batchResult.SucceededCount;
                    HasMadeChanges = true;
                    ActivityLogService.Instance.Log(
                        LogCategory.DELETE,
                        LogLevel.WARN,
                        "위치 오류·비표준 인증서 휴지통 삭제",
                        $"선택한 {moved}건 휴지통 안전 격리 보관",
                        "Misplaced Scan",
                        "Trash",
                        moved);

                    await _refreshCallback();
                    RebuildDiagnostics();
                    ShowFeedback($"🗑️ 위치 오류·비표준 인증서 {moved}건을 안전하게 휴지통으로 삭제(격리)했습니다.");
                }
                else
                {
                    var firstFail = batchResult.Failures.FirstOrDefault();
                    string tip = firstFail != null && !string.IsNullOrWhiteSpace(firstFail.ActionTip)
                        ? $"• {firstFail.ActionTip}"
                        : "• 사용 중인 프로그램이나 탐색기 창을 닫고 다시 시도해 주세요.";

                    ActivityLogService.Instance.Log(
                        LogCategory.DELETE,
                        LogLevel.ERROR,
                        "위치 오류 인증서 삭제 실패" + (batchResult.RolledBack ? " (자동 롤백)" : ""),
                        batchResult.Message,
                        "Misplaced Scan",
                        "Trash",
                        batchResult.RequestedCount);

                    UserFriendlyMessageHelper.ShowErrorText(
                        batchResult.Message,
                        "인증서 삭제 오류 안내",
                        tip,
                        this);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"위치 오류 인증서 삭제 중 오류가 발생했습니다:\n{ex.Message}",
                    "삭제 오류 안내",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void ShowFeedback(string message)
        {
            TxtFeedbackMessage.Text = message;
            BannerFeedback.Visibility = Visibility.Visible;
        }

        private void BtnDismissFeedback_Click(object sender, RoutedEventArgs e)
        {
            BannerFeedback.Visibility = Visibility.Collapsed;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = HasMadeChanges;
            Close();
        }
    }
}
