using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using KCert.Core.Common;

namespace KCert.Core.Vault
{
    public class ConflictBackupEntry
    {
        public string Id { get; set; } = string.Empty;
        public string TraceId { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public string BackupDirectoryPath { get; set; } = string.Empty;
        public string SourceFolder { get; set; } = string.Empty;
        public string TargetFolder { get; set; } = string.Empty;
        public string CertCommonName { get; set; } = string.Empty;
        public string OriginalDerFilePath { get; set; } = string.Empty;
        public string Category { get; set; } = "NPKI";
        public string Reason { get; set; } = "충돌 덮어쓰기 전 기존 인증서 안전 백업";
        public List<ConflictArchivedFile> ArchivedFiles { get; set; } = new();
    }

    public class ConflictArchivedFile
    {
        public string OriginalTargetPath { get; set; } = string.Empty;
        public string BackupFilePath { get; set; } = string.Empty;
    }

    /// <summary>
    /// RepairConflictBackups 및 ProtectedRestoredVault/ConflictBackups 에 보관된
    /// 충돌 백업 폴더를 탐색하고 SHA-256 검증 기반 안전 복원을 수행합니다.
    /// </summary>
    public static class ConflictBackupCatalog
    {
        private static readonly string[] ConflictReasonKeywords =
        {
            "충돌",
            "백업",
            "덮어쓰기",
            "conflict",
            "repairconflict"
        };

        public static bool IsConflictBackupReason(string? reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return false;
            foreach (var kw in ConflictReasonKeywords)
            {
                if (reason.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        public static string GetDefaultRepairConflictBackupRoot()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KCertManager",
                "RepairConflictBackups");
        }

        public static List<ConflictBackupEntry> ListBackups(params string[]? customRoots)
        {
            var roots = (customRoots != null && customRoots.Length > 0)
                ? customRoots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string> { GetDefaultRepairConflictBackupRoot() };

            var entries = new List<ConflictBackupEntry>();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;

                string[] subDirs;
                try
                {
                    subDirs = Directory.GetDirectories(root);
                }
                catch
                {
                    continue;
                }

                foreach (var dir in subDirs)
                {
                    string normDir;
                    try
                    {
                        normDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    }
                    catch
                    {
                        continue;
                    }

                    if (!seenDirs.Add(normDir)) continue;

                    var entry = TryLoadEntry(normDir);
                    if (entry != null)
                    {
                        entries.Add(entry);
                    }
                }
            }

            return entries.OrderByDescending(e => e.CreatedAtUtc).ToList();
        }

        private static ConflictBackupEntry? TryLoadEntry(string backupDir)
        {
            try
            {
                string manifestPath = Path.Combine(backupDir, "conflict_manifest.json");
                if (!File.Exists(manifestPath)) return null;

                string json = File.ReadAllText(manifestPath);
                var doc = JsonSerializer.Deserialize<ConflictManifestDto>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (doc == null || doc.ArchivedFiles == null || doc.ArchivedFiles.Count == 0)
                {
                    return null;
                }

                var validFiles = doc.ArchivedFiles
                    .Where(f => !string.IsNullOrWhiteSpace(f.BackupFilePath) &&
                                !string.IsNullOrWhiteSpace(f.OriginalTargetPath) &&
                                File.Exists(f.BackupFilePath))
                    .Select(f => new ConflictArchivedFile
                    {
                        OriginalTargetPath = f.OriginalTargetPath,
                        BackupFilePath = f.BackupFilePath
                    })
                    .ToList();

                if (validFiles.Count == 0) return null;

                string targetFolder = !string.IsNullOrWhiteSpace(doc.TargetFolder)
                    ? doc.TargetFolder
                    : (Path.GetDirectoryName(validFiles[0].OriginalTargetPath) ?? string.Empty);

                string originalDer = validFiles
                    .Select(f => f.OriginalTargetPath)
                    .FirstOrDefault(p => p.EndsWith(".der", StringComparison.OrdinalIgnoreCase))
                    ?? validFiles[0].OriginalTargetPath;

                string cn = DeriveCommonNameFromPath(targetFolder, originalDer);
                string category = DeriveCategoryFromPath(targetFolder);
                string dirName = Path.GetFileName(backupDir);

                return new ConflictBackupEntry
                {
                    Id = $"conflict:{dirName}",
                    TraceId = doc.TraceId ?? string.Empty,
                    CreatedAtUtc = doc.CreatedAtUtc != default
                        ? DateTime.SpecifyKind(doc.CreatedAtUtc, DateTimeKind.Utc)
                        : Directory.GetCreationTimeUtc(backupDir),
                    BackupDirectoryPath = backupDir,
                    SourceFolder = doc.SourceFolder ?? string.Empty,
                    TargetFolder = targetFolder,
                    CertCommonName = cn,
                    OriginalDerFilePath = originalDer,
                    Category = category,
                    Reason = $"충돌 덮어쓰기 전 기존 인증서 백업 ({validFiles.Count}개 파일)",
                    ArchivedFiles = validFiles
                };
            }
            catch
            {
                return null;
            }
        }

        public static RestoreItemResult RestoreBackup(string backupDir, string? rollbackBackupRoot = null)
        {
            if (string.IsNullOrWhiteSpace(backupDir) || !Directory.Exists(backupDir))
            {
                return new RestoreItemResult
                {
                    IsSuccess = false,
                    Message = "충돌 백업 폴더를 찾을 수 없습니다.",
                    ActionTip = "목록을 새로고침한 뒤 다시 시도해 주세요."
                };
            }

            var entry = TryLoadEntry(backupDir);
            if (entry == null || entry.ArchivedFiles.Count == 0)
            {
                return new RestoreItemResult
                {
                    IsSuccess = false,
                    Message = "충돌 백업 매니페스트 또는 백업 파일이 누락되어 복원할 수 없습니다.",
                    ActionTip = "백업 폴더 내 conflict_manifest.json 및 인증서 파일 상태를 확인해 주세요."
                };
            }

            string archiveDir = string.Empty;
            var swappedFiles = new List<(string TargetPath, string? SafetyCopyPath, bool ExistedBefore)>();
            var stagedTemps = new List<string>();

            try
            {
                // Phase 1: Stage backup copies and preserve any different current files before replacing
                var plan = new List<(ConflictArchivedFile File, string TmpPath, string SrcHash, bool ExistedBefore)>();

                foreach (var file in entry.ArchivedFiles)
                {
                    string targetDir = Path.GetDirectoryName(file.OriginalTargetPath) ?? string.Empty;
                    if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                    {
                        Directory.CreateDirectory(targetDir);
                    }

                    string backupHash = ComputeSha256(file.BackupFilePath);
                    bool existed = File.Exists(file.OriginalTargetPath);
                    if (existed)
                    {
                        string currentHash = ComputeSha256(file.OriginalTargetPath);
                        if (!string.Equals(currentHash, backupHash, StringComparison.OrdinalIgnoreCase))
                        {
                            if (string.IsNullOrEmpty(archiveDir))
                            {
                                string baseRoot = !string.IsNullOrWhiteSpace(rollbackBackupRoot)
                                    ? rollbackBackupRoot
                                    : Path.GetDirectoryName(backupDir) ?? GetDefaultRepairConflictBackupRoot();
                                archiveDir = Path.Combine(
                                    baseRoot,
                                    $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 8)}");
                                Directory.CreateDirectory(archiveDir);
                            }

                            string fileName = Path.GetFileName(file.OriginalTargetPath);
                            string savedCurrent = Path.Combine(archiveDir, fileName);
                            File.Copy(file.OriginalTargetPath, savedCurrent, true);
                            if (!string.Equals(currentHash, ComputeSha256(savedCurrent), StringComparison.OrdinalIgnoreCase))
                            {
                                throw new IOException($"현재 파일 안전 백업 검증에 실패했습니다: {fileName}");
                            }
                        }
                    }

                    string tmpPath = file.OriginalTargetPath + $".kcert_cbrestore_{Guid.NewGuid():N}.tmp";
                    File.Copy(file.BackupFilePath, tmpPath, true);
                    ClearReadOnlyAttribute(tmpPath);
                    stagedTemps.Add(tmpPath);

                    if (!string.Equals(backupHash, ComputeSha256(tmpPath), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException($"복원 스테이징 파일 검증(SHA-256)에 실패했습니다: {Path.GetFileName(file.OriginalTargetPath)}");
                    }

                    plan.Add((file, tmpPath, backupHash, existed));
                }

                // Write manifest for newly archived current files if any existed and differed
                if (!string.IsNullOrEmpty(archiveDir))
                {
                    var archivedList = plan
                        .Where(p => p.ExistedBefore && File.Exists(Path.Combine(archiveDir, Path.GetFileName(p.File.OriginalTargetPath))))
                        .Select(p => new
                        {
                            OriginalTargetPath = p.File.OriginalTargetPath,
                            BackupFilePath = Path.Combine(archiveDir, Path.GetFileName(p.File.OriginalTargetPath))
                        })
                        .ToList();

                    if (archivedList.Count > 0)
                    {
                        var manifest = new
                        {
                            TraceId = $"restore-{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                            CreatedAtUtc = DateTime.UtcNow,
                            SourceFolder = backupDir,
                            TargetFolder = entry.TargetFolder,
                            ArchivedFiles = archivedList
                        };
                        File.WriteAllText(
                            Path.Combine(archiveDir, "conflict_manifest.json"),
                            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
                    }
                }

                // Phase 2: Atomic swap & post-swap verification
                foreach (var p in plan)
                {
                    string? safetyCopy = !string.IsNullOrEmpty(archiveDir)
                        ? Path.Combine(archiveDir, Path.GetFileName(p.File.OriginalTargetPath))
                        : null;
                    if (safetyCopy != null && !File.Exists(safetyCopy)) safetyCopy = null;

                    if (File.Exists(p.File.OriginalTargetPath))
                    {
                        ClearReadOnlyAttribute(p.File.OriginalTargetPath);
                        File.Delete(p.File.OriginalTargetPath);
                    }

                    File.Move(p.TmpPath, p.File.OriginalTargetPath);
                    ClearReadOnlyAttribute(p.File.OriginalTargetPath);
                    stagedTemps.Remove(p.TmpPath);
                    swappedFiles.Add((p.File.OriginalTargetPath, safetyCopy, p.ExistedBefore));

                    if (!string.Equals(p.SrcHash, ComputeSha256(p.File.OriginalTargetPath), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException($"복원 완료 파일 검증(SHA-256)에 실패했습니다: {Path.GetFileName(p.File.OriginalTargetPath)}");
                    }
                }

                // Remove restored backup directory only after all files passed SHA-256 verification
                try
                {
                    Directory.Delete(backupDir, true);
                }
                catch
                {
                    // Non-fatal: restore succeeded safely even if folder handle lingered
                }

                bool hadArchive = !string.IsNullOrEmpty(archiveDir) && Directory.Exists(archiveDir);
                return new RestoreItemResult
                {
                    TrashId = entry.Id,
                    CertCommonName = entry.CertCommonName,
                    OriginalDirectoryPath = entry.TargetFolder,
                    RestoredDirectoryPath = entry.TargetFolder,
                    ArchivedConflictDirectory = hadArchive ? archiveDir : string.Empty,
                    HadConflictArchive = hadArchive,
                    IsSuccess = true,
                    Message = hadArchive
                        ? $"충돌 백업 인증서({entry.CertCommonName})를 복원했습니다. (덮어쓰기 전 현재 파일은 새 충돌 백업으로 보관됨)"
                        : $"충돌 백업 인증서({entry.CertCommonName})를 원래 위치로 안전하게 복원했습니다."
                };
            }
            catch (Exception ex)
            {
                // Cleanup staged temps and rollback swapped files
                foreach (var tmp in stagedTemps)
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
                foreach (var sw in swappedFiles)
                {
                    try
                    {
                        if (sw.SafetyCopyPath != null && File.Exists(sw.SafetyCopyPath))
                        {
                            ClearReadOnlyAttribute(sw.TargetPath);
                            File.Copy(sw.SafetyCopyPath, sw.TargetPath, true);
                        }
                        else if (!sw.ExistedBefore && File.Exists(sw.TargetPath))
                        {
                            ClearReadOnlyAttribute(sw.TargetPath);
                            File.Delete(sw.TargetPath);
                        }
                    }
                    catch { }
                }

                return new RestoreItemResult
                {
                    TrashId = entry.Id,
                    CertCommonName = entry.CertCommonName,
                    OriginalDirectoryPath = entry.TargetFolder,
                    IsSuccess = false,
                    Message = $"충돌 백업 복원 중 오류가 발생하여 안전하게 되돌렸습니다: {ex.Message}",
                    ActionTip = "대상 폴더를 사용 중인 프로그램이나 탐색기 창을 닫은 뒤 다시 시도해 주세요."
                };
            }
        }

        public static bool DeleteBackup(string backupDir, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (string.IsNullOrWhiteSpace(backupDir) || !Directory.Exists(backupDir))
            {
                errorMessage = "삭제할 충돌 백업 폴더가 존재하지 않습니다.";
                return false;
            }

            try
            {
                foreach (var file in Directory.GetFiles(backupDir, "*", SearchOption.AllDirectories))
                {
                    ClearReadOnlyAttribute(file);
                }
                Directory.Delete(backupDir, true);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static string DeriveCommonNameFromPath(string targetFolder, string originalDer)
        {
            string dirName = Path.GetFileName(targetFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrWhiteSpace(dirName))
            {
                int cnIdx = dirName.IndexOf("cn=", StringComparison.OrdinalIgnoreCase);
                if (cnIdx >= 0)
                {
                    string after = dirName.Substring(cnIdx + 3);
                    int commaIdx = after.IndexOf(',');
                    string cnValue = commaIdx >= 0 ? after.Substring(0, commaIdx) : after;
                    if (!string.IsNullOrWhiteSpace(cnValue)) return cnValue.Trim();
                }
                if (!dirName.Equals("class1", StringComparison.OrdinalIgnoreCase) &&
                    !dirName.Equals("class2", StringComparison.OrdinalIgnoreCase) &&
                    !dirName.Equals("USER", StringComparison.OrdinalIgnoreCase))
                {
                    return dirName;
                }
            }

            string derBase = Path.GetFileNameWithoutExtension(originalDer);
            return !string.IsNullOrWhiteSpace(derBase) ? derBase : "충돌 백업 인증서";
        }

        private static string DeriveCategoryFromPath(string targetFolder)
        {
            if (string.IsNullOrWhiteSpace(targetFolder)) return "NPKI";
            if (targetFolder.IndexOf("GPKI", StringComparison.OrdinalIgnoreCase) >= 0) return "GPKI";
            if (targetFolder.IndexOf("EPKI", StringComparison.OrdinalIgnoreCase) >= 0) return "EPKI";
            return "NPKI";
        }

        private static string ComputeSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(filePath);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
        }

        private static void ClearReadOnlyAttribute(string filePath)
        {
            try
            {
                var attrs = File.GetAttributes(filePath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
                }
            }
            catch { }
        }

        private sealed class ConflictManifestDto
        {
            public string? TraceId { get; set; }
            public DateTime CreatedAtUtc { get; set; }
            public string? SourceFolder { get; set; }
            public string? TargetFolder { get; set; }
            public List<ConflictArchivedFileDto>? ArchivedFiles { get; set; }
        }

        private sealed class ConflictArchivedFileDto
        {
            public string OriginalTargetPath { get; set; } = string.Empty;
            public string BackupFilePath { get; set; } = string.Empty;
        }
    }
}
