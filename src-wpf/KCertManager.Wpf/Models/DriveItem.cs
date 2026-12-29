using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace KCertManager.Wpf.Models
{
    public class DriveItem : INotifyPropertyChanged
    {
        private int _certificateCount;

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public string Name { get; set; } = string.Empty; // e.g., "E:\"
        public string VolumeLabel { get; set; } = string.Empty;
        public long TotalSize { get; set; }
        public long FreeSpace { get; set; }
        public bool IsRemovable { get; set; }
        public bool IsReady { get; set; }
        public bool IsCdRom { get; set; }
        public DriveType DriveType { get; set; } = DriveType.Fixed;
        public bool IsFixed => !IsRemovable && !IsCdRom;
        public bool IsWritable => !IsCdRom && IsReady;

        public int CertificateCount
        {
            get => _certificateCount;
            set
            {
                if (_certificateCount != value)
                {
                    _certificateCount = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsEmptyUsb));
                    OnPropertyChanged(nameof(StatusBadgeText));
                    OnPropertyChanged(nameof(CapacityCertText));
                    OnPropertyChanged(nameof(BackupButtonText));
                    OnPropertyChanged(nameof(DisplayName));
                }
            }
        }

        public string DeviceKind { get; set; } = "usb_flash"; // "external_ssd", "fast_usb", "usb_flash", "internal_fixed"
        public string DeviceKindName { get; set; } = "이동식 USB 메모리"; // "외장 SSD", "고속 USB 메모리", "이동식 USB 메모리", "내장 디스크"

        // Hardware details (NVMe / SATA / USB, SSD vs HDD)
        public string BusType { get; set; } = "USB"; // "NVMe", "SATA", "USB", "SCSI", "IDE"
        public string DiskMediaType { get; set; } = "Flash"; // "SSD", "HDD", "Flash"
        public string PhysicalModel { get; set; } = string.Empty; // e.g., "Samsung SSD 980 PRO 1TB", "WDC WD10EZEX"
        public string PhysicalPortDetail { get; set; } = "이동식 USB 메모리"; // "내장 NVMe M.2 SSD", "내장 SATA3 SSD", "내장 SATA HDD", "외장 USB SSD", "이동식 USB 메모리"
        public string FileSystem { get; set; } = "NTFS";
        public string VolumeSerialNumber { get; set; } = string.Empty;

        public bool IsNvme => BusType.Equals("NVMe", StringComparison.OrdinalIgnoreCase);
        public bool IsSata => BusType.Equals("SATA", StringComparison.OrdinalIgnoreCase);
        public bool IsSsd => DiskMediaType.Equals("SSD", StringComparison.OrdinalIgnoreCase);
        public bool IsHdd => DiskMediaType.Equals("HDD", StringComparison.OrdinalIgnoreCase);

        public string BackupButtonText => IsCdRom ? "읽기 전용 (백업 불가)" : $"⚡ 이 {DeviceKindName}로 백업";

        public bool IsEmptyUsb => IsRemovable && !IsCdRom && IsReady && CertificateCount == 0;

        public string DriveLetterChar
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Name)) return "C";
                var m = System.Text.RegularExpressions.Regex.Match(Name, @"([a-zA-Z])");
                return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "C";
            }
        }

        public string DriveBgColorHex => CertificateItem.GetDriveBgColorHex(DriveLetterChar);
        public string DriveBorderColorHex => CertificateItem.GetDriveBorderColorHex(DriveLetterChar);
        public string DriveFgColorHex => CertificateItem.GetDriveFgColorHex(DriveLetterChar);
        public string DriveTagBgHex => CertificateItem.GetDriveTagBgHex(DriveLetterChar);
        public string DriveTagFgHex => CertificateItem.GetDriveTagFgHex(DriveLetterChar);

        public static string GetDriveBgColorHex(string letter) => CertificateItem.GetDriveBgColorHex(letter);
        public static string GetDriveBorderColorHex(string letter) => CertificateItem.GetDriveBorderColorHex(letter);
        public static string GetDriveFgColorHex(string letter) => CertificateItem.GetDriveFgColorHex(letter);
        public static string GetDriveTagBgHex(string letter) => CertificateItem.GetDriveTagBgHex(letter);
        public static string GetDriveTagFgHex(string letter) => CertificateItem.GetDriveTagFgHex(letter);

        public string DeviceTypeBadgeText => IsRemovable ? "이동식 USB" : "로컬 디스크";
        public string DeviceTypeBgHex => IsRemovable ? "#065F46" : "#1E3A8A";
        public string DeviceTypeBorderHex => IsRemovable ? "#10B981" : "#3B82F6";
        public string DeviceTypeFgHex => IsRemovable ? "#A7F3D0" : "#BFDBFE";
        public string FormattedTitle => string.IsNullOrEmpty(VolumeLabel) ? Name : $"{Name} [{VolumeLabel}]";
        public string CapacityText => FormattedFreeSpace;
        public string CapacityCertText
        {
            get
            {
                var certInfo = CertificateCount > 0 ? $" · 인증서 {CertificateCount}개" : " · 빈 저장소";
                return $"({FormattedShortFreeSpace}{certInfo})";
            }
        }

        public string StatusBadgeText
        {
            get
            {
                if (IsCdRom) return "CD/DVD 읽기 전용 (기록 불가)";
                if (!IsReady) return "장치 준비 안 됨";
                if (CertificateCount == 0) return $"인증서 없음 (빈 {DeviceKindName})";
                return $"인증서 {CertificateCount}개 보관 중";
            }
        }

        public override string ToString() => DisplayName;

        public string DisplayName
        {
            get
            {
                var labelPart = string.IsNullOrEmpty(VolumeLabel) ? "" : $" [{VolumeLabel}]";
                if (IsCdRom) return $"{Name}{labelPart} (가상/물리 CD-ROM 읽기 전용)";
                if (!IsReady) return $"{Name}{labelPart} ({PhysicalPortDetail} - 준비 안 됨)";
                
                var certInfo = CertificateCount > 0 ? $" · 인증서 {CertificateCount}개" : " · 빈 저장소";
                return $"{Name}{labelPart} ({FormattedShortFreeSpace}{certInfo})";
            }
        }

        public string FormattedShortFreeSpace
        {
            get
            {
                if (!IsReady) return "오프라인";
                if (IsCdRom) return "읽기 전용";
                return $"{FreeSpace / (1024.0 * 1024 * 1024):F1} GB 여유";
            }
        }

        public string FormattedFreeSpace
        {
            get
            {
                if (IsCdRom) return "(CD/DVD-ROM 읽기 전용 매체)";
                if (!IsReady) return "(드라이브 준비 안 됨 또는 디스크 점검 필요)";
                if (TotalSize <= 0) return $"{FreeSpace / (1024.0 * 1024 * 1024):F1} GB 사용 가능";
                return $"{FreeSpace / (1024.0 * 1024 * 1024):F1} GB 여유 / {TotalSize / (1024.0 * 1024 * 1024):F1} GB";
            }
        }
    }
}
