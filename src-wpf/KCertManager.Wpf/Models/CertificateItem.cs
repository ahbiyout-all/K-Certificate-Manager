using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using KCert.Core.Parser;

namespace KCertManager.Wpf.Models
{
    public enum CertCategory
    {
        GPKI,   // 행정전자서명 (정부/지자체)
        EPKI,   // 교육기관전자서명 (교육청/학교)
        NPKI,   // 금융/공동인증서 (은행/범용)
        UNKNOWN
    }

    public enum ExpiryStatus
    {
        Valid,        // 정상 유효
        ExpiringSoon, // 30일 이내 만료 임박
        Expired       // 기간 만료
    }

    public class CertificateItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _isRecentlyCopied;

        private int _indexNumber;
        public int IndexNumber
        {
            get => _indexNumber;
            set
            {
                if (_indexNumber != value)
                {
                    _indexNumber = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsRecentlyCopied
        {
            get => _isRecentlyCopied;
            set
            {
                if (_isRecentlyCopied != value)
                {
                    _isRecentlyCopied = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string CommonName { get; set; } = string.Empty;
        public string SubjectDn { get; set; } = string.Empty;
        public string IssuerName { get; set; } = string.Empty;
        public string CaSignatureName { get; set; } = string.Empty;
        public string SerialNumber { get; set; } = string.Empty;
        public DateTime NotBefore { get; set; }
        public DateTime NotAfter { get; set; }
        public CertCategory Category { get; set; } = CertCategory.NPKI;
        public string DirectoryPath { get; set; } = string.Empty;
        public string DerFilePath { get; set; } = string.Empty;
        public string KeyFilePath { get; set; } = string.Empty;
        public long DerFileSize { get; set; }
        public long KeyFileSize { get; set; }
        public bool HasPrivateKey => !string.IsNullOrEmpty(KeyFilePath) && File.Exists(KeyFilePath);
        public bool IsRemovableMedia { get; set; }
        public string DriveLetter { get; set; } = string.Empty;
        public string Organization { get; set; } = string.Empty;
        public string OrganizationalUnit { get; set; } = string.Empty;
        public string SignatureAlgorithm { get; set; } = "sha256RSA";
        public string PublicKeyAlgorithm { get; set; } = "RSA";
        public int PublicKeyBitLength { get; set; } = 2048;
        public CryptoSecurityPosture SecurityPosture { get; set; } = CryptoSecurityPosture.Standard2048Transition;

        public string PublicKeySpecText =>
            $"{(string.IsNullOrWhiteSpace(PublicKeyAlgorithm) ? "RSA" : PublicKeyAlgorithm)} {(PublicKeyBitLength > 0 ? PublicKeyBitLength : 2048)}-bit · {SignatureAlgorithm}";

        public string CryptoPostureLabel => SecurityPosture switch
        {
            CryptoSecurityPosture.Recommended3072 => "✓ 차세대 3072-bit+ 충족",
            CryptoSecurityPosture.LegacyWeak => "✕ 취약 규격 (즉시 교체 권장)",
            _ => "ⓘ 현행 2048-bit (2027.02 전환 예정)"
        };

        public string CryptoPostureDetailText => SecurityPosture switch
        {
            CryptoSecurityPosture.Recommended3072 => "2027.02 KISA 보안강도 상향 기준(RSA 3072-bit+)을 충족합니다.",
            CryptoSecurityPosture.LegacyWeak => "1024-bit 이하 또는 SHA-1 구형 서명이 감지되었습니다. 즉시 재발급을 권장합니다.",
            _ => "만료일까지 정상 사용 가능하며, 2027.02.15 이후 갱신 시 RSA 3072-bit로 전환됩니다."
        };

        public string CryptoPostureColorHex
        {
            get
            {
                bool isDark = ViewModels.MainViewModel.IsDarkThemeActive;
                return SecurityPosture switch
                {
                    CryptoSecurityPosture.Recommended3072 => isDark ? "#10B981" : "#16654B",
                    CryptoSecurityPosture.LegacyWeak => isDark ? "#F43F5E" : "#B92B47",
                    _ => isDark ? "#FBBF24" : "#8A530B"
                };
            }
        }

        public string PolicyUsage { get; set; } = "일반 공동인증서";
        public string PolicyOid { get; set; } = string.Empty;
        public bool IsPairIntegrityValid { get; set; } = true;
        public string IntegrityMessage { get; set; } = "정상";
        public string KeyEncryptionAlgorithm { get; set; } = "KISA SEED-CBC";
        public int KdfIterations { get; set; } = 2048;
        public bool IsSystemCa { get; set; }
        public bool IsInstitutional { get; set; }
        public bool IsExplicitPersonal { get; set; }
        public bool IsClass1 { get; set; }

        public bool IsClass1Path =>
            IsClass1 ||
            (!string.IsNullOrWhiteSpace(DirectoryPath) &&
             Regex.IsMatch(DirectoryPath.Replace('/', '\\'), @"(?:^|\\)class1(?:$|\\)", RegexOptions.IgnoreCase));

        public bool ShowClass1Badge => (IsClass1Path || IsInstitutional) && !IsSystemCa;

        public string Class1BadgeText => Category switch
        {
            CertCategory.EPKI => IsClass1Path ? "🎓 CLASS1 · 교육(EPKI)" : "🎓 교육(EPKI) 기관",
            CertCategory.GPKI => IsClass1Path ? "🏛️ CLASS1 · 공무원(GPKI)" : "🏛️ 공무원(GPKI) 기관",
            _ => IsClass1Path ? "🏢 CLASS1 · 기관" : "🏢 기관용"
        };

        public string Class1BadgeBgHex => Category switch
        {
            CertCategory.EPKI => "#115E59",
            CertCategory.GPKI => "#312E81",
            _ => "#334155"
        };

        public string Class1BadgeBorderHex => Category switch
        {
            CertCategory.EPKI => "#14B8A6",
            CertCategory.GPKI => "#6366F1",
            _ => "#64748B"
        };

        public string Class1BadgeFgHex => Category switch
        {
            CertCategory.EPKI => "#99F6E4",
            CertCategory.GPKI => "#C7D2FE",
            _ => "#E2E8F0"
        };

        public string Class1BadgeToolTip => Category switch
        {
            CertCategory.EPKI => IsCustomPath
                ? "교육기관(EPKI) 기관/특수목적 인증서 (현재 폴더 위치 오류 감지 — class1 표준 경로 이동 또는 삭제 권장)"
                : "교육기관(EPKI · 교육부/교육청/학교) 특수목적·기관(class1) 개인키 쌍 보유 인증서",
            CertCategory.GPKI => IsCustomPath
                ? "정부·행정기관(GPKI) 기관/특수목적 인증서 (현재 폴더 위치 오류 감지 — class1 표준 경로 이동 또는 삭제 권장)"
                : "정부·행정기관(GPKI · 공무원/관인) 특수목적·기관(class1) 개인키 쌍 보유 인증서",
            _ => "기관·전자관인·특수목적용(class1) 개인키 쌍 보유 인증서"
        };

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }

        private int _duplicateLocationsCount = 1;
        public int DuplicateLocationsCount
        {
            get => _duplicateLocationsCount;
            set
            {
                if (_duplicateLocationsCount != value)
                {
                    _duplicateLocationsCount = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasDuplicateLocations));
                    OnPropertyChanged(nameof(DuplicateBadgeText));
                }
            }
        }

        public bool HasDuplicateLocations => DuplicateLocationsCount > 1;
        public string DuplicateBadgeText => HasDuplicateLocations ? $"중복 {DuplicateLocationsCount}개소" : string.Empty;

        private string _duplicateLocationsDetails = string.Empty;
        public string DuplicateLocationsDetails
        {
            get => _duplicateLocationsDetails;
            set
            {
                if (_duplicateLocationsDetails != value)
                {
                    _duplicateLocationsDetails = value;
                    OnPropertyChanged();
                }
            }
        }

        public int RemainingDays
        {
            get
            {
                var endOfDay = NotAfter.Date.AddDays(1).AddSeconds(-1);
                if (NotAfter > endOfDay) endOfDay = NotAfter;
                return (int)Math.Ceiling((endOfDay - DateTime.Now).TotalDays);
            }
        }

        public static int ExpiryWarningDays { get; set; } = 30;

        public ExpiryStatus Status
        {
            get
            {
                var endOfDay = NotAfter.Date.AddDays(1).AddSeconds(-1);
                if (NotAfter > endOfDay) endOfDay = NotAfter;

                if (DateTime.Now > endOfDay || RemainingDays <= 0)
                    return ExpiryStatus.Expired;
                if (RemainingDays <= Math.Clamp(ExpiryWarningDays, 1, 365))
                    return ExpiryStatus.ExpiringSoon;
                return ExpiryStatus.Valid;
            }
        }

        public string StatusDisplayText => Status switch
        {
            ExpiryStatus.Expired => "✕ 만료됨",
            ExpiryStatus.ExpiringSoon => $"⚠️ 만료 임박 ({RemainingDays}일)",
            _ => "✓ 유효함"
        };

        public string StatusColorHex => Status switch
        {
            ExpiryStatus.Expired => "#F43F5E",
            ExpiryStatus.ExpiringSoon => "#F59E0B",
            _ => "#10B981"
        };

        public void NotifyExpiryStatusChanged()
        {
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(StatusDisplayText));
            OnPropertyChanged(nameof(StatusColorHex));
        }

        public string CategoryBadgeText
        {
            get
            {
                bool isUnnamed = CommonName.Contains("미지정") || CommonName.Contains("미식별");
                if (IsSystemCa)
                {
                    return Category switch
                    {
                        CertCategory.GPKI => "GPKI (시스템 CA)",
                        CertCategory.EPKI => "EPKI (시스템 CA)",
                        _ => "시스템 CA"
                    };
                }
                if (IsInstitutional)
                {
                    return Category switch
                    {
                        CertCategory.GPKI => "GPKI (기관용/관인)",
                        CertCategory.EPKI => "EPKI (교육기관용)",
                        _ => "기관용 공용"
                    };
                }
                if (isUnnamed)
                {
                    return Category switch
                    {
                        CertCategory.GPKI => "GPKI (명칭 미지정)",
                        CertCategory.EPKI => "EPKI (명칭 미지정)",
                        CertCategory.NPKI => "NPKI (명칭 미지정)",
                        _ => "미분류 / 명칭 미지정"
                    };
                }
                return Category switch
                {
                    CertCategory.GPKI => "GPKI (행정공무원)",
                    CertCategory.EPKI => "EPKI (교육/교원)",
                    CertCategory.NPKI => "NPKI (금융/공동)",
                    _ => "미분류/기타"
                };
            }
        }

        // Compatibility & Alias properties
        public string Name => CommonName;
        public string Issuer => AccurateIssuerName;
        public string UserDn => SubjectDn;
        public int DaysRemaining => RemainingDays;

        public string AccurateIssuerName
        {
            get
            {
                var raw = $"{IssuerName} {CaSignatureName} {SubjectDn}".ToLowerInvariant();
                if (raw.Contains("yessign") || raw.Contains("금융결제원") || raw.Contains("financial telecommunications"))
                    return "금융결제원 (yessign)";
                if (raw.Contains("signkorea") || raw.Contains("koscom") || raw.Contains("코스콤") || raw.Contains("사인코리아"))
                    return "(주)코스콤 (SignKorea)";
                if (raw.Contains("kica") || raw.Contains("signgate") || raw.Contains("한국정보인증"))
                    return "한국정보인증 (KICA)";
                if (raw.Contains("crosscert") || raw.Contains("한국전자인증"))
                    return "한국전자인증 (CrossCert)";
                if (raw.Contains("tradesign") || raw.Contains("한국무역정보통신") || raw.Contains("ktnet"))
                    return "한국무역정보통신 (TradeSign)";
                if (raw.Contains("gpki") || raw.Contains("government of korea") || raw.Contains("행정안전부") || raw.Contains("행정전자서명") || raw.Contains("ca134"))
                    return "행정안전부 행정전자서명인증센터 (GPKI)";
                if (raw.Contains("epki") || raw.Contains("korea education") || raw.Contains("교육부") || raw.Contains("ca974") || raw.Contains("ca973") || raw.Contains("keris") || raw.Contains("나이스"))
                    return "교육부 교육행정전자서명인증센터 (EPKI)";
                if (raw.Contains("mpki") || raw.Contains("국방전자서명") || raw.Contains("국방부"))
                    return "국방부 국방전자서명인증센터 (MPKI)";
                if (raw.Contains("대법원") || raw.Contains("사법부") || raw.Contains("ca128"))
                    return "대법원 사법전자서명인증센터";
                return string.IsNullOrWhiteSpace(IssuerName) ? "공동인증기관" : IssuerName;
            }
        }

        public string StorageLocationType => IsRemovableMedia ? "USB" : "컴퓨터";
        public string StorageLocationIcon => IsRemovableMedia ? "💾" : "💻";
        public string StorageLocationBadge => IsRemovableMedia ? $"💾 USB ({DriveLetter})" : $"💻 컴퓨터 ({DriveLetter})";
        public string StorageMediumName => IsRemovableMedia ? "이동식 USB 메모리" : "내장 로컬 디스크 (PC)";

        public string DriveLetterChar
        {
            get
            {
                if (string.IsNullOrWhiteSpace(DriveLetter)) return "C";
                var m = System.Text.RegularExpressions.Regex.Match(DriveLetter, @"([a-zA-Z])");
                return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "C";
            }
        }

        public string DriveFgColorHex => GetDriveFgColorHex(DriveLetterChar);
        public string StorageLocationBgColorHex => GetDriveBgColorHex(DriveLetterChar);
        public string StorageLocationBorderColorHex => GetDriveBorderColorHex(DriveLetterChar);
        public string StorageLocationFgColorHex => GetDriveFgColorHex(DriveLetterChar);
        public string StorageLocationTagBgHex => GetDriveTagBgHex(DriveLetterChar);
        public string StorageLocationTagFgHex => GetDriveTagFgHex(DriveLetterChar);

        public static string GetDriveBgColorHex(string letter)
        {
            return (letter ?? "C").ToUpperInvariant() switch
            {
                "C" => "#1E3A8A", // Royal Navy Blue
                "D" => "#0F766E", // Deep Teal Cyan
                "E" => "#FACC15", // Vivid Yellow (저장 위치 E: 노란색)
                "F" => "#B45309", // Amber Gold
                "G" => "#6D28D9", // Royal Violet Purple
                "H" => "#9F1239", // Crimson Rose
                "I" => "#86198F", // Vivid Fuchsia Magenta
                "J" => "#3F6212", // Olive Lime Green
                "K" => "#0369A1", // Sky Azure
                "L" => "#C2410C", // Burnt Orange
                "M" => "#334155", // Slate Steel
                "N" => "#9D174D", // Deep Pink Ruby
                "O" => "#3730A3", // Indigo Blue
                "P" => "#14532D", // Forest Deep Green
                "Q" => "#164E63", // Deep Cyan Aqua
                "R" => "#991B1B", // Ruby Red
                "S" => "#854D0E", // Golden Brown
                "T" => "#5B21B6", // Dark Violet
                "U" => "#064E3B", // Dark Emerald
                "V" => "#701A75", // Plum Wine
                "W" => "#115E59", // Midnight Teal
                "X" => "#1E293B", // Dark Charcoal Slate
                "Y" => "#92400E", // Warming Amber
                "Z" => "#1E3A8A", // Midnight Deep Blue
                _ => "#1E3A8A"
            };
        }

        public static string GetDriveBorderColorHex(string letter)
        {
            return (letter ?? "C").ToUpperInvariant() switch
            {
                "C" => "#3B82F6",
                "D" => "#14B8A6",
                "E" => "#CA8A04",
                "F" => "#F59E0B",
                "G" => "#8B5CF6",
                "H" => "#F43F5E",
                "I" => "#D946EF",
                "J" => "#84CC16",
                "K" => "#0EA5E9",
                "L" => "#F97316",
                "M" => "#64748B",
                "N" => "#EC4899",
                "O" => "#6366F1",
                "P" => "#22C55E",
                "Q" => "#06B6D4",
                "R" => "#EF4444",
                "S" => "#EAB308",
                "T" => "#7C3AED",
                "U" => "#059669",
                "V" => "#A855F7",
                "W" => "#0D9488",
                "X" => "#475569",
                "Y" => "#D97706",
                "Z" => "#2563EB",
                _ => "#3B82F6"
            };
        }

        public static string GetDriveTagBgHex(string letter)
        {
            return (letter ?? "C").ToUpperInvariant() switch
            {
                "C" => "#172554",
                "D" => "#042F2E",
                "E" => "#422006",
                "F" => "#451A03",
                "G" => "#2E1065",
                "H" => "#4C0519",
                "I" => "#4A044E",
                "J" => "#1A2E05",
                "K" => "#082F49",
                "L" => "#431407",
                "M" => "#0F172A",
                "N" => "#500724",
                "O" => "#1E1B4B",
                "P" => "#052E16",
                "Q" => "#083344",
                "R" => "#450A0A",
                "S" => "#422006",
                "T" => "#2E1065",
                "U" => "#022C22",
                "V" => "#3B0764",
                "W" => "#042F2E",
                "X" => "#020617",
                "Y" => "#451A03",
                "Z" => "#0F172A",
                _ => "#172554"
            };
        }

        public static string GetDriveFgColorHex(string letter)
        {
            return (letter ?? "C").ToUpperInvariant() switch
            {
                "E" => "#1C1917", // Deep Espresso Charcoal on #FACC15 Yellow (AAA >= 11:1)
                _ => "#FFFFFF"
            };
        }

        public static string GetDriveTagFgHex(string letter)
        {
            return (letter ?? "C").ToUpperInvariant() switch
            {
                "E" => "#FEF08A", // Bright Soft Yellow on #422006 Inner Chip (AAA >= 13:1)
                _ => "#FFFFFF"
            };
        }

        /// <summary>
        /// 실제 공공 행정 실무 환경에서 거의 사용되지 않는 AppData\LocalLow\GPKI 예외 경로인지 여부
        /// </summary>
        public bool IsRareLocalLowGpkiPath
        {
            get
            {
                if (string.IsNullOrWhiteSpace(DirectoryPath)) return false;
                string p = DirectoryPath.Replace('/', '\\').ToUpperInvariant();
                return Regex.IsMatch(p, @"\\APPDATA\\LOCALLOW\\GPKI(?:$|\\)");
            }
        }

        private CertSystemType ToCoreSystemType() => Category switch
        {
            CertCategory.GPKI => CertSystemType.GPKI,
            CertCategory.EPKI => CertSystemType.EPKI,
            CertCategory.NPKI => CertSystemType.NPKI,
            _ => CertSystemType.Unknown
        };

        public KCert.Core.Discovery.CertLocationScanner.CertPathValidationResult PathValidation =>
            KCert.Core.Discovery.CertLocationScanner.ValidateCertificatePath(
                DirectoryPath,
                ToCoreSystemType(),
                IsInstitutional,
                IsExplicitPersonal,
                IsSystemCa,
                IsRemovableMedia);

        public bool IsStandardPath => PathValidation.IsValid;

        public bool IsCustomPath => !IsStandardPath;

        public string StandardLocationBadgeText => PathValidation.ShortBadge;

        public string LocationIssueTitle => PathValidation.IssueTitle;

        public string LocationNoticeText =>
            IsStandardPath
                ? (IsClass1Path
                    ? "기관·특수목적용(class1) 표준 인증서 위치입니다. (개인키 쌍 보유 확인됨)"
                    : "일반 인증서 프로그램(은행/정부)이 정상 인식하는 표준 위치입니다.")
                : PathValidation.Reason;

        public string RecommendedStandardPath
        {
            get
            {
                if (string.IsNullOrWhiteSpace(DirectoryPath)) return string.Empty;
                try
                {
                    string destRoot = KCert.Core.Diagnostics.CertIntegrityDoctor.ResolveCanonicalDestinationRoot(
                        ToCoreSystemType(),
                        DirectoryPath,
                        DriveLetter,
                        IsRemovableMedia);

                    string leaf = Path.GetFileName(DirectoryPath.TrimEnd('\\', '/')) ?? string.Empty;
                    bool badContainer = string.IsNullOrWhiteSpace(leaf) ||
                                        leaf.Equals("NPKI", StringComparison.OrdinalIgnoreCase) ||
                                        leaf.Equals("GPKI", StringComparison.OrdinalIgnoreCase) ||
                                        leaf.Equals("EPKI", StringComparison.OrdinalIgnoreCase) ||
                                        leaf.Equals("class1", StringComparison.OrdinalIgnoreCase) ||
                                        leaf.Equals("class2", StringComparison.OrdinalIgnoreCase) ||
                                        leaf.Equals("Certificate", StringComparison.OrdinalIgnoreCase) ||
                                        leaf.Equals("USER", StringComparison.OrdinalIgnoreCase);

                    if (Category == CertCategory.UNKNOWN)
                    {
                        return "체계(NPKI/GPKI/EPKI) 판별 필요 — [표준 폴더로 이동] 또는 [잘못된 폴더 자동 복구]에서 확인";
                    }

                    string classTier = (IsInstitutional || (IsClass1Path && !IsExplicitPersonal)) ? "class1" : "class2";
                    if (Category == CertCategory.GPKI || Category == CertCategory.EPKI)
                    {
                        string cnLeaf = (!badContainer && leaf.StartsWith("cn=", StringComparison.OrdinalIgnoreCase))
                            ? leaf
                            : (!string.IsNullOrWhiteSpace(CommonName) ? "cn=" + CommonName.Trim() : "user");
                        return Path.Combine(destRoot, Category.ToString(), "Certificate", classTier, cnLeaf);
                    }

                    string caDir = "yessign";
                    string upperPath = DirectoryPath.ToUpperInvariant();
                    string upperIssuer = (IssuerName ?? string.Empty).ToUpperInvariant();
                    if (upperPath.Contains("SIGNKOREA") || upperIssuer.Contains("SIGNKOREA") || upperIssuer.Contains("코스콤")) caDir = "SignKorea";
                    else if (upperPath.Contains("KICA") || upperIssuer.Contains("KICA") || upperIssuer.Contains("한국정보인증")) caDir = "KICA";
                    else if (upperPath.Contains("CROSSCERT") || upperIssuer.Contains("CROSSCERT") || upperIssuer.Contains("한국전자인증")) caDir = "CrossCert";
                    else if (upperPath.Contains("TRADESIGN") || upperIssuer.Contains("TRADESIGN") || upperIssuer.Contains("무역")) caDir = "TradeSign";

                    string npkiLeaf = !badContainer
                        ? leaf
                        : (!string.IsNullOrWhiteSpace(SubjectDn) ? SubjectDn : $"cn={CommonName}");
                    return Path.Combine(destRoot, "NPKI", caDir, "USER", npkiLeaf);
                }
                catch
                {
                    return string.Empty;
                }
            }
        }

        /// <summary>
        /// 전송 창 등에서 원본 보관함의 체크 상태(IsSelected)와 이벤트 구독이 섞이지 않도록 독립된 복제본을 생성합니다.
        /// </summary>
        public CertificateItem CreateIsolatedCopy()
        {
            var copy = (CertificateItem)MemberwiseClone();
            copy.PropertyChanged = null;
            copy._isSelected = false;
            copy._indexNumber = 0;
            copy._duplicateLocationsCount = 1;
            copy._duplicateLocationsDetails = string.Empty;
            return copy;
        }
    }
}
