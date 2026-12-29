using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace KCert.Core.Diagnostics
{
    public enum FolderCleanupItemKind
    {
        EmptyFolder = 0,
        NestedShellFolder = 1,
        TempFile = 2
    }

    public record FolderCleanupCandidate
    {
        public FolderCleanupItemKind Kind { get; init; }
        public string FullPath { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string ParentPath { get; init; } = string.Empty;
        public int Depth { get; init; }
        public long SizeBytes { get; init; }
        public string Reason { get; init; } = string.Empty;
    }

    public record FolderTreeScanResult
    {
        public string TraceId { get; init; } = string.Empty;
        public List<string> ScannedRoots { get; init; } = new();
        public List<FolderCleanupCandidate> Candidates { get; init; } = new();
        public List<string> ProtectedFolders { get; init; } = new();
        public int EmptyFolderCount { get; init; }
        public int NestedShellCount { get; init; }
        public int TempFileCount { get; init; }
        public int ProtectedFolderCount => ProtectedFolders.Count;
        public long EstimatedReclaimBytes { get; init; }
    }

    public record FolderTreeCleanupResult
    {
        public string TraceId { get; init; } = string.Empty;
        public bool IsSuccess { get; init; }
        public int DeletedEmptyFolderCount { get; init; }
        public int DeletedNestedShellCount { get; init; }
        public int DeletedTempFileCount { get; init; }
        public int SkippedCount { get; init; }
        public int ErrorCount { get; init; }
        public long ReclaimedBytes { get; init; }
        public List<string> DeletedPaths { get; init; } = new();
        public List<string> Errors { get; init; } = new();
        public string Summary { get; init; } = string.Empty;
    }

    /// <summary>
    /// 인증서 폴더 트리 내 빈 폴더, 중첩 껍데기 하위 폴더(예: NPKI\NPKI, GPKI\BACKUP 등),
    /// 복구 스테이징 임시 파일(.tmp / .kcert_repair.tmp)을 안전하게 스캔하고 상향식(bottom-up)으로 정리하는 엔진.
    /// 표준 루트 폴더(NPKI/GPKI/EPKI), CA/CRL/ROOT, 유효 인증서·사용자 파일이 포함된 폴더는 절대 삭제하지 않습니다.
    /// </summary>
    public static class CertFolderTreeCleaner
    {
        private static readonly HashSet<string> ProtectedCertExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".der", ".cer", ".key", ".pfx", ".p12", ".pem", ".crt", ".jks"
        };

        private static readonly HashSet<string> ProtectedSystemLeafNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CA", "CRL", "ROOT", "RepairConflictBackups"
        };

        private static readonly HashSet<string> ShellFolderNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "USER", "Certificate", "class1", "class2",
            "yessign", "SignKorea", "KICA", "CrossCert", "TradeSign",
            "BACKUP", "TEMP", "KCert", "인증서", "백업", "인증서임시백업"
        };

        public static List<string> GetDefaultCleanupRoots(IEnumerable<string>? customPaths = null)
        {
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(userProfile))
                {
                    string localLow = Path.Combine(userProfile, "AppData", "LocalLow");
                    AddIfExists(roots, Path.Combine(localLow, "NPKI"));
                    AddIfExists(roots, Path.Combine(localLow, "EPKI"));
                    AddIfExists(roots, Path.Combine(localLow, "GPKI"));
                }

                string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                AddIfExists(roots, Path.Combine(sysRoot, "GPKI"));
                AddIfExists(roots, Path.Combine(sysRoot, "NPKI"));
                AddIfExists(roots, Path.Combine(sysRoot, "EPKI"));

                string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (!string.IsNullOrWhiteSpace(progData))
                {
                    AddIfExists(roots, Path.Combine(progData, "NPKI"));
                    AddIfExists(roots, Path.Combine(progData, "GPKI"));
                    AddIfExists(roots, Path.Combine(progData, "EPKI"));
                }

                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!drive.IsReady) continue;
                        if (drive.DriveType == DriveType.Removable || drive.DriveType == DriveType.Fixed)
                        {
                            string r = drive.RootDirectory.FullName;
                            if (string.Equals(r, sysRoot, StringComparison.OrdinalIgnoreCase)) continue;
                            AddIfExists(roots, Path.Combine(r, "NPKI"));
                            AddIfExists(roots, Path.Combine(r, "GPKI"));
                            AddIfExists(roots, Path.Combine(r, "EPKI"));
                        }
                    }
                    catch { }
                }
            }
            catch { }

            if (customPaths != null)
            {
                foreach (var cp in customPaths)
                {
                    if (string.IsNullOrWhiteSpace(cp)) continue;
                    try
                    {
                        string full = Path.GetFullPath(cp).TrimEnd('\\', '/');
                        string? driveRoot = Path.GetPathRoot(full)?.TrimEnd('\\', '/');
                        if (!string.IsNullOrWhiteSpace(driveRoot) && string.Equals(full, driveRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            continue; // Never scan whole drive root for cleanup
                        }
                        if (Directory.Exists(full))
                        {
                            roots.Add(full);
                        }
                    }
                    catch { }
                }
            }

            return roots.ToList();
        }

        private static void AddIfExists(HashSet<string> set, string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    set.Add(Path.GetFullPath(path).TrimEnd('\\', '/'));
                }
            }
            catch { }
        }

        public static bool IsSafeTempArtifact(string filePathOrName)
        {
            string name = Path.GetFileName(filePathOrName ?? string.Empty);
            if (string.IsNullOrWhiteSpace(name)) return false;

            string ext = Path.GetExtension(name);
            if (ProtectedCertExtensions.Contains(ext)) return false;

            return name.EndsWith(".kcert_repair.tmp", StringComparison.OrdinalIgnoreCase) ||
                   name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsProtectedPath(string dirPath, IEnumerable<string>? rootPaths = null)
        {
            if (string.IsNullOrWhiteSpace(dirPath)) return true;

            string norm;
            try
            {
                norm = Path.GetFullPath(dirPath).TrimEnd('\\', '/');
            }
            catch
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(norm)) return true;

            string? root = Path.GetPathRoot(norm)?.TrimEnd('\\', '/');
            if (!string.IsNullOrWhiteSpace(root) && string.Equals(norm, root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (rootPaths != null)
            {
                foreach (var rp in rootPaths)
                {
                    if (string.IsNullOrWhiteSpace(rp)) continue;
                    try
                    {
                        string normRoot = Path.GetFullPath(rp).TrimEnd('\\', '/');
                        if (string.Equals(norm, normRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch { }
                }
            }

            string leaf = Path.GetFileName(norm);
            if (ProtectedSystemLeafNames.Contains(leaf))
            {
                return true;
            }

            if (Regex.IsMatch(norm, @"^[A-Za-z]:\\(?:Users|ProgramData|Windows)$", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(norm, @"^[A-Za-z]:\\Users\\[^\\]+(?:\\AppData(?:\\(?:LocalLow|Local|Roaming))?)?$", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(norm, @"^[A-Za-z]:\\(?:NPKI|GPKI|EPKI)$", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(norm, @"^[A-Za-z]:\\Users\\[^\\]+\\AppData\\LocalLow\\(?:NPKI|GPKI|EPKI)$", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(norm, @"^[A-Za-z]:\\ProgramData\\(?:NPKI|GPKI|EPKI)$", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(norm, @"^(?:[A-Za-z]:|(?:[A-Za-z]:\\Users\\[^\\]+\\AppData\\LocalLow))\\(?:GPKI|EPKI)\\Certificate$", RegexOptions.IgnoreCase))
            {
                return true;
            }

            return false;
        }

        public static FolderTreeScanResult ScanFolderTree(IEnumerable<string> rootPaths)
        {
            string traceId = $"cln-{Guid.NewGuid().ToString("N").Substring(0, 8)}";
            var validRoots = new List<string>();
            foreach (var rp in rootPaths ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(rp)) continue;
                try
                {
                    string full = Path.GetFullPath(rp).TrimEnd('\\', '/');
                    if (Directory.Exists(full) && !validRoots.Contains(full, StringComparer.OrdinalIgnoreCase))
                    {
                        validRoots.Add(full);
                    }
                }
                catch { }
            }

            var candidates = new List<FolderCleanupCandidate>();
            var protectedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var root in validRoots)
            {
                protectedFolders.Add(root);
                WalkDirectoryPostOrder(root, validRoots, visitedDirs, candidates, protectedFolders, isRoot: true);
            }

            var sortedCandidates = candidates
                .OrderBy(c => c.Kind == FolderCleanupItemKind.TempFile ? 0 : 1)
                .ThenByDescending(c => c.Depth)
                .ThenByDescending(c => c.FullPath.Length)
                .ToList();

            var result = new FolderTreeScanResult
            {
                TraceId = traceId,
                ScannedRoots = validRoots,
                Candidates = sortedCandidates,
                ProtectedFolders = protectedFolders.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
                EmptyFolderCount = sortedCandidates.Count(c => c.Kind == FolderCleanupItemKind.EmptyFolder),
                NestedShellCount = sortedCandidates.Count(c => c.Kind == FolderCleanupItemKind.NestedShellFolder),
                TempFileCount = sortedCandidates.Count(c => c.Kind == FolderCleanupItemKind.TempFile),
                EstimatedReclaimBytes = sortedCandidates.Sum(c => c.SizeBytes)
            };

            System.Diagnostics.Trace.WriteLine(
                $"[KCert.TreeCleanup][{traceId}] 스캔완료: 루트={validRoots.Count}, 빈폴더={result.EmptyFolderCount}, 중첩껍데기={result.NestedShellCount}, 임시파일={result.TempFileCount}, 보호폴더={result.ProtectedFolderCount}");

            return result;
        }

        private static (bool IsEmptyOrWillEmpty, bool HadDeletableChild) WalkDirectoryPostOrder(
            string currentDir,
            List<string> rootPaths,
            HashSet<string> visitedDirs,
            List<FolderCleanupCandidate> candidates,
            HashSet<string> protectedFolders,
            bool isRoot)
        {
            if (!visitedDirs.Add(currentDir))
            {
                return (false, false);
            }

            try
            {
                var dirInfo = new DirectoryInfo(currentDir);
                if (!dirInfo.Exists || (dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    protectedFolders.Add(currentDir);
                    return (false, false);
                }

                bool hasPermanentFile = false;
                bool hasPermanentSubdir = false;
                bool hadDeletableChild = false;

                foreach (var filePath in Directory.EnumerateFiles(currentDir))
                {
                    if (IsSafeTempArtifact(filePath))
                    {
                        long len = 0;
                        try { len = new FileInfo(filePath).Length; } catch { }
                        candidates.Add(new FolderCleanupCandidate
                        {
                            Kind = FolderCleanupItemKind.TempFile,
                            FullPath = filePath,
                            Name = Path.GetFileName(filePath),
                            ParentPath = currentDir,
                            Depth = GetPathDepth(filePath),
                            SizeBytes = len,
                            Reason = "복구·이동 중 남겨진 임시 파일 (.tmp / .kcert_repair.tmp)"
                        });
                        hadDeletableChild = true;
                    }
                    else
                    {
                        hasPermanentFile = true;
                    }
                }

                foreach (var subDir in Directory.EnumerateDirectories(currentDir))
                {
                    var childRes = WalkDirectoryPostOrder(subDir, rootPaths, visitedDirs, candidates, protectedFolders, isRoot: false);
                    if (!childRes.IsEmptyOrWillEmpty)
                    {
                        hasPermanentSubdir = true;
                    }
                    else
                    {
                        hadDeletableChild = true;
                    }
                }

                if (hasPermanentFile || hasPermanentSubdir || isRoot || IsProtectedPath(currentDir, rootPaths))
                {
                    protectedFolders.Add(currentDir);
                    return (false, hadDeletableChild);
                }

                bool isNestedOrShell = IsNestedDuplicateOrShellDirectory(currentDir, hadDeletableChild);
                candidates.Add(new FolderCleanupCandidate
                {
                    Kind = isNestedOrShell ? FolderCleanupItemKind.NestedShellFolder : FolderCleanupItemKind.EmptyFolder,
                    FullPath = currentDir,
                    Name = Path.GetFileName(currentDir),
                    ParentPath = Path.GetDirectoryName(currentDir) ?? string.Empty,
                    Depth = GetPathDepth(currentDir),
                    SizeBytes = 0,
                    Reason = isNestedOrShell
                        ? "인증서 정리·복사 오류로 남겨진 중첩/빈 껍데기 하위 폴더"
                        : "유효 파일이 전혀 없는 빈 폴더"
                });

                return (true, true);
            }
            catch
            {
                protectedFolders.Add(currentDir);
                return (false, false);
            }
        }

        private static bool IsNestedDuplicateOrShellDirectory(string dirPath, bool hadDeletableChild)
        {
            if (Regex.IsMatch(dirPath, @"[\\/](?:NPKI[\\/]NPKI|GPKI[\\/]GPKI|EPKI[\\/]EPKI|GPKI[\\/]BACKUP|NPKI[\\/]BACKUP|EPKI[\\/]BACKUP)(?:$|[\\/])", RegexOptions.IgnoreCase))
            {
                return true;
            }
            string leaf = Path.GetFileName(dirPath);
            if (ShellFolderNames.Contains(leaf) || leaf.StartsWith("cn=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return hadDeletableChild;
        }

        private static int GetPathDepth(string path)
        {
            return path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).Length;
        }

        public static FolderTreeCleanupResult ExecuteCleanup(
            FolderTreeScanResult scanResult,
            IEnumerable<string>? selectedPaths = null)
        {
            HashSet<string>? selectedSet = null;
            if (selectedPaths != null)
            {
                selectedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var rawPath in selectedPaths)
                {
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;
                    try
                    {
                        selectedSet.Add(Path.GetFullPath(rawPath).TrimEnd('\\', '/'));
                    }
                    catch
                    {
                        // Skip invalid path strings safely
                    }
                }
            }

            bool IsSelected(string p)
            {
                if (selectedSet == null) return true;
                try { return selectedSet.Contains(Path.GetFullPath(p).TrimEnd('\\', '/')); }
                catch { return false; }
            }

            int deletedTemp = 0;
            int deletedEmpty = 0;
            int deletedNested = 0;
            int skipped = 0;
            int errors = 0;
            long reclaimedBytes = 0;
            var deletedPaths = new List<string>();
            var errorList = new List<string>();

            // Phase 1: Safe temporary artifacts (.tmp / .kcert_repair.tmp)
            foreach (var item in scanResult.Candidates.Where(c => c.Kind == FolderCleanupItemKind.TempFile && IsSelected(c.FullPath)))
            {
                try
                {
                    if (!IsSafeTempArtifact(item.FullPath) || !File.Exists(item.FullPath))
                    {
                        skipped++;
                        continue;
                    }
                    var attr = File.GetAttributes(item.FullPath);
                    if ((attr & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                    {
                        File.SetAttributes(item.FullPath, FileAttributes.Normal);
                    }
                    File.Delete(item.FullPath);
                    deletedTemp++;
                    reclaimedBytes += item.SizeBytes;
                    deletedPaths.Add(item.FullPath);
                }
                catch (Exception ex)
                {
                    errors++;
                    errorList.Add($"{item.FullPath}: {ex.Message}");
                }
            }

            // Phase 2: Empty & nested-shell folders strictly bottom-up (deepest paths first, recursive: false)
            var dirItems = scanResult.Candidates
                .Where(c => c.Kind != FolderCleanupItemKind.TempFile && IsSelected(c.FullPath))
                .OrderByDescending(c => c.Depth)
                .ThenByDescending(c => c.FullPath.Length)
                .ToList();

            foreach (var dir in dirItems)
            {
                try
                {
                    if (IsProtectedPath(dir.FullPath, scanResult.ScannedRoots) || !Directory.Exists(dir.FullPath))
                    {
                        skipped++;
                        continue;
                    }

                    // Double check emptiness before deletion — never delete non-empty folder
                    if (Directory.EnumerateFileSystemEntries(dir.FullPath).Any())
                    {
                        skipped++;
                        continue;
                    }

                    Directory.Delete(dir.FullPath, recursive: false);
                    deletedPaths.Add(dir.FullPath);
                    if (dir.Kind == FolderCleanupItemKind.NestedShellFolder)
                    {
                        deletedNested++;
                    }
                    else
                    {
                        deletedEmpty++;
                    }
                }
                catch (Exception ex)
                {
                    errors++;
                    errorList.Add($"{dir.FullPath}: {ex.Message}");
                }
            }

            string summary = $"빈 폴더 {deletedEmpty}개 · 중첩 껍데기 {deletedNested}개 · 임시 파일 {deletedTemp}개 정리 완료";
            if (skipped > 0) summary += $" (비어있지 않거나 보호된 항목 {skipped}건 건너뜀)";
            if (errors > 0) summary += $" · 오류 {errors}건";

            System.Diagnostics.Trace.WriteLine(
                $"[KCert.TreeCleanup][{scanResult.TraceId}] {summary} | 오류={errors}");

            return new FolderTreeCleanupResult
            {
                TraceId = scanResult.TraceId,
                IsSuccess = errors == 0,
                DeletedEmptyFolderCount = deletedEmpty,
                DeletedNestedShellCount = deletedNested,
                DeletedTempFileCount = deletedTemp,
                SkippedCount = skipped,
                ErrorCount = errors,
                ReclaimedBytes = reclaimedBytes,
                DeletedPaths = deletedPaths,
                Errors = errorList,
                Summary = summary
            };
        }
    }
}
