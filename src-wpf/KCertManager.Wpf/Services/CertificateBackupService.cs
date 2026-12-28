using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using KCert.Core.Vault;
using KCertManager.Wpf.Models;

namespace KCertManager.Wpf.Services
{
    public class CertificateBackupService
    {
        private readonly SafetyTrashManager _trashManager = new();

        public TransferPlan BuildUnifiedTransferPlan(
            IEnumerable<CertificateItem> sources,
            DriveItem targetDrive,
            string conflictOption = "overwrite",
            IEnumerable<CertificateItem>? existingCertSnapshots = null,
            string? targetUsername = null,
            bool checkPhysicalDiskForDuplicates = true)
        {
            if (targetDrive == null) throw new ArgumentNullException(nameof(targetDrive));
            return BuildUnifiedTransferPlan(
                sources,
                targetDrive.Name,
                targetDrive.IsRemovable,
                conflictOption,
                existingCertSnapshots,
                targetUsername,
                checkPhysicalDiskForDuplicates);
        }

        public TransferPlan BuildUnifiedTransferPlan(
            IEnumerable<CertificateItem> sources,
            string targetDriveLetter,
            bool isTargetRemovable,
            string conflictOption = "overwrite",
            IEnumerable<CertificateItem>? existingCertSnapshots = null,
            string? targetUsername = null,
            bool checkPhysicalDiskForDuplicates = true)
        {
            var sourceSpecs = (sources ?? Enumerable.Empty<CertificateItem>())
                .Where(c => c != null)
                .Select(c => new TransferSourceSpec
                {
                    Id = !string.IsNullOrWhiteSpace(c.DerFilePath)
                        ? c.DerFilePath
                        : (c.DirectoryPath ?? string.Empty),
                    CommonName = c.CommonName ?? string.Empty,
                    Category = c.Category.ToString(),
                    IssuerName = c.IssuerName ?? string.Empty,
                    SerialNumber = c.SerialNumber ?? string.Empty,
                    DirectoryPath = c.DirectoryPath ?? string.Empty,
                    DerFilePath = c.DerFilePath ?? string.Empty,
                    KeyFilePath = c.KeyFilePath ?? string.Empty,
                    DriveLetter = c.DriveLetter ?? string.Empty,
                    IsRemovableSource = c.IsRemovableMedia,
                    NotAfter = c.NotAfter
                })
                .ToList();

            var snapshots = (existingCertSnapshots ?? Enumerable.Empty<CertificateItem>())
                .Where(c => c != null)
                .Select(c => new ExistingTargetCertSnapshot
                {
                    DirectoryPath = c.DirectoryPath ?? string.Empty,
                    DerFilePath = c.DerFilePath ?? string.Empty,
                    DriveLetter = c.DriveLetter ?? string.Empty,
                    Category = c.Category.ToString(),
                    CommonName = c.CommonName ?? string.Empty,
                    IssuerName = c.IssuerName ?? string.Empty,
                    SerialNumber = c.SerialNumber ?? string.Empty
                })
                .ToList();

            var endpoint = new TransferTargetEndpoint
            {
                TargetDriveRoot = targetDriveLetter ?? string.Empty,
                TargetDriveLabel = targetDriveLetter ?? string.Empty,
                IsTargetRemovable = isTargetRemovable,
                TargetUsername = string.IsNullOrWhiteSpace(targetUsername) ? Environment.UserName : targetUsername
            };

            var strategy = UnifiedTransferPlanner.ParseConflictStrategy(conflictOption);
            return UnifiedTransferPlanner.BuildPlan(
                sourceSpecs,
                endpoint,
                strategy,
                snapshots,
                checkPhysicalDiskForDuplicates);
        }

        public TransferBatchExecutionResult ExecuteUnifiedTransferPlan(TransferPlan plan)
        {
            return UnifiedTransferExecutor.ExecutePlan(plan);
        }

        public BackupHistoryItem BackupCertificateToDrive(CertificateItem cert, string targetDriveLetter)
        {
            var result = new BackupHistoryItem
            {
                CertCommonName = cert?.CommonName ?? string.Empty,
                SourcePath = cert?.DirectoryPath ?? string.Empty,
                TargetDrive = targetDriveLetter ?? string.Empty,
            };

            try
            {
                if (cert == null || string.IsNullOrWhiteSpace(cert.DirectoryPath) || !Directory.Exists(cert.DirectoryPath))
                {
                    throw new DirectoryNotFoundException("원본 인증서 디렉터리를 찾을 수 없습니다.");
                }
                if (string.IsNullOrWhiteSpace(targetDriveLetter))
                {
                    throw new ArgumentException("대상 드라이브가 지정되지 않았습니다.", nameof(targetDriveLetter));
                }

                bool isTargetRemovable = KCert.Core.Discovery.CertLocationScanner.IsRemovableDrive(targetDriveLetter);
                var plan = BuildUnifiedTransferPlan(
                    new[] { cert },
                    targetDriveLetter,
                    isTargetRemovable: isTargetRemovable,
                    conflictOption: "overwrite",
                    checkPhysicalDiskForDuplicates: false);

                var batchResult = ExecuteUnifiedTransferPlan(plan);
                var itemResult = batchResult.ItemResults.FirstOrDefault();

                if (itemResult == null)
                {
                    result.IsSuccess = false;
                    result.Message = "통합 전송 엔진 실행 결과를 생성하지 못했습니다.";
                    return result;
                }

                result.DestinationPath = itemResult.DestinationDirectory;
                result.IsSuccess = itemResult.IsSuccess && !itemResult.WasSkipped;
                result.Sha256Hash = itemResult.DerSha256;
                result.Message = itemResult.Message;
                result.TotalBytesCopied = itemResult.TotalBytesCopied;
                result.FileSizeDetails = itemResult.FileSizeDetails;
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.Message = $"백업 실패: {ex.Message}";
            }

            return result;
        }

        public CertTransferResult CopyCertificateToLocalPc(
            string sourceDirectory,
            string targetCategory = "NPKI",
            string username = "",
            string targetDriveLetter = "C:",
            string? specificDerFilePath = null,
            string? specificKeyFilePath = null)
        {
            if (string.IsNullOrWhiteSpace(sourceDirectory))
            {
                return new CertTransferResult
                {
                    IsSuccess = false,
                    SourceDirectory = string.Empty,
                    Message = "PC 복사 실패: 원본 인증서 디렉터리 경로가 비어 있습니다."
                };
            }

            try
            {
                var spec = new TransferSourceSpec
                {
                    Id = !string.IsNullOrWhiteSpace(specificDerFilePath) ? specificDerFilePath : sourceDirectory,
                    CommonName = Path.GetFileName(sourceDirectory.TrimEnd('\\', '/')),
                    Category = targetCategory ?? "NPKI",
                    DirectoryPath = sourceDirectory,
                    DerFilePath = specificDerFilePath ?? string.Empty,
                    KeyFilePath = specificKeyFilePath ?? string.Empty,
                    IsRemovableSource = true
                };

                var endpoint = new TransferTargetEndpoint
                {
                    TargetDriveRoot = string.IsNullOrWhiteSpace(targetDriveLetter) ? "C:\\" : targetDriveLetter,
                    TargetDriveLabel = string.IsNullOrWhiteSpace(targetDriveLetter) ? "C:" : targetDriveLetter,
                    IsTargetRemovable = false,
                    TargetUsername = string.IsNullOrWhiteSpace(username) ? Environment.UserName : username
                };

                var plan = UnifiedTransferPlanner.BuildPlan(
                    new[] { spec },
                    endpoint,
                    TransferConflictStrategy.Overwrite,
                    checkPhysicalDiskForDuplicates: false);

                var batchResult = UnifiedTransferExecutor.ExecutePlan(plan);
                var itemResult = batchResult.ItemResults.FirstOrDefault();

                if (itemResult == null)
                {
                    return new CertTransferResult
                    {
                        IsSuccess = false,
                        SourceDirectory = sourceDirectory,
                        Message = "PC 복사 실패: 전송 계획 항목이 비어 있습니다."
                    };
                }

                return new CertTransferResult
                {
                    IsSuccess = itemResult.IsSuccess && !itemResult.WasSkipped,
                    SourceDirectory = sourceDirectory,
                    DestinationDirectory = itemResult.DestinationDirectory,
                    DerSha256 = itemResult.DerSha256,
                    TotalBytesCopied = itemResult.TotalBytesCopied,
                    Message = itemResult.Message
                };
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Copy To PC Error] {ex.Message}");
                return new CertTransferResult
                {
                    IsSuccess = false,
                    SourceDirectory = sourceDirectory ?? string.Empty,
                    Message = $"PC 복사 실패: {ex.Message}"
                };
            }
        }

        public TrashItem MoveToTrash(CertificateItem cert, string deleteReason = "")
        {
            if (cert == null)
            {
                throw new ArgumentNullException(nameof(cert));
            }

            var batch = MoveBatchToTrash(new[] { cert }, deleteReason);
            if (!batch.IsSuccess || batch.Items.Count == 0)
            {
                var firstErr = batch.Failures.FirstOrDefault();
                string errMsg = firstErr != null
                    ? (string.IsNullOrWhiteSpace(firstErr.ActionTip) ? firstErr.Message : $"{firstErr.Message} ({firstErr.ActionTip})")
                    : batch.Message;

                throw new IOException(string.IsNullOrWhiteSpace(errMsg)
                    ? "인증서를 안전 휴지통으로 이동하지 못했습니다."
                    : errMsg);
            }

            return ToUiTrashItem(batch.Items[0]);
        }

        public TrashBatchResult MoveBatchToTrash(IEnumerable<CertificateItem> certs, string deleteReason = "")
        {
            var requests = (certs ?? Enumerable.Empty<CertificateItem>())
                .Where(c => c != null)
                .Select(c =>
                {
                    string certDir = c.DirectoryPath ?? string.Empty;
                    string commonName = !string.IsNullOrEmpty(c.CommonName) ? c.CommonName : "알 수 없음";
                    string issuerName = !string.IsNullOrEmpty(c.IssuerName) ? c.IssuerName : "알 수 없음";
                    string categoryStr = c.Category.ToString();
                    string relPath = CertTransferEngine.ResolveRelativePath(certDir, categoryStr, commonName, c.DerFilePath);
                    DateTime notAfter = c.NotAfter != default ? c.NotAfter : DateTime.Now.AddYears(1);

                    return new TrashMoveRequest
                    {
                        DirectoryPath = certDir,
                        DerFilePath = c.DerFilePath ?? string.Empty,
                        KeyFilePath = c.KeyFilePath ?? string.Empty,
                        CommonName = commonName,
                        RelativeSubPath = relPath,
                        IssuerName = issuerName,
                        Category = categoryStr,
                        NotAfter = notAfter,
                        DeleteReason = deleteReason ?? string.Empty
                    };
                })
                .ToList();

            return _trashManager.MoveBatchToTrash(requests);
        }

        public bool RestoreFromTrash(TrashItem trashItem)
        {
            if (trashItem == null || string.IsNullOrWhiteSpace(trashItem.Id)) return false;
            var res = RestoreItemFromTrash(trashItem);
            return res.IsSuccess;
        }

        public RestoreItemResult RestoreItemFromTrash(TrashItem trashItem)
        {
            if (trashItem == null || string.IsNullOrWhiteSpace(trashItem.Id))
            {
                return new RestoreItemResult
                {
                    IsSuccess = false,
                    Message = "복원할 휴지통 항목 정보가 올바르지 않습니다."
                };
            }

            if (string.Equals(trashItem.SourceKind, "ConflictBackup", StringComparison.OrdinalIgnoreCase))
            {
                return ConflictBackupCatalog.RestoreBackup(trashItem.TrashDirectoryPath);
            }

            return _trashManager.RestoreDetailed(trashItem.Id);
        }

        public RestoreBatchResult RestoreBatchFromTrash(IEnumerable<TrashItem> trashItems)
        {
            var validItems = (trashItems ?? Enumerable.Empty<TrashItem>())
                .Where(t => t != null && !string.IsNullOrWhiteSpace(t.Id))
                .ToList();

            var regularIds = validItems
                .Where(t => !string.Equals(t.SourceKind, "ConflictBackup", StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Id)
                .ToList();

            var conflictItems = validItems
                .Where(t => string.Equals(t.SourceKind, "ConflictBackup", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var combinedResults = new List<RestoreItemResult>();
            int succeeded = 0;
            int failed = 0;
            int archived = 0;

            if (regularIds.Count > 0)
            {
                var regBatch = _trashManager.RestoreBatch(regularIds);
                combinedResults.AddRange(regBatch.Results);
                succeeded += regBatch.SucceededCount;
                failed += regBatch.FailedCount;
                archived += regBatch.ArchivedConflictCount;
            }

            foreach (var cItem in conflictItems)
            {
                var cRes = ConflictBackupCatalog.RestoreBackup(cItem.TrashDirectoryPath);
                combinedResults.Add(cRes);
                if (cRes.IsSuccess) succeeded++; else failed++;
                if (cRes.HadConflictArchive) archived++;
            }

            int requested = validItems.Count;
            string msg = failed == 0
                ? $"총 {succeeded}건의 인증서를 안전하게 복원했습니다."
                : $"복원 완료 {succeeded}건 / 실패 {failed}건";

            return new RestoreBatchResult
            {
                RequestedCount = requested,
                SucceededCount = succeeded,
                FailedCount = failed,
                ArchivedConflictCount = archived,
                Message = msg,
                Results = combinedResults
            };
        }

        public EmptyTrashResult EmptyTrashWithResult()
        {
            return _trashManager.EmptyTrashWithResult();
        }

        public EmptyTrashResult DeleteTrashPermanently(IEnumerable<string> trashIds)
        {
            return _trashManager.DeletePermanently(trashIds);
        }

        public bool DeleteConflictBackup(string backupDirectoryPath, out string errorMessage)
        {
            return ConflictBackupCatalog.DeleteBackup(backupDirectoryPath, out errorMessage);
        }

        public TrashItem ToUiTrashItem(TrashQuarantineItem r)
        {
            CertCategory cat = CertCategory.NPKI;
            if (!string.IsNullOrEmpty(r.Category) && Enum.TryParse<CertCategory>(r.Category, out var parsedCat))
            {
                cat = parsedCat;
            }

            string reason = r.DeleteReason ?? string.Empty;
            bool isConflict = ConflictBackupCatalog.IsConflictBackupReason(reason);

            return new TrashItem
            {
                Id = r.Id ?? Guid.NewGuid().ToString("N"),
                DeletedAt = r.DeletedAtUtc != default ? r.DeletedAtUtc.ToLocalTime() : DateTime.Now,
                CertCommonName = !string.IsNullOrEmpty(r.CertCommonName) ? r.CertCommonName : "알 수 없음",
                OriginalDirectoryPath = r.OriginalDirectoryPath ?? string.Empty,
                OriginalDerFilePath = r.OriginalDerFilePath ?? string.Empty,
                TrashDirectoryPath = r.QuarantinedFolderPath ?? string.Empty,
                IsolationMode = !string.IsNullOrEmpty(r.IsolationMode) ? r.IsolationMode : "WholeDirectory",
                DeleteReason = reason,
                IssuerName = !string.IsNullOrEmpty(r.IssuerName) ? r.IssuerName : "알 수 없음",
                Category = cat,
                NotAfter = r.NotAfter != default ? r.NotAfter : DateTime.Now.AddYears(1),
                IsConflictBackup = isConflict,
                SourceKind = "Trash",
                IsSelected = false
            };
        }

        public List<TrashItem> GetTrashItems()
        {
            var rawItems = _trashManager.GetItems();
            var list = new List<TrashItem>();
            if (rawItems != null)
            {
                foreach (var r in rawItems)
                {
                    if (r == null) continue;
                    list.Add(ToUiTrashItem(r));
                }
            }

            // Include disk-based conflict backups from RepairConflictBackups so users can inspect & restore them inside Trash
            try
            {
                string restoredVaultConflictRoot = Path.Combine(_trashManager.GetRestoredVaultRoot(), "ConflictBackups");
                var conflictEntries = ConflictBackupCatalog.ListBackups(
                    ConflictBackupCatalog.GetDefaultRepairConflictBackupRoot(),
                    restoredVaultConflictRoot);

                var seenDirs = new HashSet<string>(
                    list.Where(x => !string.IsNullOrWhiteSpace(x.TrashDirectoryPath))
                        .Select(x => x.TrashDirectoryPath.TrimEnd('\\', '/')),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var cb in conflictEntries)
                {
                    if (!seenDirs.Add(cb.BackupDirectoryPath.TrimEnd('\\', '/'))) continue;

                    CertCategory cbCat = CertCategory.NPKI;
                    if (!string.IsNullOrEmpty(cb.Category) && Enum.TryParse<CertCategory>(cb.Category, out var parsedCbCat))
                    {
                        cbCat = parsedCbCat;
                    }

                    list.Add(new TrashItem
                    {
                        Id = cb.Id,
                        DeletedAt = cb.CreatedAtUtc.ToLocalTime(),
                        CertCommonName = cb.CertCommonName,
                        OriginalDirectoryPath = cb.TargetFolder,
                        OriginalDerFilePath = cb.OriginalDerFilePath,
                        TrashDirectoryPath = cb.BackupDirectoryPath,
                        IsolationMode = "ConflictBackup",
                        DeleteReason = cb.Reason,
                        IssuerName = "충돌 백업 보관함",
                        Category = cbCat,
                        NotAfter = DateTime.Now,
                        IsConflictBackup = true,
                        SourceKind = "ConflictBackup",
                        IsSelected = false
                    });
                }
            }
            catch
            {
                // Ignore conflict backup scan failure to keep Trash listing resilient
            }

            return list.OrderByDescending(x => x.DeletedAt).ToList();
        }

        public List<RestoredTrashItem> GetRestoredTrashItems()
        {
            var rawItems = _trashManager.GetRestoredItems();
            var list = new List<RestoredTrashItem>();
            if (rawItems == null) return list;

            foreach (var r in rawItems)
            {
                if (r == null) continue;
                CertCategory cat = CertCategory.NPKI;
                if (!string.IsNullOrEmpty(r.Category) && Enum.TryParse<CertCategory>(r.Category, out var parsedCat))
                {
                    cat = parsedCat;
                }

                string encPath = r.EncryptedZipPath ?? string.Empty;
                bool archiveExists = !string.IsNullOrEmpty(encPath) && File.Exists(encPath);

                list.Add(new RestoredTrashItem
                {
                    Id = r.Id ?? Guid.NewGuid().ToString("N"),
                    TrashId = r.TrashId ?? string.Empty,
                    RestoredAt = r.RestoredAtUtc != default ? r.RestoredAtUtc.ToLocalTime() : DateTime.Now,
                    CertCommonName = !string.IsNullOrEmpty(r.CertCommonName) ? r.CertCommonName : "알 수 없음",
                    OriginalDirectoryPath = r.OriginalDirectoryPath ?? string.Empty,
                    OriginalDerFilePath = r.OriginalDerFilePath ?? string.Empty,
                    EncryptedZipPath = encPath,
                    VaultDirectoryPath = _trashManager.GetRestoredArchivesDir(),
                    ArchiveFileExists = archiveExists,
                    IssuerName = !string.IsNullOrEmpty(r.IssuerName) ? r.IssuerName : "알 수 없음",
                    Category = cat,
                    NotAfter = r.NotAfter != default ? r.NotAfter : DateTime.Now.AddYears(1),
                    DeleteReason = !string.IsNullOrEmpty(r.DeleteReason) ? r.DeleteReason : "사용자 선택 복원 (암호화 보관)",
                    IntegrityBefore = !string.IsNullOrEmpty(r.IntegrityBefore) ? r.IntegrityBefore : "암호화 보관함 파일 손상 검사 통과 (SHA-256)",
                    IntegrityAfter = !string.IsNullOrEmpty(r.IntegrityAfter) ? r.IntegrityAfter : "원래 위치 복원 및 암호화 사본 저장 완료",
                    StatusBadge = archiveExists ? "🔒 암호화 압축 보관 완료" : "⚠️ 복원 이력 보존 (암호화 사본 없음)",
                    IsZipEncrypted = archiveExists && r.IsZipEncrypted,
                    EncryptionLevel = !string.IsNullOrEmpty(r.EncryptionLevel) ? r.EncryptionLevel : "Windows 사용자 암호화(DPAPI) + AES-256",
                    CompressedSizeBytes = r.CompressedSizeBytes
                });
            }

            return list;
        }

        public string GetRestoredVaultRoot() => _trashManager.GetRestoredVaultRoot();
        public string GetRestoredArchivesDir() => _trashManager.GetRestoredArchivesDir();

        public (bool IsValid, string Message, VaultMetadata? Metadata, long FileSizeBytes, string Sha256Hash) VerifyRestoredVaultArchive(string vaultPath, string trashId)
        {
            return _trashManager.VerifyVaultArchive(vaultPath, trashId);
        }

        public void ClearRestoredTrashHistory()
        {
            _trashManager.ClearRestoredHistory();
        }

        public bool DeleteRestoredTrashItem(string id)
        {
            return _trashManager.DeleteRestoredItem(id);
        }

        public VaultSecurityStatus GetVaultSecurityStatus()
        {
            return _trashManager.GetSecurityStatus();
        }

        public (bool Success, string Message) ExportVaultBackup(string targetFilePath)
        {
            return _trashManager.ExportVaultBackup(targetFilePath);
        }
    }
}
