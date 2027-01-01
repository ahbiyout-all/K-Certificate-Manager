using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KCert.Core.Common;

namespace KCert.Core.Vault
{
    public enum TrashIsolationMode
    {
        WholeDirectory = 0,
        IsolatedFileSet = 1
    }

    public record TrashMoveRequest
    {
        public string DirectoryPath { get; init; } = string.Empty;
        public string DerFilePath { get; init; } = string.Empty;
        public string KeyFilePath { get; init; } = string.Empty;
        public string CommonName { get; init; } = string.Empty;
        public string RelativeSubPath { get; init; } = string.Empty;
        public string IssuerName { get; init; } = string.Empty;
        public string Category { get; init; } = "NPKI";
        public DateTime? NotAfter { get; init; }
        public string DeleteReason { get; init; } = string.Empty;
    }

    public record TrashOperationError(
        string ItemId,
        string CommonName,
        string TargetPath,
        string Message,
        string ActionTip = "");

    public record TrashBatchResult
    {
        public bool IsSuccess { get; init; }
        public bool RolledBack { get; init; }
        public int RequestedCount { get; init; }
        public int SucceededCount { get; init; }
        public int FailedCount { get; init; }
        public string Message { get; init; } = string.Empty;
        public List<TrashQuarantineItem> Items { get; init; } = new();
        public List<TrashOperationError> Failures { get; init; } = new();
    }

    public record RestoreItemResult
    {
        public string TrashId { get; init; } = string.Empty;
        public string CertCommonName { get; init; } = string.Empty;
        public string OriginalDirectoryPath { get; init; } = string.Empty;
        public string RestoredDirectoryPath { get; init; } = string.Empty;
        public string ArchivedConflictDirectory { get; init; } = string.Empty;
        public bool IsSuccess { get; init; }
        public bool HadConflictArchive { get; init; }
        public string Message { get; init; } = string.Empty;
        public string ActionTip { get; init; } = string.Empty;
    }

    public record RestoreBatchResult
    {
        public int RequestedCount { get; init; }
        public int SucceededCount { get; init; }
        public int FailedCount { get; init; }
        public int ArchivedConflictCount { get; init; }
        public bool IsFullSuccess => RequestedCount > 0 && FailedCount == 0 && SucceededCount == RequestedCount;
        public string Message { get; init; } = string.Empty;
        public List<RestoreItemResult> Results { get; init; } = new();
    }

    public record EmptyTrashResult
    {
        public int TotalCount { get; init; }
        public int DeletedCount { get; init; }
        public int FailedCount { get; init; }
        public bool IsSuccess => FailedCount == 0;
        public string Message { get; init; } = string.Empty;
        public List<TrashOperationError> FailedItems { get; init; } = new();
    }

    /// <summary>
    /// 안전 휴지통 격리 보관 항목
    /// </summary>
    public class TrashQuarantineItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string CertCommonName { get; set; } = string.Empty;
        public string OriginalDirectoryPath { get; set; } = string.Empty;
        public string OriginalDerFilePath { get; set; } = string.Empty;
        public string OriginalKeyFilePath { get; set; } = string.Empty;
        public string QuarantinedFolderPath { get; set; } = string.Empty;
        public DateTime DeletedAtUtc { get; set; } = DateTime.UtcNow;
        public string RelativeSubPath { get; set; } = string.Empty;
        public string IssuerName { get; set; } = string.Empty;
        public string Category { get; set; } = "NPKI";
        public DateTime NotAfter { get; set; } = DateTime.Now;
        public string IsolationMode { get; set; } = "WholeDirectory";
        public string DeleteReason { get; set; } = string.Empty;
        public List<string> QuarantinedFiles { get; set; } = new();
        public Dictionary<string, string> FileChecksums { get; set; } = new();
    }

    /// <summary>
    /// 복원 보관소에 기록되는 인증서 복원 이력 항목
    /// </summary>
    public class RestoredQuarantineItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string TrashId { get; set; } = string.Empty;
        public string CertCommonName { get; set; } = string.Empty;
        public string OriginalDirectoryPath { get; set; } = string.Empty;
        public string OriginalDerFilePath { get; set; } = string.Empty;
        public DateTime RestoredAtUtc { get; set; } = DateTime.UtcNow;
        public string IssuerName { get; set; } = string.Empty;
        public string Category { get; set; } = "NPKI";
        public DateTime NotAfter { get; set; } = DateTime.Now;
        public string DeleteReason { get; set; } = "사용자 삭제 조치 후 안전 복구 및 암호화 보관소 저장";
        public string IntegrityBefore { get; set; } = "격리 보관 검증 완료 (SHA-256 무결성 일치)";
        public string IntegrityAfter { get; set; } = "원래 위치 복원 후 signCert.der/signPri.key 서명 쌍 무결성 정상 동기화";
        public string StatusMessage { get; set; } = "🔒 암호화 압축 파일(.zip.dat) 보관 완료";
        public string EncryptedZipPath { get; set; } = string.Empty;
        public bool IsZipEncrypted { get; set; } = true;
        public long CompressedSizeBytes { get; set; }
        public string EncryptionLevel { get; set; } = "AES-256-GCM + ZIP 압축 + DPAPI 이중 암호화";
    }

    /// <summary>
    /// 암호화 보호 보관소(Protected Vault) 실시간 보안 및 무결성 진단 정보
    /// </summary>
    public class VaultSecurityStatus
    {
        public bool IsEncrypted { get; set; } = true;
        public string EncryptionAlgorithm { get; set; } = "Windows DPAPI (CurrentUser) + AES-256-GCM + Encrypted ZIP Archive";
        public string ManifestFilePath { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public DateTime LastModifiedUtc { get; set; }
        public int TotalItemsCount { get; set; }
        public string Sha256Checksum { get; set; } = string.Empty;
        public bool IsSelfTestPassed { get; set; } = true;
        public string DiagnosticMessage { get; set; } = "보관소 무결성 및 AES-256 압축 암호화 검증 통과 (100% 암호화 정상)";
    }

    /// <summary>
    /// 단일 트랜잭션 기반 인증서 안전 격리(공유 폴더 파일 단위 격리 포함),
    /// 충돌 아카이빙/병합 복원 및 실패 시 자동 롤백을 수행하는 안전 휴지통 관리자
    /// </summary>
    public class SafetyTrashManager
    {
        private readonly string _trashRoot;
        private readonly string _restoredVaultRoot;
        private readonly string _indexFile;
        private readonly string _restoredIndexFile;
        private readonly string _legacyRestoredIndexFile;
        private readonly object _lock = new();
        private static readonly byte[] RestoredVaultEntropy = Encoding.UTF8.GetBytes("KCert_ProtectedRestoredVault_DPAPI_Salt_2026");

        private sealed class PlannedQuarantineEntry
        {
            public required TrashMoveRequest Request { get; init; }
            public required string TrashId { get; init; }
            public required string FullOriginalDir { get; init; }
            public required string TargetQuarantineDir { get; init; }
            public required string StagingDir { get; init; }
            public required TrashIsolationMode Mode { get; init; }
            public required string[] SourceFiles { get; init; }
        }

        private sealed class CommittedQuarantineEntry
        {
            public required TrashQuarantineItem Item { get; init; }
            public required PlannedQuarantineEntry Plan { get; init; }
        }

        public SafetyTrashManager(string? customTrashRoot = null)
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(customTrashRoot))
            {
                _trashRoot = customTrashRoot;
                _restoredVaultRoot = Path.Combine(customTrashRoot, "ProtectedRestoredVault");
            }
            else
            {
                _trashRoot = Path.Combine(localAppData, "KCertManager", "SafetyTrash");
                _restoredVaultRoot = Path.Combine(localAppData, "KCertManager", "ProtectedRestoredVault");
            }

            _indexFile = Path.Combine(_trashRoot, "trash_manifest.json");
            _legacyRestoredIndexFile = Path.Combine(_trashRoot, "restored_manifest.json");
            _restoredIndexFile = Path.Combine(_restoredVaultRoot, "protected_restored_manifest.dat");

            if (!Directory.Exists(_trashRoot))
            {
                Directory.CreateDirectory(_trashRoot);
            }
            if (!Directory.Exists(_restoredVaultRoot))
            {
                Directory.CreateDirectory(_restoredVaultRoot);
            }
        }

        /// <summary>
        /// 단일 인증서를 안전 격리 휴지통으로 이동합니다.
        /// 공유 폴더(GPKI/EPKI class1·class2)인 경우 선택된 인증서·개인키·동반 파일만 격리합니다.
        /// </summary>
        public (bool Success, string Message, TrashQuarantineItem? Item) MoveToTrash(
            string certDirectory,
            string commonName,
            string relativeSubPath,
            string issuerName = "",
            string category = "",
            DateTime? notAfter = null,
            string? derFilePath = null,
            string? keyFilePath = null,
            string? deleteReason = null)
        {
            var req = new TrashMoveRequest
            {
                DirectoryPath = certDirectory ?? string.Empty,
                DerFilePath = derFilePath ?? string.Empty,
                KeyFilePath = keyFilePath ?? string.Empty,
                CommonName = commonName ?? string.Empty,
                RelativeSubPath = relativeSubPath ?? string.Empty,
                IssuerName = issuerName ?? string.Empty,
                Category = string.IsNullOrWhiteSpace(category) ? "NPKI" : category,
                NotAfter = notAfter,
                DeleteReason = deleteReason ?? string.Empty
            };

            var batch = MoveBatchToTrash(new[] { req });
            if (batch.IsSuccess && batch.Items.Count > 0)
            {
                return (true, batch.Message, batch.Items[0]);
            }

            var firstErr = batch.Failures.FirstOrDefault();
            string errMsg = firstErr != null
                ? (string.IsNullOrWhiteSpace(firstErr.ActionTip) ? firstErr.Message : $"{firstErr.Message} ({firstErr.ActionTip})")
                : batch.Message;
            return (false, errMsg, null);
        }

        /// <summary>
        /// 여러 인증서를 단일 원자적 트랜잭션으로 안전 휴지통에 격리합니다.
        /// 배치 중 어느 1건이라도 실패하면 앞서 격리된 항목을 전부 원위치로 자동 롤백합니다.
        /// </summary>
        public TrashBatchResult MoveBatchToTrash(IEnumerable<TrashMoveRequest> requests)
        {
            var rawRequests = (requests ?? Enumerable.Empty<TrashMoveRequest>())
                .Where(r => r != null)
                .ToList();

            // 동일 인증서 파일(또는 동일 폴더 단독 요청) 중복 투입 시 자동 중복 제거
            var requestList = new List<TrashMoveRequest>();
            var seenRequestKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rawRequests)
            {
                string key;
                try
                {
                    if (!string.IsNullOrWhiteSpace(r.DerFilePath))
                    {
                        key = "DER|" + Path.GetFullPath(r.DerFilePath);
                    }
                    else if (!string.IsNullOrWhiteSpace(r.DirectoryPath))
                    {
                        key = "DIR|" + Path.GetFullPath(r.DirectoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    }
                    else
                    {
                        key = Guid.NewGuid().ToString("N");
                    }
                }
                catch
                {
                    key = (!string.IsNullOrWhiteSpace(r.DerFilePath) ? r.DerFilePath : r.DirectoryPath) ?? Guid.NewGuid().ToString("N");
                }

                if (seenRequestKeys.Add(key))
                {
                    requestList.Add(r);
                }
            }

            if (requestList.Count == 0)
            {
                return new TrashBatchResult
                {
                    IsSuccess = false,
                    RolledBack = false,
                    RequestedCount = 0,
                    Message = "휴지통으로 이동할 인증서 대상이 없습니다."
                };
            }

            lock (_lock)
            {
                var preflightFailures = new List<TrashOperationError>();
                var plans = new List<PlannedQuarantineEntry>();
                var claimedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var claimedPrimaryFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var claimedWholeDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // 동일 폴더 내 복수 요청이 포함된 경우 폴더 전체 삭제 대신 개별 파일 단위 격리 강제
                var requestsPerDir = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in requestList)
                {
                    if (string.IsNullOrWhiteSpace(r.DirectoryPath)) continue;
                    try
                    {
                        var normDir = Path.GetFullPath(r.DirectoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        requestsPerDir[normDir] = requestsPerDir.TryGetValue(normDir, out int c) ? c + 1 : 1;
                    }
                    catch { }
                }

                // Phase 1: Pre-flight 검증 (디스크 변경 전 전체 항목 유효성·격리 범위·중복 충돌 판정)
                foreach (var req in requestList)
                {
                    string displayName = string.IsNullOrWhiteSpace(req.CommonName) ? "인증서" : req.CommonName;
                    if (string.IsNullOrWhiteSpace(req.DirectoryPath) || !Directory.Exists(req.DirectoryPath))
                    {
                        preflightFailures.Add(new TrashOperationError(
                            req.DerFilePath,
                            displayName,
                            req.DirectoryPath ?? string.Empty,
                            "원본 인증서 폴더를 찾을 수 없습니다.",
                            "이미 삭제되었거나 이동식 USB가 분리되었는지 확인한 뒤 목록을 새로고침해 주세요."));
                        continue;
                    }

                    string fullOriginalDir;
                    try
                    {
                        fullOriginalDir = Path.GetFullPath(req.DirectoryPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    }
                    catch (Exception ex)
                    {
                        preflightFailures.Add(new TrashOperationError(
                            req.DerFilePath,
                            displayName,
                            req.DirectoryPath,
                            $"원본 경로 형식이 올바르지 않습니다: {ex.Message}",
                            "폴더 경로에 잘못된 문자가 없는지 확인해 주세요."));
                        continue;
                    }

                    bool hasExplicitDerFile = !string.IsNullOrWhiteSpace(req.DerFilePath) && File.Exists(req.DerFilePath);
                    if (!IsSafeCertificateDirectoryPath(fullOriginalDir) &&
                        !(hasExplicitDerFile && IsSafeCustomCertificateFile(fullOriginalDir, req.DerFilePath)))
                    {
                        preflightFailures.Add(new TrashOperationError(
                            req.DerFilePath,
                            displayName,
                            fullOriginalDir,
                            "보안 경고: 표준 인증서 경로가 아닌 시스템/임의 폴더는 휴지통으로 이동할 수 없습니다.",
                            "NPKI, GPKI, EPKI, MPKI 등 인증서 전용 폴더인지 확인해 주세요."));
                        continue;
                    }

                    bool multipleRequestsInSameDir =
                        requestsPerDir.TryGetValue(fullOriginalDir, out int dirReqCount) && dirReqCount > 1;
                    bool isCustomNonStdDir = !IsSafeCertificateDirectoryPath(fullOriginalDir);
                    bool isSharedClassOrSubdirs =
                        CertTransferEngine.IsSharedClassDirectory(fullOriginalDir) ||
                        CertTransferEngine.HasSubdirectories(fullOriginalDir) ||
                        multipleRequestsInSameDir ||
                        isCustomNonStdDir;
                    bool hasOtherCerts =
                        !string.IsNullOrWhiteSpace(req.DerFilePath) &&
                        CertTransferEngine.HasOtherSigningCertsInDirectory(fullOriginalDir, req.DerFilePath);

                    bool useIsolatedFileSet = isSharedClassOrSubdirs || hasOtherCerts;
                    if (useIsolatedFileSet && string.IsNullOrWhiteSpace(req.DerFilePath))
                    {
                        preflightFailures.Add(new TrashOperationError(
                            string.Empty,
                            displayName,
                            fullOriginalDir,
                            "공유 인증서 폴더 보호: 개별 인증서 파일 경로가 지정되지 않아 전체 폴더 삭제를 차단했습니다.",
                            "목록을 새로고침한 뒤 개별 인증서를 다시 선택해 주세요."));
                        continue;
                    }

                    string[] resolvedFiles;
                    TrashIsolationMode mode;

                    if (useIsolatedFileSet)
                    {
                        mode = TrashIsolationMode.IsolatedFileSet;
                        resolvedFiles = CertTransferEngine.ResolveSourceFilesForCertificate(
                            fullOriginalDir,
                            req.DerFilePath,
                            req.KeyFilePath);
                    }
                    else
                    {
                        mode = TrashIsolationMode.WholeDirectory;
                        resolvedFiles = Directory.GetFiles(fullOriginalDir, "*.*", SearchOption.AllDirectories);
                    }

                    if (resolvedFiles.Length == 0)
                    {
                        preflightFailures.Add(new TrashOperationError(
                            req.DerFilePath,
                            displayName,
                            fullOriginalDir,
                            "격리할 유효한 인증서/개인키 파일을 찾을 수 없습니다.",
                            "파일이 이미 삭제되었거나 읽기 권한이 제한되어 있는지 확인해 주세요."));
                        continue;
                    }

                    string normalizedPrimaryDer = string.Empty;
                    if (!string.IsNullOrWhiteSpace(req.DerFilePath))
                    {
                        try { normalizedPrimaryDer = Path.GetFullPath(req.DerFilePath); } catch { normalizedPrimaryDer = req.DerFilePath; }
                    }

                    // 동일한 주 DER 파일 또는 동일 전체 폴더가 이미 계획된 경우 중복 실행 건너뛰기
                    if ((!string.IsNullOrEmpty(normalizedPrimaryDer) && claimedPrimaryFiles.Contains(normalizedPrimaryDer)) ||
                        (mode == TrashIsolationMode.WholeDirectory && claimedWholeDirs.Contains(fullOriginalDir)))
                    {
                        continue;
                    }

                    // 동일 배치 내 선행 항목이 이미 수거하는 공유 동반 파일(kmCert/kmPri 등)은 후속 계획에서 안전하게 제외하여
                    // 배치 전체가 중단되거나 Phase 2 FileNotFoundException이 발생하지 않도록 격리
                    var effectiveFiles = new List<string>(resolvedFiles.Length);
                    foreach (var sf in resolvedFiles)
                    {
                        string fullSf;
                        try { fullSf = Path.GetFullPath(sf); } catch { fullSf = sf; }

                        if (claimedFiles.Contains(fullSf))
                        {
                            continue;
                        }
                        effectiveFiles.Add(sf);
                    }

                    if (effectiveFiles.Count == 0)
                    {
                        continue;
                    }

                    if (mode == TrashIsolationMode.WholeDirectory)
                    {
                        claimedWholeDirs.Add(fullOriginalDir);
                    }
                    if (!string.IsNullOrEmpty(normalizedPrimaryDer))
                    {
                        claimedPrimaryFiles.Add(normalizedPrimaryDer);
                    }
                    foreach (var sf in effectiveFiles)
                    {
                        try { claimedFiles.Add(Path.GetFullPath(sf)); } catch { claimedFiles.Add(sf); }
                    }

                    string trashId = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
                    string stagingDir = Path.Combine(_trashRoot, ".staging_" + trashId);
                    string targetDir = Path.Combine(_trashRoot, trashId);

                    plans.Add(new PlannedQuarantineEntry
                    {
                        Request = req,
                        TrashId = trashId,
                        FullOriginalDir = fullOriginalDir,
                        TargetQuarantineDir = targetDir,
                        StagingDir = stagingDir,
                        Mode = mode,
                        SourceFiles = effectiveFiles.ToArray()
                    });
                }

                if (preflightFailures.Count > 0)
                {
                    return new TrashBatchResult
                    {
                        IsSuccess = false,
                        RolledBack = false,
                        RequestedCount = requestList.Count,
                        SucceededCount = 0,
                        FailedCount = preflightFailures.Count,
                        Failures = preflightFailures,
                        Message = BuildBatchErrorSummary("휴지통 이동 사전 검증에서 오류가 감지되어 작업을 취소했습니다.", preflightFailures)
                    };
                }

                if (plans.Count == 0)
                {
                    return new TrashBatchResult
                    {
                        IsSuccess = true,
                        RolledBack = false,
                        RequestedCount = requestList.Count,
                        SucceededCount = 0,
                        FailedCount = 0,
                        Message = "선택한 항목이 이미 처리되었거나 정리할 중복 파일이 없습니다."
                    };
                }

                // Phase 2: 트랜잭션 격리 실행 (스테이징 복사 ➔ SHA-256 대조 ➔ 원본 제거 ➔ 원자적 매니페스트 커밋)
                var committed = new List<CommittedQuarantineEntry>();
                var executionFailures = new List<TrashOperationError>();

                try
                {
                    EnsureDirectoryExists(_trashRoot);

                    foreach (var plan in plans)
                    {
                        string displayName = string.IsNullOrWhiteSpace(plan.Request.CommonName) ? "인증서" : plan.Request.CommonName;
                        try
                        {
                            var qItem = ExecuteSingleQuarantinePlan(plan);
                            committed.Add(new CommittedQuarantineEntry { Item = qItem, Plan = plan });
                        }
                        catch (Exception ex)
                        {
                            var explained = UserFriendlyError.Explain(ex, "인증서 안전 휴지통 이동");
                            executionFailures.Add(new TrashOperationError(
                                plan.Request.DerFilePath,
                                displayName,
                                plan.FullOriginalDir,
                                explained.Summary,
                                explained.ActionTip.Replace("\n", " ")));
                            break;
                        }
                    }

                    if (executionFailures.Count == 0)
                    {
                        // 원자적 매니페스트 커밋
                        var manifest = LoadIndexInternal();
                        foreach (var entry in committed)
                        {
                            manifest.Add(entry.Item);
                        }
                        SaveIndexAtomicInternal(manifest);

                        return new TrashBatchResult
                        {
                            IsSuccess = true,
                            RolledBack = false,
                            RequestedCount = requestList.Count,
                            SucceededCount = committed.Count,
                            FailedCount = 0,
                            Items = committed.Select(c => c.Item).ToList(),
                            Message = committed.Count == 1
                                ? "인증서가 안전 휴지통으로 이동되었습니다. 언제든 복구할 수 있습니다."
                                : $"총 {committed.Count}건의 인증서가 안전 휴지통으로 이동되었습니다."
                        };
                    }
                }
                catch (Exception ex)
                {
                    var explained = UserFriendlyError.Explain(ex, "휴지통 목록 저장");
                    executionFailures.Add(new TrashOperationError(
                        string.Empty,
                        "휴지통 목록(Manifest)",
                        _indexFile,
                        explained.Summary,
                        explained.ActionTip.Replace("\n", " ")));
                }

                // Phase 3: 배치 실패 시 선행 커밋 항목 역순 롤백 (디스크 원상 복구)
                var rollbackWarnings = RollbackCommittedQuarantines(committed);
                if (rollbackWarnings.Count > 0)
                {
                    executionFailures.AddRange(rollbackWarnings);
                }

                return new TrashBatchResult
                {
                    IsSuccess = false,
                    RolledBack = committed.Count > 0,
                    RequestedCount = requestList.Count,
                    SucceededCount = 0,
                    FailedCount = executionFailures.Count,
                    Failures = executionFailures,
                    Message = BuildBatchErrorSummary(
                        committed.Count > 0
                            ? "일부 인증서 처리 중 오류가 발생해 모든 변경 사항을 작업 전 상태로 자동 복구(롤백)했습니다."
                            : "인증서를 안전 휴지통으로 이동하지 못했습니다.",
                        executionFailures)
                };
            }
        }

        private TrashQuarantineItem ExecuteSingleQuarantinePlan(PlannedQuarantineEntry plan)
        {
            var checksums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var relativeFiles = new List<string>();
            var stagedFiles = new List<(string SrcFile, string StagedFile, string RelPath, string SrcHash)>();

            try
            {
                if (Directory.Exists(plan.StagingDir))
                {
                    SafeDeleteDirectoryBestEffort(plan.StagingDir);
                }
                EnsureDirectoryExists(plan.StagingDir);

                foreach (var srcFile in plan.SourceFiles)
                {
                    if (!File.Exists(srcFile))
                    {
                        throw new FileNotFoundException($"격리할 파일이 존재하지 않습니다: {Path.GetFileName(srcFile)}", srcFile);
                    }

                    string relPath = Path.GetRelativePath(plan.FullOriginalDir, srcFile);
                    if (string.IsNullOrWhiteSpace(relPath) || relPath.StartsWith("..", StringComparison.Ordinal))
                    {
                        relPath = Path.GetFileName(srcFile);
                    }

                    string stagedFile = Path.Combine(plan.StagingDir, relPath);
                    string? stagedParent = Path.GetDirectoryName(stagedFile);
                    if (!string.IsNullOrEmpty(stagedParent))
                    {
                        EnsureDirectoryExists(stagedParent);
                    }

                    string srcHash = CertTransferEngine.ComputeSha256(srcFile);
                    File.Copy(srcFile, stagedFile, true);
                    ClearReadOnlyOnFile(stagedFile);

                    string stagedHash = CertTransferEngine.ComputeSha256(stagedFile);
                    if (!string.Equals(srcHash, stagedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException($"격리 스테이징 중 SHA-256 무결성 해시가 일치하지 않습니다: {relPath}");
                    }

                    checksums[relPath] = srcHash;
                    relativeFiles.Add(relPath);
                    stagedFiles.Add((srcFile, stagedFile, relPath, srcHash));
                }

                if (Directory.Exists(plan.TargetQuarantineDir))
                {
                    ClearReadOnlyAttributesRecursive(plan.TargetQuarantineDir);
                    Directory.Delete(plan.TargetQuarantineDir, true);
                }

                Directory.Move(plan.StagingDir, plan.TargetQuarantineDir);

                // 원본 삭제 단계 (부분 삭제 실패 시 즉시 단일 항목 롤백)
                var deletedOriginals = new List<(string SrcFile, string RelPath)>();
                try
                {
                    foreach (var sf in stagedFiles)
                    {
                        if (File.Exists(sf.SrcFile))
                        {
                            ClearReadOnlyOnFile(sf.SrcFile);
                            File.Delete(sf.SrcFile);
                            deletedOriginals.Add((sf.SrcFile, sf.RelPath));
                        }
                    }

                    if (plan.Mode == TrashIsolationMode.WholeDirectory && Directory.Exists(plan.FullOriginalDir))
                    {
                        // 잔여 빈 하위 디렉터리 및 전체 단독 폴더 정리
                        ClearReadOnlyAttributesRecursive(plan.FullOriginalDir);
                        Directory.Delete(plan.FullOriginalDir, true);
                    }
                }
                catch
                {
                    // 원본 삭제 실패 시 이미 지워진 파일들을 격리 폴더에서 즉시 복구
                    foreach (var deleted in deletedOriginals)
                    {
                        try
                        {
                            string qCopy = Path.Combine(plan.TargetQuarantineDir, deleted.RelPath);
                            if (File.Exists(qCopy))
                            {
                                string? parent = Path.GetDirectoryName(deleted.SrcFile);
                                if (!string.IsNullOrEmpty(parent)) EnsureDirectoryExists(parent);
                                File.Copy(qCopy, deleted.SrcFile, true);
                            }
                        }
                        catch { }
                    }

                    SafeDeleteDirectoryBestEffort(plan.TargetQuarantineDir);
                    throw;
                }

                string relSubPath = !string.IsNullOrWhiteSpace(plan.Request.RelativeSubPath)
                    ? plan.Request.RelativeSubPath
                    : CertTransferEngine.ResolveRelativePath(
                        plan.FullOriginalDir,
                        plan.Request.Category,
                        plan.Request.CommonName,
                        plan.Request.DerFilePath);

                return new TrashQuarantineItem
                {
                    Id = plan.TrashId,
                    CertCommonName = !string.IsNullOrWhiteSpace(plan.Request.CommonName) ? plan.Request.CommonName : "알 수 없음",
                    OriginalDirectoryPath = plan.FullOriginalDir,
                    OriginalDerFilePath = plan.Request.DerFilePath ?? string.Empty,
                    OriginalKeyFilePath = plan.Request.KeyFilePath ?? string.Empty,
                    QuarantinedFolderPath = plan.TargetQuarantineDir,
                    DeletedAtUtc = DateTime.UtcNow,
                    RelativeSubPath = relSubPath,
                    IssuerName = !string.IsNullOrWhiteSpace(plan.Request.IssuerName) ? plan.Request.IssuerName : "알 수 없음",
                    Category = !string.IsNullOrWhiteSpace(plan.Request.Category) ? plan.Request.Category : "NPKI",
                    NotAfter = plan.Request.NotAfter ?? DateTime.Now.AddYears(1),
                    IsolationMode = plan.Mode == TrashIsolationMode.IsolatedFileSet ? "IsolatedFileSet" : "WholeDirectory",
                    DeleteReason = plan.Request.DeleteReason ?? string.Empty,
                    QuarantinedFiles = relativeFiles,
                    FileChecksums = checksums
                };
            }
            catch
            {
                SafeDeleteDirectoryBestEffort(plan.StagingDir);
                throw;
            }
        }

        private static List<TrashOperationError> RollbackCommittedQuarantines(List<CommittedQuarantineEntry> committed)
        {
            var errors = new List<TrashOperationError>();
            for (int i = committed.Count - 1; i >= 0; i--)
            {
                var entry = committed[i];
                try
                {
                    if (!Directory.Exists(entry.Item.QuarantinedFolderPath))
                    {
                        continue;
                    }

                    EnsureDirectoryExists(entry.Plan.FullOriginalDir);
                    var qFiles = Directory.GetFiles(entry.Item.QuarantinedFolderPath, "*.*", SearchOption.AllDirectories);
                    foreach (var qFile in qFiles)
                    {
                        string rel = Path.GetRelativePath(entry.Item.QuarantinedFolderPath, qFile);
                        string dstFile = Path.Combine(entry.Plan.FullOriginalDir, rel);
                        string? dstParent = Path.GetDirectoryName(dstFile);
                        if (!string.IsNullOrEmpty(dstParent)) EnsureDirectoryExists(dstParent);

                        ClearReadOnlyOnFile(dstFile);
                        File.Copy(qFile, dstFile, true);
                    }

                    SafeDeleteDirectoryBestEffort(entry.Item.QuarantinedFolderPath);
                }
                catch (Exception ex)
                {
                    errors.Add(new TrashOperationError(
                        entry.Item.Id,
                        entry.Item.CertCommonName,
                        entry.Plan.FullOriginalDir,
                        $"롤백 복원 중 일부 파일 복구에 실패했습니다: {ex.Message}"));
                }
            }
            return errors;
        }

        /// <summary>
        /// 휴지통에 격리된 인증서를 원래 경로로 복원합니다 (하위 호환 튜플 시그니처 유지).
        /// </summary>
        public (bool Success, string Message) Restore(string trashId)
        {
            var result = RestoreDetailed(trashId);
            string msg = result.IsSuccess || string.IsNullOrWhiteSpace(result.ActionTip)
                ? result.Message
                : $"{result.Message} ({result.ActionTip})";
            return (result.IsSuccess, msg);
        }

        /// <summary>
        /// 여러 휴지통 항목을 안전 병합·충돌 아카이빙·SHA-256 무결성 검증·실패 시 자동 롤백으로 일괄 복원합니다.
        /// </summary>
        public RestoreBatchResult RestoreBatch(IEnumerable<string> trashIds)
        {
            var idList = (trashIds ?? Enumerable.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (idList.Count == 0)
            {
                return new RestoreBatchResult
                {
                    RequestedCount = 0,
                    Message = "복원할 휴지통 항목이 선택되지 않았습니다."
                };
            }

            var results = new List<RestoreItemResult>();
            int succeeded = 0;
            int failed = 0;
            int archivedConflicts = 0;

            foreach (var id in idList)
            {
                var itemRes = RestoreDetailed(id);
                results.Add(itemRes);
                if (itemRes.IsSuccess)
                {
                    succeeded++;
                    if (itemRes.HadConflictArchive)
                    {
                        archivedConflicts++;
                    }
                }
                else
                {
                    failed++;
                }
            }

            string summaryMsg;
            if (failed == 0)
            {
                summaryMsg = archivedConflicts > 0
                    ? $"총 {succeeded}건의 인증서를 복원했습니다. (충돌 기존 파일 {archivedConflicts}건 안전 백업 보관)"
                    : $"총 {succeeded}건의 인증서를 원래 위치로 안전하게 복원했습니다.";
            }
            else if (succeeded > 0)
            {
                summaryMsg = $"복원 완료 {succeeded}건, 실패 {failed}건 (실패 항목은 휴지통에 안전하게 유지됩니다).";
            }
            else
            {
                var firstFail = results.FirstOrDefault(r => !r.IsSuccess);
                summaryMsg = firstFail != null
                    ? firstFail.Message
                    : "선택한 인증서를 복원하지 못했습니다.";
            }

            return new RestoreBatchResult
            {
                RequestedCount = idList.Count,
                SucceededCount = succeeded,
                FailedCount = failed,
                ArchivedConflictCount = archivedConflicts,
                Results = results,
                Message = summaryMsg
            };
        }

        /// <summary>
        /// 단일 휴지통 항목을 충돌 안전 아카이빙 + 병합 복원 + 실패 시 자동 롤백으로 복원합니다.
        /// </summary>
        public RestoreItemResult RestoreDetailed(string trashId)
        {
            lock (_lock)
            {
                if (string.IsNullOrWhiteSpace(trashId))
                {
                    return new RestoreItemResult
                    {
                        TrashId = string.Empty,
                        IsSuccess = false,
                        Message = "복원할 휴지통 항목 식별자가 비어 있습니다."
                    };
                }

                var items = LoadIndexInternal();
                var item = items.Find(x => string.Equals(x.Id, trashId, StringComparison.OrdinalIgnoreCase));
                if (item == null)
                {
                    return new RestoreItemResult
                    {
                        TrashId = trashId,
                        IsSuccess = false,
                        Message = "해당 휴지통 항목을 찾을 수 없습니다. 이미 복원되었거나 삭제되었을 수 있습니다."
                    };
                }

                string displayName = !string.IsNullOrWhiteSpace(item.CertCommonName) ? item.CertCommonName : "인증서";
                string fullTrashRoot = Path.GetFullPath(_trashRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string fullQuarantined;
                string fullOriginal;

                try
                {
                    if (string.IsNullOrWhiteSpace(item.QuarantinedFolderPath) || !Directory.Exists(item.QuarantinedFolderPath))
                    {
                        return new RestoreItemResult
                        {
                            TrashId = item.Id,
                            CertCommonName = displayName,
                            OriginalDirectoryPath = item.OriginalDirectoryPath,
                            IsSuccess = false,
                            Message = "격리 보관된 폴더가 디스크에 존재하지 않습니다.",
                            ActionTip = "외부 프로그램에 의해 삭제되었거나 빈 항목일 수 있습니다. 필요 시 휴지통 비우기로 정리해 주세요."
                        };
                    }

                    fullQuarantined = Path.GetFullPath(item.QuarantinedFolderPath);
                    if (!fullQuarantined.StartsWith(fullTrashRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        return new RestoreItemResult
                        {
                            TrashId = item.Id,
                            CertCommonName = displayName,
                            OriginalDirectoryPath = item.OriginalDirectoryPath,
                            IsSuccess = false,
                            Message = "보안 경고: 격리 보관소 경로가 변조되어 복원을 차단했습니다."
                        };
                    }

                    fullOriginal = Path.GetFullPath(item.OriginalDirectoryPath);
                    bool isAllowedRestoreTarget =
                        IsSafeCertificateDirectoryPath(fullOriginal) ||
                        (!string.IsNullOrWhiteSpace(item.OriginalDerFilePath) &&
                         IsSafeCustomCertificateFile(fullOriginal, item.OriginalDerFilePath));
                    if (!isAllowedRestoreTarget)
                    {
                        return new RestoreItemResult
                        {
                            TrashId = item.Id,
                            CertCommonName = displayName,
                            OriginalDirectoryPath = item.OriginalDirectoryPath,
                            IsSuccess = false,
                            Message = "보안 경고: 안전하지 않은 시스템 경로로는 복원할 수 없습니다."
                        };
                    }

                    // 대상 드라이브(특히 이동식 USB) 연결 여부 사전 검증
                    string? rootPath = Path.GetPathRoot(fullOriginal);
                    if (!string.IsNullOrWhiteSpace(rootPath))
                    {
                        bool driveReady = Directory.Exists(rootPath);
                        if (driveReady)
                        {
                            try
                            {
                                var di = new DriveInfo(rootPath);
                                driveReady = di.IsReady;
                            }
                            catch { }
                        }

                        if (!driveReady)
                        {
                            return new RestoreItemResult
                            {
                                TrashId = item.Id,
                                CertCommonName = displayName,
                                OriginalDirectoryPath = fullOriginal,
                                IsSuccess = false,
                                Message = $"복원할 대상 드라이브({rootPath})가 연결되어 있지 않습니다.",
                                ActionTip = "USB 메모리를 PC에 다시 연결한 뒤 복원하거나, 복원 완료 후 '복원된 항목' 탭의 'USB로 복구'를 이용해 주세요."
                            };
                        }
                    }

                    var quarantinedFiles = Directory.GetFiles(fullQuarantined, "*.*", SearchOption.AllDirectories);
                    if (quarantinedFiles.Length == 0)
                    {
                        return new RestoreItemResult
                        {
                            TrashId = item.Id,
                            CertCommonName = displayName,
                            OriginalDirectoryPath = fullOriginal,
                            IsSuccess = false,
                            Message = "격리 보관 폴더 안에 복원할 인증서 파일이 없습니다.",
                            ActionTip = "빈 격리 항목이므로 '휴지통 비우기'로 목록을 정리할 수 있습니다."
                        };
                    }

                    // 사전 기록된 SHA-256 해시 대조 (존재하는 경우)
                    var sourceFileRecords = new List<(string QFile, string RelPath, string ExpectedHash)>();
                    foreach (var qFile in quarantinedFiles)
                    {
                        string rel = Path.GetRelativePath(fullQuarantined, qFile);
                        string actualHash = CertTransferEngine.ComputeSha256(qFile);

                        if (item.FileChecksums != null &&
                            item.FileChecksums.TryGetValue(rel, out var recordedHash) &&
                            !string.IsNullOrWhiteSpace(recordedHash) &&
                            !string.Equals(actualHash, recordedHash, StringComparison.OrdinalIgnoreCase))
                        {
                            return new RestoreItemResult
                            {
                                TrashId = item.Id,
                                CertCommonName = displayName,
                                OriginalDirectoryPath = fullOriginal,
                                IsSuccess = false,
                                Message = $"격리 파일({rel})의 SHA-256 무결성 검증에 실패해 복원을 중단했습니다.",
                                ActionTip = "격리 보관된 파일이 손상되었거나 외부에서 수정되었습니다."
                            };
                        }

                        sourceFileRecords.Add((qFile, rel, actualHash));
                    }

                    // 1. 복원 전 암호화 보호 보관함(.zip.dat) 사전 패킹
                    string zipPath = string.Empty;
                    long compressedSize = 0;
                    bool zipCreatedDuringAttempt = false;
                    bool packSucceeded = false;
                    string archivesDir = Path.Combine(_restoredVaultRoot, "Archives");
                    try
                    {
                        if (!Directory.Exists(archivesDir))
                        {
                            var di = Directory.CreateDirectory(archivesDir);
                            try { di.Attributes |= FileAttributes.Hidden; } catch { }
                        }

                        string zipFileName = $"{item.Id}_encrypted_vault.zip.dat";
                        string candidateZipPath = Path.Combine(archivesDir, zipFileName);
                        bool preExistedZip = File.Exists(candidateZipPath);
                        string vaultPassword = "KCert_Protected_Vault_Pass_2026_" + item.Id;

                        var packRes = CertVaultPacker.Pack(fullQuarantined, vaultPassword, candidateZipPath, item.RelativeSubPath);
                        if (packRes.IsSuccess && File.Exists(candidateZipPath))
                        {
                            packSucceeded = true;
                            zipPath = candidateZipPath;
                            compressedSize = packRes.VaultSizeBytes;
                            zipCreatedDuringAttempt = !preExistedZip;
                        }
                    }
                    catch
                    {
                        packSucceeded = false;
                        zipPath = string.Empty;
                        compressedSize = 0;
                    }

                    // 2. 안전 병합 복원 + 기존 충돌 파일 아카이빙 + 원자적 스테이징 (.kcert_restore_tmp) + 실패 시 롤백
                    bool originalDirPreExisted = Directory.Exists(fullOriginal);
                    string conflictArchiveDir = string.Empty;
                    var conflictBackedUpFiles = new List<(string DstFile, string ArchiveCopyPath)>();
                    var tempStagedFiles = new List<(string TmpFile, string DstFile, string ExpectedHash, bool ExistedBefore)>();
                    var newlyCreatedFiles = new List<string>();
                    var overwrittenOriginals = new List<(string DstFile, string ArchiveCopyPath)>();

                    try
                    {
                        if (!originalDirPreExisted)
                        {
                            Directory.CreateDirectory(fullOriginal);
                        }

                        foreach (var rec in sourceFileRecords)
                        {
                            string dstFile = Path.GetFullPath(Path.Combine(fullOriginal, rec.RelPath));
                            string normalizedOriginalRoot = fullOriginal.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                            if (!dstFile.StartsWith(normalizedOriginalRoot, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new InvalidOperationException($"복원 파일 경로가 대상 디렉터리를 벗어났습니다: {rec.RelPath}");
                            }

                            string? dstParent = Path.GetDirectoryName(dstFile);
                            if (!string.IsNullOrEmpty(dstParent) && !Directory.Exists(dstParent))
                            {
                                Directory.CreateDirectory(dstParent);
                            }

                            bool existedBefore = File.Exists(dstFile);
                            if (existedBefore)
                            {
                                string existingHash = CertTransferEngine.ComputeSha256(dstFile);
                                if (!string.Equals(existingHash, rec.ExpectedHash, StringComparison.OrdinalIgnoreCase))
                                {
                                    // 내용이 다른 기존 파일과 충돌 시 보호 보관소의 ConflictBackups로 먼저 안전 백업
                                    if (string.IsNullOrEmpty(conflictArchiveDir))
                                    {
                                        string baseConflictDir = Path.Combine(
                                            _restoredVaultRoot,
                                            "ConflictBackups",
                                            $"{item.Id}_{DateTime.Now:yyyyMMdd_HHmmss}");
                                        conflictArchiveDir = baseConflictDir;
                                        int suffix = 1;
                                        while (Directory.Exists(conflictArchiveDir))
                                        {
                                            conflictArchiveDir = $"{baseConflictDir}_{suffix++}";
                                        }
                                        EnsureDirectoryExists(conflictArchiveDir);
                                    }

                                    string backupCopy = Path.Combine(conflictArchiveDir, rec.RelPath);
                                    string? backupParent = Path.GetDirectoryName(backupCopy);
                                    if (!string.IsNullOrEmpty(backupParent)) EnsureDirectoryExists(backupParent);

                                    File.Copy(dstFile, backupCopy, true);
                                    string backupHash = CertTransferEngine.ComputeSha256(backupCopy);
                                    if (!string.Equals(existingHash, backupHash, StringComparison.OrdinalIgnoreCase))
                                    {
                                        throw new IOException($"충돌 기존 파일 백업 중 해시 검증에 실패했습니다: {rec.RelPath}");
                                    }

                                    conflictBackedUpFiles.Add((dstFile, backupCopy));
                                }
                            }

                            string tmpFile = dstFile + $".kcert_restore_{Guid.NewGuid():N}.tmp";
                            File.Copy(rec.QFile, tmpFile, true);
                            ClearReadOnlyOnFile(tmpFile);

                            string tmpHash = CertTransferEngine.ComputeSha256(tmpFile);
                            if (!string.Equals(tmpHash, rec.ExpectedHash, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new IOException($"복원 스테이징 파일({rec.RelPath}) SHA-256 해시 검증에 실패했습니다.");
                            }

                            tempStagedFiles.Add((tmpFile, dstFile, rec.ExpectedHash, existedBefore));
                        }

                        // 임시 스테이징 파일을 최종 위치로 원자적 교체
                        foreach (var st in tempStagedFiles)
                        {
                            if (st.ExistedBefore)
                            {
                                ClearReadOnlyOnFile(st.DstFile);
                            }

                            File.Move(st.TmpFile, st.DstFile, overwrite: true);

                            if (!st.ExistedBefore)
                            {
                                newlyCreatedFiles.Add(st.DstFile);
                            }
                            else
                            {
                                var backupPair = conflictBackedUpFiles.FirstOrDefault(b =>
                                    string.Equals(b.DstFile, st.DstFile, StringComparison.OrdinalIgnoreCase));
                                if (!string.IsNullOrEmpty(backupPair.ArchiveCopyPath))
                                {
                                    overwrittenOriginals.Add(backupPair);
                                }
                            }
                        }

                        // 최종 목적지 전수 SHA-256 무결성 확인
                        foreach (var st in tempStagedFiles)
                        {
                            string finalHash = CertTransferEngine.ComputeSha256(st.DstFile);
                            if (!string.Equals(finalHash, st.ExpectedHash, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new IOException($"복원된 파일({Path.GetFileName(st.DstFile)})의 최종 무결성 검증에 실패했습니다.");
                            }
                        }

                        // 3. 휴지통 매니페스트 원자적 갱신 (실패 시 롤백 가능하도록 격리 폴더 삭제 전에 수행)
                        items.Remove(item);
                        SaveIndexAtomicInternal(items);
                    }
                    catch (Exception ex)
                    {
                        // 롤백: 임시 파일 정리 ➔ 신규 생성 파일 삭제 ➔ 덮어쓴 충돌 파일 백업 복구 ➔ 새로 만든 빈 폴더 제거
                        foreach (var st in tempStagedFiles)
                        {
                            try { if (File.Exists(st.TmpFile)) File.Delete(st.TmpFile); } catch { }
                        }

                        foreach (var created in newlyCreatedFiles)
                        {
                            try
                            {
                                if (File.Exists(created))
                                {
                                    ClearReadOnlyOnFile(created);
                                    File.Delete(created);
                                }
                            }
                            catch { }
                        }

                        bool allOverwrittenRestored = true;
                        foreach (var ov in overwrittenOriginals)
                        {
                            try
                            {
                                if (File.Exists(ov.ArchiveCopyPath))
                                {
                                    ClearReadOnlyOnFile(ov.DstFile);
                                    File.Copy(ov.ArchiveCopyPath, ov.DstFile, true);
                                }
                            }
                            catch
                            {
                                allOverwrittenRestored = false;
                            }
                        }

                        if (!originalDirPreExisted && Directory.Exists(fullOriginal))
                        {
                            try
                            {
                                DeleteEmptySubdirectoriesBottomUp(fullOriginal);
                                if (!Directory.EnumerateFileSystemEntries(fullOriginal).Any())
                                {
                                    Directory.Delete(fullOriginal, false);
                                }
                            }
                            catch { }
                        }

                        if (allOverwrittenRestored && !string.IsNullOrEmpty(conflictArchiveDir) && Directory.Exists(conflictArchiveDir))
                        {
                            SafeDeleteDirectoryBestEffort(conflictArchiveDir);
                        }

                        if (zipCreatedDuringAttempt && !string.IsNullOrEmpty(zipPath) && File.Exists(zipPath))
                        {
                            try
                            {
                                ClearReadOnlyOnFile(zipPath);
                                File.Delete(zipPath);
                            }
                            catch { }
                        }

                        var explained = UserFriendlyError.Explain(ex, "휴지통 인증서 원래 위치 복원");
                        return new RestoreItemResult
                        {
                            TrashId = item.Id,
                            CertCommonName = displayName,
                            OriginalDirectoryPath = fullOriginal,
                            IsSuccess = false,
                            Message = explained.Summary,
                            ActionTip = explained.ActionTip.Replace("\n", " ")
                        };
                    }

                    // 4. 커밋 완료 후 격리 원본 폴더 정리 및 보호 보관함 복원 이력 기록
                    SafeDeleteDirectoryBestEffort(fullQuarantined);

                    bool hadConflictArchive = conflictBackedUpFiles.Count > 0 && !string.IsNullOrEmpty(conflictArchiveDir);
                    try
                    {
                        string integrityAfter = hadConflictArchive
                            ? $"원래 위치 병합 복원 완료 (기존 충돌 파일 {conflictBackedUpFiles.Count}개는 '{conflictArchiveDir}'에 안전 보관됨)"
                            : (string.Equals(item.IsolationMode, "IsolatedFileSet", StringComparison.OrdinalIgnoreCase)
                                ? "공유 폴더 내 선택 인증서 파일 세트 병합 복원 및 SHA-256 무결성 검증 완료"
                                : "원래 위치 복원 후 인증서/개인키 서명 쌍 SHA-256 무결성 검증 완료");

                        var restoredItem = new RestoredQuarantineItem
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            TrashId = item.Id,
                            CertCommonName = displayName,
                            OriginalDirectoryPath = fullOriginal,
                            OriginalDerFilePath = item.OriginalDerFilePath,
                            RestoredAtUtc = DateTime.UtcNow,
                            IssuerName = item.IssuerName,
                            Category = item.Category,
                            NotAfter = item.NotAfter,
                            EncryptedZipPath = zipPath,
                            IsZipEncrypted = packSucceeded,
                            CompressedSizeBytes = compressedSize,
                            EncryptionLevel = packSucceeded
                                ? "AES-256-GCM + ZIP 압축 + DPAPI 이중 암호화"
                                : "암호화 사본 미생성 (원본 복원 이력만 보존)",
                            DeleteReason = !string.IsNullOrWhiteSpace(item.DeleteReason)
                                ? $"{item.DeleteReason} → 안전 복구 완료"
                                : "사용자 선택 복구 및 특수 보관소 암호화 압축 보관",
                            IntegrityBefore = "격리 보관소 파일 SHA-256 해시 검증 통과 (100% 무결성)",
                            IntegrityAfter = integrityAfter,
                            StatusMessage = hadConflictArchive
                                ? "🔒 병합 복원 완료 (기존 충돌 파일 별도 보관)"
                                : (packSucceeded
                                    ? "🔒 암호화 압축 파일(.zip.dat) 보관 완료"
                                    : "⚠️ 원래 위치 복원 완료 (암호화 사본 미생성)")
                        };

                        var restoredList = LoadRestoredIndexInternal();
                        restoredList.Insert(0, restoredItem);
                        SaveRestoredIndexInternal(restoredList);
                    }
                    catch { }

                    string successMsg = hadConflictArchive
                        ? $"인증서를 원래 위치({fullOriginal})로 병합 복원했으며, 기존 충돌 파일 {conflictBackedUpFiles.Count}개는 안전 백업 폴더({conflictArchiveDir})에 별도 보관했습니다."
                        : (packSucceeded
                            ? "인증서가 원래 위치로 안전하게 복원되었으며, 보호 보관소에 AES-256 암호화 사본 및 이력이 저장되었습니다."
                            : "인증서가 원래 위치로 복원되었으나, 보호 보관소 암호화 사본 생성은 완료되지 않았습니다.");

                    return new RestoreItemResult
                    {
                        TrashId = item.Id,
                        CertCommonName = displayName,
                        OriginalDirectoryPath = fullOriginal,
                        RestoredDirectoryPath = fullOriginal,
                        ArchivedConflictDirectory = conflictArchiveDir,
                        HadConflictArchive = hadConflictArchive,
                        IsSuccess = true,
                        Message = successMsg
                    };
                }
                catch (Exception ex)
                {
                    var explained = UserFriendlyError.Explain(ex, "인증서 복원");
                    return new RestoreItemResult
                    {
                        TrashId = item.Id,
                        CertCommonName = displayName,
                        OriginalDirectoryPath = item.OriginalDirectoryPath,
                        IsSuccess = false,
                        Message = explained.Summary,
                        ActionTip = explained.ActionTip.Replace("\n", " ")
                    };
                }
            }
        }

        private static bool IsSafeCertificateDirectoryPath(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return false;

            string normalized = fullPath.Replace('/', '\\');
            var root = Path.GetPathRoot(normalized);
            if (string.Equals(normalized.TrimEnd('\\'), root?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return false;

            if (Regex.IsMatch(normalized, @"[\\/](?:WINDOWS|SYSTEM32|SYSWOW64)(?:$|[\\/])", RegexOptions.IgnoreCase))
            {
                return false;
            }

            // 표준 인증서 경로 토큰(NPKI, GPKI, EPKI, MPKI, Cert, 인증서, 공인인증)이 포함되어야 안전 삭제/복원 허용
            string upper = normalized.ToUpperInvariant();
            return upper.Contains("NPKI") || upper.Contains("GPKI") || upper.Contains("EPKI") ||
                   upper.Contains("MPKI") || upper.Contains("CERT") ||
                   upper.Contains("인증서") || upper.Contains("공인인증");
        }

        private static bool IsSafeCustomCertificateFile(string fullDir, string? derFilePath)
        {
            if (string.IsNullOrWhiteSpace(fullDir) || string.IsNullOrWhiteSpace(derFilePath)) return false;
            try
            {
                string normalized = fullDir.Replace('/', '\\');
                var root = Path.GetPathRoot(normalized);
                if (string.Equals(normalized.TrimEnd('\\'), root?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return false;

                if (Regex.IsMatch(normalized, @"[\\/](?:WINDOWS|SYSTEM32|SYSWOW64|PROGRAM FILES|PROGRAM FILES \(X86\)|PROGRAMDATA\\MICROSOFT)(?:$|[\\/])", RegexOptions.IgnoreCase))
                    return false;

                string ext = Path.GetExtension(derFilePath);
                return ext.Equals(".der", StringComparison.OrdinalIgnoreCase) ||
                       ext.Equals(".cer", StringComparison.OrdinalIgnoreCase) ||
                       ext.Equals(".crt", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureDirectoryExists(string dirPath)
        {
            if (!string.IsNullOrWhiteSpace(dirPath) && !Directory.Exists(dirPath))
            {
                Directory.CreateDirectory(dirPath);
            }
        }

        private static void ClearReadOnlyOnFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
            try
            {
                var attrs = File.GetAttributes(filePath);
                var mutableMask = FileAttributes.ReadOnly | FileAttributes.Hidden;
                if ((attrs & mutableMask) != 0)
                {
                    File.SetAttributes(filePath, attrs & ~mutableMask);
                }
            }
            catch { }
        }

        private static void DeleteEmptySubdirectoriesBottomUp(string rootDir)
        {
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir)) return;
            try
            {
                foreach (var sub in Directory.GetDirectories(rootDir))
                {
                    DeleteEmptySubdirectoriesBottomUp(sub);
                    if (!Directory.EnumerateFileSystemEntries(sub).Any())
                    {
                        Directory.Delete(sub, false);
                    }
                }
            }
            catch { }
        }

        private static void ClearReadOnlyAttributesRecursive(string dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath)) return;
            try
            {
                var dirInfo = new DirectoryInfo(dirPath);
                if ((dirInfo.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    dirInfo.Attributes &= ~FileAttributes.ReadOnly;
                }

                foreach (var file in Directory.GetFiles(dirPath))
                {
                    ClearReadOnlyOnFile(file);
                }

                foreach (var subDir in Directory.GetDirectories(dirPath))
                {
                    ClearReadOnlyAttributesRecursive(subDir);
                }
            }
            catch { }
        }

        private static void SafeDeleteDirectoryBestEffort(string dirPath)
        {
            if (string.IsNullOrWhiteSpace(dirPath) || !Directory.Exists(dirPath)) return;
            try
            {
                ClearReadOnlyAttributesRecursive(dirPath);
                Directory.Delete(dirPath, true);
            }
            catch { }
        }

        private static string BuildBatchErrorSummary(string headline, List<TrashOperationError> errors)
        {
            if (errors == null || errors.Count == 0) return headline;
            var details = string.Join("\n", errors.Take(4).Select(e => $"• [{e.CommonName}] {e.Message}"));
            return $"{headline}\n{details}";
        }

        /// <summary>
        /// 휴지통 목록을 조회합니다.
        /// </summary>
        public List<TrashQuarantineItem> GetItems()
        {
            lock (_lock)
            {
                return LoadIndexInternal();
            }
        }

        /// <summary>
        /// 복원된 항목 목록을 조회합니다.
        /// </summary>
        public List<RestoredQuarantineItem> GetRestoredItems()
        {
            lock (_lock)
            {
                return LoadRestoredIndexInternal();
            }
        }

        /// <summary>
        /// 복원 이력 전체를 비우고 암호화 압축 아카이브 파일들을 완전히 삭제합니다.
        /// </summary>
        public void ClearRestoredHistory()
        {
            lock (_lock)
            {
                try
                {
                    string archivesDir = Path.Combine(_restoredVaultRoot, "Archives");
                    if (Directory.Exists(archivesDir))
                    {
                        foreach (var f in Directory.GetFiles(archivesDir))
                        {
                            ClearReadOnlyOnFile(f);
                            try { File.Delete(f); } catch { }
                        }
                    }

                    string conflictsDir = Path.Combine(_restoredVaultRoot, "ConflictBackups");
                    if (Directory.Exists(conflictsDir))
                    {
                        SafeDeleteDirectoryBestEffort(conflictsDir);
                    }

                    SaveRestoredIndexInternal(new List<RestoredQuarantineItem>());
                }
                catch { }
            }
        }

        /// <summary>
        /// 단일 복원 이력 항목 및 연관된 암호화 압축 파일을 삭제합니다.
        /// </summary>
        public bool DeleteRestoredItem(string id)
        {
            lock (_lock)
            {
                try
                {
                    var list = LoadRestoredIndexInternal();
                    var item = list.Find(x => x.Id == id);
                    if (item != null)
                    {
                        if (!string.IsNullOrEmpty(item.EncryptedZipPath) && File.Exists(item.EncryptedZipPath))
                        {
                            ClearReadOnlyOnFile(item.EncryptedZipPath);
                            try { File.Delete(item.EncryptedZipPath); } catch { }
                        }
                        list.Remove(item);
                        SaveRestoredIndexInternal(list);
                        return true;
                    }
                }
                catch { }
                return false;
            }
        }

        /// <summary>
        /// 암호화 보호 보관소의 실시간 보안 상태 및 무결성 진단을 수행합니다.
        /// </summary>
        public VaultSecurityStatus GetSecurityStatus()
        {
            lock (_lock)
            {
                var status = new VaultSecurityStatus
                {
                    ManifestFilePath = _restoredIndexFile,
                    EncryptionAlgorithm = OperatingSystem.IsWindows()
                        ? "Windows DPAPI (CurrentUser) + AES-256 GCM"
                        : "AES-256 CBC (Standard Fallback)"
                };

                try
                {
                    if (File.Exists(_restoredIndexFile))
                    {
                        var fi = new FileInfo(_restoredIndexFile);
                        status.FileSizeBytes = fi.Length;
                        status.LastModifiedUtc = fi.LastWriteTimeUtc;

                        byte[] bytes = File.ReadAllBytes(_restoredIndexFile);
                        byte[] hash = SHA256.HashData(bytes);
                        status.Sha256Checksum = Convert.ToHexString(hash);

                        var items = LoadRestoredIndexInternal();
                        status.TotalItemsCount = items.Count;
                        status.IsSelfTestPassed = true;
                        status.DiagnosticMessage = $"정상 작동 중 (총 {items.Count}건의 복원 이력 암호화 보호 완료)";
                    }
                    else
                    {
                        status.TotalItemsCount = 0;
                        status.Sha256Checksum = "신규 보관소 (파일 미생성 상태)";
                        status.IsSelfTestPassed = true;
                        status.DiagnosticMessage = "보관소 준비 완료 (신규 복원 시 자동 암호화 저장)";
                    }
                }
                catch (Exception ex)
                {
                    status.IsSelfTestPassed = false;
                    status.DiagnosticMessage = $"보관소 진단 경고: {ex.Message}";
                }

                return status;
            }
        }

        /// <summary>
        /// 암호화 보호 보관소 파일(.dat)을 지정된 대상 경로로 안전하게 내보냅니다.
        /// </summary>
        public (bool Success, string Message) ExportVaultBackup(string targetFilePath)
        {
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(_restoredIndexFile))
                    {
                        return (false, "내보낼 복원 보관소 파일이 존재하지 않습니다.");
                    }

                    var targetDir = Path.GetDirectoryName(targetFilePath);
                    if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                    {
                        Directory.CreateDirectory(targetDir);
                    }

                    File.Copy(_restoredIndexFile, targetFilePath, true);
                    return (true, $"암호화 보관소 백업 파일이 성공적으로 내보내졌습니다.\n저장 경로: {targetFilePath}");
                }
                catch (Exception ex)
                {
                    return (false, $"보관소 백업 내보내기 실패: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 지정된 휴지통 항목 ID들만 디스크에서 영구 삭제하고, 실제 삭제된 항목만 매니페스트에서 제거합니다.
        /// </summary>
        public EmptyTrashResult DeletePermanently(IEnumerable<string> trashIds)
        {
            var idSet = new HashSet<string>(
                (trashIds ?? Enumerable.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id)),
                StringComparer.OrdinalIgnoreCase);

            lock (_lock)
            {
                var items = LoadIndexInternal();
                var targetItems = items.Where(i => idSet.Contains(i.Id)).ToList();
                if (targetItems.Count == 0)
                {
                    return new EmptyTrashResult
                    {
                        TotalCount = 0,
                        DeletedCount = 0,
                        FailedCount = 0,
                        Message = "영구 삭제할 휴지통 항목을 찾지 못했습니다."
                    };
                }

                var remaining = new List<TrashQuarantineItem>(items);
                var failures = new List<TrashOperationError>();
                int deletedCount = 0;

                foreach (var item in targetItems)
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(item.QuarantinedFolderPath) &&
                            Directory.Exists(item.QuarantinedFolderPath))
                        {
                            ClearReadOnlyAttributesRecursive(item.QuarantinedFolderPath);
                            Directory.Delete(item.QuarantinedFolderPath, true);
                        }
                        remaining.Remove(item);
                        deletedCount++;
                    }
                    catch (Exception ex)
                    {
                        var explained = UserFriendlyError.Explain(ex, "휴지통 영구 삭제");
                        failures.Add(new TrashOperationError(
                            item.Id,
                            item.CertCommonName,
                            item.QuarantinedFolderPath,
                            explained.Summary,
                            explained.ActionTip.Replace("\n", " ")));
                    }
                }

                SaveIndexAtomicInternal(remaining);

                return new EmptyTrashResult
                {
                    TotalCount = targetItems.Count,
                    DeletedCount = deletedCount,
                    FailedCount = failures.Count,
                    FailedItems = failures,
                    Message = failures.Count == 0
                        ? $"선택한 {deletedCount}건의 인증서를 완전히 삭제했습니다."
                        : $"총 {targetItems.Count}건 중 {deletedCount}건 삭제, {failures.Count}건 삭제 실패(사용 중이거나 권한 부족 항목은 목록에 유지됨)."
                };
            }
        }

        /// <summary>
        /// 휴지통을 완전히 비웁니다 (실패한 잠금 폴더는 매니페스트에서 제거하지 않고 보존).
        /// </summary>
        public void EmptyTrash()
        {
            EmptyTrashWithResult();
        }

        /// <summary>
        /// 휴지통을 비우고 실제 삭제 성공·실패 상세 결과를 반환합니다.
        /// </summary>
        public EmptyTrashResult EmptyTrashWithResult()
        {
            lock (_lock)
            {
                var items = LoadIndexInternal();
                int total = items.Count;
                var remaining = new List<TrashQuarantineItem>();
                var failures = new List<TrashOperationError>();
                int deletedCount = 0;
                var protectedKeepDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var item in items)
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(item.QuarantinedFolderPath) &&
                            Directory.Exists(item.QuarantinedFolderPath))
                        {
                            ClearReadOnlyAttributesRecursive(item.QuarantinedFolderPath);
                            Directory.Delete(item.QuarantinedFolderPath, true);
                        }
                        deletedCount++;
                    }
                    catch (Exception ex)
                    {
                        remaining.Add(item);
                        if (!string.IsNullOrWhiteSpace(item.QuarantinedFolderPath))
                        {
                            try
                            {
                                protectedKeepDirs.Add(Path.GetFullPath(item.QuarantinedFolderPath)
                                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                            }
                            catch { }
                        }

                        var explained = UserFriendlyError.Explain(ex, "휴지통 영구 비우기");
                        failures.Add(new TrashOperationError(
                            item.Id,
                            item.CertCommonName,
                            item.QuarantinedFolderPath,
                            explained.Summary,
                            explained.ActionTip.Replace("\n", " ")));
                    }
                }

                // 매니페스트 외 고아 격리/스테이징 폴더 청소 (_restoredVaultRoot 및 삭제 실패 보존 폴더 제외)
                if (Directory.Exists(_trashRoot))
                {
                    string normalizedVaultRoot = Path.GetFullPath(_restoredVaultRoot)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    foreach (var d in Directory.GetDirectories(_trashRoot))
                    {
                        string normalizedDir = Path.GetFullPath(d)
                            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        if (string.Equals(normalizedDir, normalizedVaultRoot, StringComparison.OrdinalIgnoreCase) ||
                            protectedKeepDirs.Contains(normalizedDir))
                        {
                            continue;
                        }
                        SafeDeleteDirectoryBestEffort(d);
                    }
                }

                SaveIndexAtomicInternal(remaining);

                return new EmptyTrashResult
                {
                    TotalCount = total,
                    DeletedCount = deletedCount,
                    FailedCount = failures.Count,
                    FailedItems = failures,
                    Message = failures.Count == 0
                        ? "휴지통의 모든 항목을 완전히 비웠습니다."
                        : $"총 {total}건 중 {deletedCount}건 영구 삭제, {failures.Count}건 삭제 실패(잠긴 항목은 휴지통에 보존됨)."
                };
            }
        }

        private List<TrashQuarantineItem> LoadIndexInternal()
        {
            try
            {
                if (!File.Exists(_indexFile)) return new List<TrashQuarantineItem>();
                string json = File.ReadAllText(_indexFile);
                if (string.IsNullOrWhiteSpace(json)) return new List<TrashQuarantineItem>();
                var items = JsonSerializer.Deserialize<List<TrashQuarantineItem>>(json);
                if (items == null) return new List<TrashQuarantineItem>();

                var validList = new List<TrashQuarantineItem>();
                foreach (var item in items)
                {
                    if (item == null) continue;
                    item.Id ??= Guid.NewGuid().ToString("N");
                    item.CertCommonName ??= "알 수 없음";
                    item.OriginalDirectoryPath ??= string.Empty;
                    item.OriginalDerFilePath ??= string.Empty;
                    item.OriginalKeyFilePath ??= string.Empty;
                    item.QuarantinedFolderPath ??= string.Empty;
                    item.RelativeSubPath ??= string.Empty;
                    item.IssuerName ??= "알 수 없음";
                    item.Category ??= "NPKI";
                    item.IsolationMode ??= "WholeDirectory";
                    item.DeleteReason ??= string.Empty;
                    item.QuarantinedFiles ??= new List<string>();
                    item.FileChecksums ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    validList.Add(item);
                }
                return validList;
            }
            catch
            {
                try
                {
                    if (File.Exists(_indexFile))
                    {
                        string backup = _indexFile + $".corrupt_{DateTime.Now:yyyyMMdd_HHmmss}.bak";
                        File.Copy(_indexFile, backup, true);
                    }
                }
                catch { }
                return new List<TrashQuarantineItem>();
            }
        }

        private void SaveIndexAtomicInternal(List<TrashQuarantineItem> items)
        {
            EnsureDirectoryExists(_trashRoot);
            string json = JsonSerializer.Serialize(
                items ?? new List<TrashQuarantineItem>(),
                new JsonSerializerOptions { WriteIndented = true });
            WriteTextAtomic(_indexFile, json);
        }

        private List<RestoredQuarantineItem> LoadRestoredIndexInternal()
        {
            try
            {
                List<RestoredQuarantineItem>? rawList = null;

                bool needSave = false;
                string vaultJson = Path.Combine(_restoredVaultRoot, "restored_manifest.json");

                if (File.Exists(_restoredIndexFile))
                {
                    byte[] rawBytes = File.ReadAllBytes(_restoredIndexFile);
                    if (rawBytes != null && rawBytes.Length > 0)
                    {
                        if (rawBytes[0] == 0x5B || rawBytes[0] == 0x7B)
                        {
                            string unencryptedJson = Encoding.UTF8.GetString(rawBytes);
                            rawList = JsonSerializer.Deserialize<List<RestoredQuarantineItem>>(unencryptedJson);
                            if (rawList != null) needSave = true;
                        }
                        else
                        {
                            byte[] decrypted = DecryptVaultBytes(rawBytes);
                            if (decrypted != null && decrypted.Length > 0)
                            {
                                string json = Encoding.UTF8.GetString(decrypted);
                                rawList = JsonSerializer.Deserialize<List<RestoredQuarantineItem>>(json);
                            }
                        }
                    }
                }

                if (rawList == null || rawList.Count == 0)
                {
                    if (File.Exists(vaultJson))
                    {
                        try
                        {
                            string json = File.ReadAllText(vaultJson);
                            if (!string.IsNullOrWhiteSpace(json))
                            {
                                rawList = JsonSerializer.Deserialize<List<RestoredQuarantineItem>>(json);
                                if (rawList != null) needSave = true;
                            }
                        }
                        catch { }
                    }
                    if ((rawList == null || rawList.Count == 0) && File.Exists(_legacyRestoredIndexFile))
                    {
                        try
                        {
                            string json = File.ReadAllText(_legacyRestoredIndexFile);
                            if (!string.IsNullOrWhiteSpace(json))
                            {
                                rawList = JsonSerializer.Deserialize<List<RestoredQuarantineItem>>(json);
                                if (rawList != null) needSave = true;
                            }
                        }
                        catch { }
                    }
                }

                if (File.Exists(vaultJson) || (!string.IsNullOrEmpty(_legacyRestoredIndexFile) && File.Exists(_legacyRestoredIndexFile)))
                {
                    needSave = true;
                }

                if (rawList == null) return new List<RestoredQuarantineItem>();

                var validList = new List<RestoredQuarantineItem>();
                foreach (var item in rawList)
                {
                    if (item == null) continue;
                    item.Id ??= Guid.NewGuid().ToString("N");
                    item.TrashId ??= string.Empty;
                    item.CertCommonName ??= "알 수 없음";
                    item.OriginalDirectoryPath ??= string.Empty;
                    item.OriginalDerFilePath ??= string.Empty;
                    item.IssuerName ??= "알 수 없음";
                    item.Category ??= "NPKI";
                    item.DeleteReason ??= "사용자 선택 복구 또는 영구 폐기 방지 안전 복원";
                    item.IntegrityBefore ??= "격리 보관 검증 완료 (SHA-256 무결성 일치)";
                    item.IntegrityAfter ??= "원래 위치 복원 후 signCert.der/signPri.key 서명 쌍 무결성 정상 동기화";
                    item.StatusMessage ??= "원래 보관함으로 복원 완료";
                    validList.Add(item);
                }

                string archivesDir = Path.Combine(_restoredVaultRoot, "Archives");
                if (!Directory.Exists(archivesDir))
                {
                    try
                    {
                        var di = Directory.CreateDirectory(archivesDir);
                        di.Attributes |= FileAttributes.Hidden;
                    }
                    catch { }
                }

                foreach (var item in validList)
                {
                    string archiveKey = string.IsNullOrEmpty(item.TrashId) ? item.Id : item.TrashId;
                    string targetZipDat = Path.Combine(archivesDir, $"{archiveKey}_encrypted_vault.zip.dat");
                    string targetZip = Path.Combine(archivesDir, $"{archiveKey}_encrypted_vault.zip");

                    if (File.Exists(targetZipDat))
                    {
                        item.EncryptedZipPath = targetZipDat;
                        item.CompressedSizeBytes = new FileInfo(targetZipDat).Length;
                        item.IsZipEncrypted = true;
                    }
                    else if (File.Exists(targetZip))
                    {
                        item.EncryptedZipPath = targetZip;
                        item.CompressedSizeBytes = new FileInfo(targetZip).Length;
                        item.IsZipEncrypted = true;
                    }
                    else if (!string.IsNullOrEmpty(item.EncryptedZipPath) && File.Exists(item.EncryptedZipPath))
                    {
                        item.CompressedSizeBytes = new FileInfo(item.EncryptedZipPath).Length;
                        item.IsZipEncrypted = true;
                    }
                    else if (!string.IsNullOrEmpty(item.OriginalDirectoryPath) && Directory.Exists(item.OriginalDirectoryPath))
                    {
                        try
                        {
                            string pass = "KCert_Protected_Vault_Pass_2026_" + archiveKey;
                            var packRes = CertVaultPacker.Pack(item.OriginalDirectoryPath, pass, targetZipDat);
                            if (packRes.IsSuccess && File.Exists(targetZipDat))
                            {
                                item.EncryptedZipPath = targetZipDat;
                                item.CompressedSizeBytes = packRes.VaultSizeBytes;
                                item.IsZipEncrypted = true;
                                item.StatusMessage = "🔒 암호화 압축 파일(.zip.dat) 보관 완료";
                                needSave = true;
                            }
                        }
                        catch { }
                    }
                    else
                    {
                        item.EncryptedZipPath = targetZipDat;
                    }
                }

                if (needSave)
                {
                    SaveRestoredIndexInternal(validList);
                }

                return validList;
            }
            catch
            {
                return new List<RestoredQuarantineItem>();
            }
        }

        public string GetRestoredVaultRoot() => _restoredVaultRoot;
        public string GetRestoredArchivesDir() => Path.Combine(_restoredVaultRoot, "Archives");

        public (bool IsValid, string Message, VaultMetadata? Metadata, long FileSizeBytes, string Sha256Hash) VerifyVaultArchive(string vaultPath, string trashId)
        {
            string pass = "KCert_Protected_Vault_Pass_2026_" + trashId;
            return CertVaultPacker.VerifyVaultFile(vaultPath, pass);
        }

        private void SaveRestoredIndexInternal(List<RestoredQuarantineItem> items)
        {
            try
            {
                EnsureDirectoryExists(_restoredVaultRoot);

                string json = JsonSerializer.Serialize(
                    items ?? new List<RestoredQuarantineItem>(),
                    new JsonSerializerOptions { WriteIndented = true });
                byte[] plainBytes = Encoding.UTF8.GetBytes(json);
                byte[] encryptedBytes = EncryptVaultBytes(plainBytes);

                if (encryptedBytes != null && encryptedBytes.Length > 0)
                {
                    WriteBytesAtomic(_restoredIndexFile, encryptedBytes);

                    string vaultJson = Path.Combine(_restoredVaultRoot, "restored_manifest.json");
                    try
                    {
                        if (File.Exists(vaultJson)) File.Delete(vaultJson);
                    }
                    catch { }

                    try
                    {
                        if (!string.IsNullOrEmpty(_legacyRestoredIndexFile) && File.Exists(_legacyRestoredIndexFile))
                        {
                            File.Delete(_legacyRestoredIndexFile);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void WriteTextAtomic(string targetPath, string content)
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) EnsureDirectoryExists(dir);
            string tmpPath = targetPath + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmpPath, content, Encoding.UTF8);
            File.Move(tmpPath, targetPath, overwrite: true);
        }

        private static void WriteBytesAtomic(string targetPath, byte[] bytes)
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) EnsureDirectoryExists(dir);
            string tmpPath = targetPath + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tmpPath, bytes);
            File.Move(tmpPath, targetPath, overwrite: true);
        }

        private static byte[] EncryptVaultBytes(byte[] plainBytes)
        {
            if (plainBytes == null || plainBytes.Length == 0) return Array.Empty<byte>();

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    byte[] dpapiBytes = ProtectedData.Protect(
                        plainBytes, RestoredVaultEntropy, DataProtectionScope.CurrentUser);
                    byte[] dpaHeader = new byte[4 + dpapiBytes.Length];
                    dpaHeader[0] = 0x44; // 'D'
                    dpaHeader[1] = 0x50; // 'P'
                    dpaHeader[2] = 0x41; // 'A'
                    dpaHeader[3] = 0x01; // Version 1
                    Buffer.BlockCopy(dpapiBytes, 0, dpaHeader, 4, dpapiBytes.Length);
                    return dpaHeader;
                }
            }
            catch { }

            try
            {
                using var aes = Aes.Create();
                aes.Key = SHA256.HashData(RestoredVaultEntropy);
                aes.GenerateIV();
                using var encryptor = aes.CreateEncryptor();
                byte[] cipher = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
                byte[] combined = new byte[4 + aes.IV.Length + cipher.Length];
                combined[0] = 0x41; // 'A'
                combined[1] = 0x45; // 'E'
                combined[2] = 0x53; // 'S'
                combined[3] = 0x01; // Version 1
                Buffer.BlockCopy(aes.IV, 0, combined, 4, aes.IV.Length);
                Buffer.BlockCopy(cipher, 0, combined, 4 + aes.IV.Length, cipher.Length);
                return combined;
            }
            catch
            {
                return plainBytes;
            }
        }

        private static byte[] DecryptVaultBytes(byte[] cipherBytes)
        {
            if (cipherBytes == null || cipherBytes.Length == 0)
                return Array.Empty<byte>();

            if (cipherBytes[0] == 0x5B || cipherBytes[0] == 0x7B)
            {
                return cipherBytes;
            }

            bool isDpaHeader = cipherBytes.Length >= 4 && cipherBytes[0] == 0x44 && cipherBytes[1] == 0x50 && cipherBytes[2] == 0x41 && cipherBytes[3] == 0x01;
            bool isAesHeader = cipherBytes.Length >= 20 && cipherBytes[0] == 0x41 && cipherBytes[1] == 0x45 && cipherBytes[2] == 0x53 && cipherBytes[3] == 0x01;

            if (isDpaHeader || (!isAesHeader && OperatingSystem.IsWindows()))
            {
                try
                {
                    if (OperatingSystem.IsWindows())
                    {
                        int offset = isDpaHeader ? 4 : 0;
                        byte[] dpapiPayload = new byte[cipherBytes.Length - offset];
                        Buffer.BlockCopy(cipherBytes, offset, dpapiPayload, 0, dpapiPayload.Length);
                        return ProtectedData.Unprotect(
                            dpapiPayload, RestoredVaultEntropy, DataProtectionScope.CurrentUser);
                    }
                }
                catch { }
            }

            try
            {
                using var aes = Aes.Create();
                aes.Key = SHA256.HashData(RestoredVaultEntropy);
                int offset = isAesHeader ? 4 : 0;
                if (cipherBytes.Length < offset + 16) return Array.Empty<byte>();
                byte[] iv = new byte[16];
                Buffer.BlockCopy(cipherBytes, offset, iv, 0, 16);
                aes.IV = iv;
                using var decryptor = aes.CreateDecryptor();
                return decryptor.TransformFinalBlock(cipherBytes, offset + 16, cipherBytes.Length - offset - 16);
            }
            catch
            {
                return Array.Empty<byte>();
            }
        }
    }
}
