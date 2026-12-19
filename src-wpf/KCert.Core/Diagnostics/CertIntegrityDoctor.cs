using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using KCert.Core.Parser;

namespace KCert.Core.Diagnostics
{
    [Flags]
    public enum CertAnomalyFlags
    {
        None = 0,
        NestedFolderError = 1 << 0,       // GPKI\GPKI, NPKI\NPKI 등 복사 실수 중첩 폴더
        MissingPrivateKey = 1 << 1,       // 공개키(signCert.der)만 있고 개인키(signPri.key) 누락
        MissingKmPairForGpki = 1 << 2,    // 행정/교육 인증서인데 암호화키(kmCert/kmPri) 누락
        OrphanedKeyWithoutDer = 1 << 3,   // 개인키만 있고 인증서가 없음
        CorruptedAsn1Header = 1 << 4,     // ASN.1 매직 바이트(0x30) 깨짐
        ZeroByteFile = 1 << 5,            // 0바이트 빈 파일
        ExpiredCertificate = 1 << 6,      // 유효기간 만료
        NonStandardRootPath = 1 << 7,     // 현대 뱅킹/정부 모듈이 미인식하는 비표준 위치
        FileNameCaseMismatch = 1 << 8,    // 대소문자 변형 파일명
        PathMismatch = 1 << 9             // 인증서 체계(GPKI/EPKI/NPKI) 또는 계층(class1/class2) 불일치
    }

    [Flags]
    public enum RepairAmbiguityFlags
    {
        None = 0,
        AmbiguousSystemType = 1 << 0,     // OID·발급자 기반 체계(NPKI/GPKI/EPKI) 판별 불명확
        AmbiguousTier = 1 << 1,           // GPKI/EPKI 기관(class1) vs 개인(class2) 등급 불명확
        MissingOrAmbiguousKey = 1 << 2,   // 개인키 누락 또는 공유폴더 내 키 매칭 불명확
        SharedFolderSiblings = 1 << 3     // 원본 폴더에 타 서명 인증서가 공존 (파일단위 격리 필요)
    }

    public enum RepairConfidenceLevel
    {
        High = 0,
        NeedsConfirmation = 1
    }

    public enum ExistingCertConflictDecision
    {
        Cancel = 0,
        KeepExistingAndTrashSource = 1,
        BackupExistingAndOverwrite = 2
    }

    public record DestinationCertSnapshot
    {
        public string TargetDirectory { get; init; } = string.Empty;
        public string PrimaryDerPath { get; init; } = string.Empty;
        public string CommonName { get; init; } = string.Empty;
        public string IssuerName { get; init; } = string.Empty;
        public DateTime? ValidTo { get; init; }
        public bool HasPrivateKey { get; init; }
        public bool HasKmPair { get; init; }
        public string DerSha256 { get; init; } = string.Empty;
    }

    public record RepairConflictSummary
    {
        public bool HasConflict { get; init; }
        public bool HasIdenticalFiles { get; init; }
        public int ConflictingFileCount { get; init; }
        public int IdenticalFileCount { get; init; }
        public List<string> ConflictingFileNames { get; init; } = new();
        public List<string> IdenticalFileNames { get; init; } = new();
        public string SummaryText { get; init; } = string.Empty;
        public DestinationCertSnapshot? TargetSnapshot { get; init; }
    }

    public record RepairOptions
    {
        public CertSystemType? OverrideSystemType { get; init; }
        public bool? OverrideIsClass1 { get; init; }
        public bool AllowMissingPrivateKey { get; init; }
        public string? ConflictBackupRoot { get; init; }
        public bool ForceOverwriteIdentical { get; init; }
    }

    /// <summary>
    /// 인증서 종합 정밀 진단 결과 리포트
    /// </summary>
    public record CertDiagnosisReport
    {
        public string InspectedPath { get; init; } = string.Empty;
        public bool IsHealthy => Anomalies == CertAnomalyFlags.None;
        public CertAnomalyFlags Anomalies { get; init; } = CertAnomalyFlags.None;
        public RepairAmbiguityFlags AmbiguityFlags { get; init; } = RepairAmbiguityFlags.None;
        public RepairConfidenceLevel ConfidenceLevel { get; init; } = RepairConfidenceLevel.High;
        public bool NeedsUserConfirmation => ConfidenceLevel == RepairConfidenceLevel.NeedsConfirmation;
        public CertSystemType SystemType { get; init; } = CertSystemType.Unknown;
        public string CommonName { get; init; } = string.Empty;
        public string IssuerName { get; init; } = string.Empty;
        public DateTime? ValidTo { get; init; }
        public int DaysRemaining { get; init; }
        public bool HasPrivateKey { get; init; }
        public bool HasMultipleSiblingsInFolder { get; init; }
        public bool IsInstitutionalCert { get; init; }
        public bool IsExplicitPersonalCert { get; init; }
        public bool IsSystemCa { get; init; }
        public List<string> FoundFiles { get; init; } = new();
        public List<string> PlannedRepairFileNames { get; init; } = new();
        public List<string> DetailedIssues { get; init; } = new();
        public List<string> AmbiguityReasons { get; init; } = new();
        public List<string> DetectedPolicyOids { get; init; } = new();
        public string OidDetectionStage { get; init; } = "Unverified";
        public string OidVerificationLog { get; init; } = string.Empty;
        public string TraceId { get; init; } = string.Empty;
        public string RecommendedAction { get; init; } = string.Empty;
        public string CanonicalSubPath { get; init; } = string.Empty;
    }

    /// <summary>
    /// 인증서 수리 및 표준화 결과
    /// </summary>
    public record CertRepairResult
    {
        public string TraceId { get; init; } = string.Empty;
        public bool IsSuccess { get; init; }
        public bool RolledBack { get; init; }
        public bool Sha256Verified { get; init; }
        public string SourcePath { get; init; } = string.Empty;
        public string RepairedPath { get; init; } = string.Empty;
        public int RepairedFileCount { get; init; }
        public int IdenticalSkippedCount { get; init; }
        public int ArchivedConflictCount { get; init; }
        public string ConflictBackupDirectory { get; init; } = string.Empty;
        public List<string> CopiedFileNames { get; init; } = new();
        public string OidVerificationLog { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public string ActionTip { get; init; } = string.Empty;
    }

    /// <summary>
    /// 대한민국 인증서(NPKI, GPKI, EPKI)의 중첩 폴더 오류, 키 쌍 무결성, 비표준 계층 구조를 정밀 진단하고
    /// 충돌 백업·SHA-256 검증·롤백 지원 트랜잭션으로 표준 디렉터리 체계로 자동 치료·수리(Auto-Repair)하는 순수 창작 C# 진단 닥터 엔진
    /// </summary>
    public static class CertIntegrityDoctor
    {
        /// <summary>
        /// 지정된 인증서 폴더의 무결성 및 구조적 이상을 정밀 진단합니다.
        /// </summary>
        public static CertDiagnosisReport Diagnose(string folderPath, string? specificDerPath = null)
        {
            string traceId = $"tr-{Guid.NewGuid().ToString("N").Substring(0, 8)}";
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                return new CertDiagnosisReport
                {
                    TraceId = traceId,
                    InspectedPath = folderPath ?? string.Empty,
                    Anomalies = CertAnomalyFlags.ZeroByteFile,
                    DetailedIssues = new() { "진단 대상 디렉터리가 존재하지 않습니다." },
                    RecommendedAction = "유효한 인증서 폴더 경로를 지정해 주세요."
                };
            }

            var issues = new List<string>();
            CertAnomalyFlags flags = CertAnomalyFlags.None;
            var foundFiles = new List<string>();

            try
            {
                var files = Directory.GetFiles(folderPath);
                foundFiles.AddRange(files.Select(Path.GetFileName).Where(f => !string.IsNullOrEmpty(f))!);

                // 1. 중첩 폴더 및 백업/임시 폴더 검사 (GPKI\GPKI, NPKI\NPKI, EPKI\EPKI, Backup, Temp 등)
                if (Regex.IsMatch(folderPath, @"[\\/](?:GPKI[\\/]GPKI|NPKI[\\/]NPKI|EPKI[\\/]EPKI|GPKI[\\/]BACKUP|NPKI[\\/]BACKUP|EPKI[\\/]BACKUP|BACKUP[\\/]NPKI|인증서[\\/]NPKI|백업|TEMP)(?:$|[\\/])", RegexOptions.IgnoreCase))
                {
                    flags |= CertAnomalyFlags.NestedFolderError;
                    issues.Add("폴더 복사 실수 또는 백업/임시 경로 저장으로 인증서 계층 구조가 표준과 달라 정부/은행 서명 모듈에서 인식되지 않습니다.");
                }

                // 2. 파일 목록 검사 (GPKI/EPKI/NPKI 표준 및 확장 파일명 포함, 특정 DER 지정 시 해당 파일 우선)
                string? explicitDer = (!string.IsNullOrWhiteSpace(specificDerPath) && File.Exists(specificDerPath))
                    ? specificDerPath
                    : null;

                var derFile = FindPrimaryDerFile(files, explicitDer);

                int siblingSignCount = files.Count(f =>
                {
                    var fn = Path.GetFileName(f).ToLowerInvariant();
                    return (fn.EndsWith(".der") || fn.EndsWith(".cer")) &&
                           !fn.StartsWith("km") && !fn.StartsWith("env") &&
                           !fn.Contains("_km.") && !fn.Contains("_env.") &&
                           !fn.Contains("kmcert") && !fn.Contains("envcert") &&
                           !fn.StartsWith("root") && !fn.StartsWith("crl") &&
                           !Regex.IsMatch(fn, @"^ca(?:\d|[._-]|cert|$)");
                });

                string? keyFile = null;
                if (derFile != null)
                {
                    var matchedKey = Discovery.CertLocationScanner.FindMatchingPrivateKey(derFile);
                    if (!string.IsNullOrEmpty(matchedKey) && File.Exists(matchedKey))
                    {
                        keyFile = matchedKey;
                    }
                }

                if (keyFile == null && (explicitDer == null || siblingSignCount <= 1))
                {
                    keyFile =
                        files.FirstOrDefault(f =>
                        {
                            var fn = Path.GetFileName(f);
                            return fn.Equals("signPri.key", StringComparison.OrdinalIgnoreCase) ||
                                   fn.Equals("sigPri.key", StringComparison.OrdinalIgnoreCase) ||
                                   fn.Equals("user.key", StringComparison.OrdinalIgnoreCase) ||
                                   fn.EndsWith("_sig.key", StringComparison.OrdinalIgnoreCase);
                        }) ??
                        files.FirstOrDefault(f =>
                        {
                            var fn = Path.GetFileName(f);
                            return fn.EndsWith(".key", StringComparison.OrdinalIgnoreCase) &&
                                   !fn.StartsWith("km", StringComparison.OrdinalIgnoreCase) &&
                                   !fn.StartsWith("env", StringComparison.OrdinalIgnoreCase) &&
                                   !fn.Contains("_km.", StringComparison.OrdinalIgnoreCase) &&
                                   !fn.EndsWith("_env.key", StringComparison.OrdinalIgnoreCase);
                        });
                }

                string? derStem = derFile != null ? Path.GetFileNameWithoutExtension(derFile) : null;
                string? basePrefix = null;
                if (!string.IsNullOrEmpty(derStem))
                {
                    if (derStem.EndsWith("_sig", StringComparison.OrdinalIgnoreCase))
                        basePrefix = derStem.Substring(0, derStem.Length - 4);
                    else if (derStem.EndsWith("_sign", StringComparison.OrdinalIgnoreCase))
                        basePrefix = derStem.Substring(0, derStem.Length - 5);
                }

                var kmDerFile =
                    (!string.IsNullOrEmpty(basePrefix)
                        ? files.FirstOrDefault(f =>
                        {
                            var fn = Path.GetFileName(f);
                            return fn.Equals($"{basePrefix}_env.cer", StringComparison.OrdinalIgnoreCase) ||
                                   fn.Equals($"{basePrefix}_env.der", StringComparison.OrdinalIgnoreCase) ||
                                   fn.Equals($"{basePrefix}_km.cer", StringComparison.OrdinalIgnoreCase) ||
                                   fn.Equals($"{basePrefix}_km.der", StringComparison.OrdinalIgnoreCase);
                        })
                        : null) ??
                    files.FirstOrDefault(f =>
                    {
                        var fn = Path.GetFileName(f);
                        return fn.Equals("kmCert.der", StringComparison.OrdinalIgnoreCase) ||
                               fn.Equals("kmCert.cer", StringComparison.OrdinalIgnoreCase) ||
                               (siblingSignCount <= 1 && (fn.EndsWith("_env.cer", StringComparison.OrdinalIgnoreCase) || fn.EndsWith("_km.cer", StringComparison.OrdinalIgnoreCase)));
                    });

                var kmKeyFile =
                    (!string.IsNullOrEmpty(basePrefix)
                        ? files.FirstOrDefault(f =>
                        {
                            var fn = Path.GetFileName(f);
                            return fn.Equals($"{basePrefix}_env.key", StringComparison.OrdinalIgnoreCase) ||
                                   fn.Equals($"{basePrefix}_km.key", StringComparison.OrdinalIgnoreCase);
                        })
                        : null) ??
                    files.FirstOrDefault(f =>
                    {
                        var fn = Path.GetFileName(f);
                        return fn.Equals("kmPri.key", StringComparison.OrdinalIgnoreCase) ||
                               fn.Equals("envPri.key", StringComparison.OrdinalIgnoreCase) ||
                               (siblingSignCount <= 1 && (fn.EndsWith("_env.key", StringComparison.OrdinalIgnoreCase) || fn.EndsWith("_km.key", StringComparison.OrdinalIgnoreCase)));
                    });

                if (derFile == null)
                {
                    if (keyFile != null)
                    {
                        flags |= CertAnomalyFlags.OrphanedKeyWithoutDer;
                        issues.Add($"개인키({Path.GetFileName(keyFile)})만 존재하고 공개키 인증서(signCert.der/.cer)가 누락되었습니다.");
                    }
                    else
                    {
                        flags |= CertAnomalyFlags.ZeroByteFile;
                        issues.Add("인증서 공개키(signCert.der) 및 개인키(signPri.key) 파일이 모두 없습니다.");
                    }
                }
                else
                {
                    // DER 파일 크기 및 ASN.1 검증
                    var fi = new FileInfo(derFile);
                    var derName = Path.GetFileName(derFile);
                    if (fi.Length == 0)
                    {
                        flags |= CertAnomalyFlags.ZeroByteFile;
                        issues.Add($"인증서 파일({derName}) 크기가 0바이트로 손상되었습니다.");
                    }
                    else if (fi.Length > 512 * 1024)
                    {
                        flags |= CertAnomalyFlags.CorruptedAsn1Header;
                        issues.Add($"인증서 파일({derName}) 크기가 비정상적으로 큽니다 ({fi.Length:N0} bytes).");
                    }
                    else
                    {
                        var bytes = File.ReadAllBytes(derFile);
                        if (bytes.Length < 32 || bytes[0] != 0x30)
                        {
                            flags |= CertAnomalyFlags.CorruptedAsn1Header;
                            issues.Add($"{derName} 파일의 ASN.1 SEQUENCE 헤더(0x30)가 깨져 유효한 인증서가 아닙니다.");
                        }
                    }

                    if (keyFile == null)
                    {
                        flags |= CertAnomalyFlags.MissingPrivateKey;
                        issues.Add("전자서명에 필수적인 개인키(signPri.key) 파일이 누락되어 실제 인증서 서명이 불가능합니다.");
                    }
                    else
                    {
                        var keyAnalysis = KCertKeyAnalyzer.AnalyzeKeyFile(keyFile);
                        if (!keyAnalysis.IsValidAsn1)
                        {
                            flags |= CertAnomalyFlags.CorruptedAsn1Header;
                            issues.Add($"{Path.GetFileName(keyFile)} 손상: {keyAnalysis.Description}");
                        }
                    }
                }

                // 3. 메타데이터 파싱
                KCertMetadata? meta = null;
                if (derFile != null && File.Exists(derFile))
                {
                    meta = KCertParser.Parse(derFile);
                }

                CertSystemType sysType = meta?.Policy.SystemType ?? CertSystemType.Unknown;

                bool isClass1 = (meta?.IsClass1 ?? false) ||
                                Regex.IsMatch(folderPath, @"(?:^|[\\/])class1(?:$|[\\/])", RegexOptions.IgnoreCase);
                bool isClass1OrInstitutional = isClass1 || (meta?.IsInstitutional ?? false);
                bool hasPartialKmPair = (kmDerFile != null) ^ (kmKeyFile != null);

                // GPKI/EPKI 암호화키 쌍 누락 검사 (class1/기관/서버 인증서는 kmCert 없이 _sig 단독 발급이 정상인 경우가 많으므로 부분 누락만 경고)
                if ((sysType == CertSystemType.GPKI || sysType == CertSystemType.EPKI) &&
                    ((!isClass1OrInstitutional && (kmDerFile == null || kmKeyFile == null)) || (isClass1OrInstitutional && hasPartialKmPair)))
                {
                    flags |= CertAnomalyFlags.MissingKmPairForGpki;
                    issues.Add("행정/교육 인증서(GPKI/EPKI)의 전자문서 암호화용 보조키 세트(kmCert.der/kmPri.key)가 누락되었습니다.");
                }

                if (meta != null && meta.Status == CertValidityStatus.Expired)
                {
                    flags |= CertAnomalyFlags.ExpiredCertificate;
                    issues.Add($"인증서 유효기간({meta.ValidTo:yyyy-MM-dd})이 만료되어 재발급 또는 갱신이 필요합니다.");
                }

                // 4. 인증서 성격(체계·기관/개인 계층) 기반 표준 경로 검사
                var pathValidation = Discovery.CertLocationScanner.ValidateCertificatePath(
                    folderPath,
                    sysType,
                    meta?.IsInstitutional ?? isClass1,
                    meta?.IsExplicitPersonal ?? false,
                    meta?.IsSystemCa ?? false,
                    Discovery.CertLocationScanner.IsRemovableDrive(folderPath));

                if (!pathValidation.IsValid)
                {
                    flags |= CertAnomalyFlags.NonStandardRootPath;
                    if (pathValidation.IssueKind == Discovery.CertLocationScanner.CertPathIssueKind.SystemFolderMismatch ||
                        pathValidation.IssueKind == Discovery.CertLocationScanner.CertPathIssueKind.TierMismatch)
                    {
                        flags |= CertAnomalyFlags.PathMismatch;
                    }
                    if (!issues.Contains(pathValidation.Reason))
                    {
                        issues.Add(pathValidation.Reason);
                    }
                }

                // 5. 표준 정규화 서브경로(CanonicalSubPath) 도출 및 모호성 판별
                string canonicalSubPath = GenerateCanonicalSubPath(meta, folderPath, sysType, siblingSignCount > 1, null);

                var ambiguityFlags = RepairAmbiguityFlags.None;
                var ambiguityReasons = new List<string>();

                if (sysType == CertSystemType.Unknown)
                {
                    ambiguityFlags |= RepairAmbiguityFlags.AmbiguousSystemType;
                    ambiguityReasons.Add("인증서 정책 OID·발급기관에서 체계(NPKI/GPKI/EPKI)를 자동 확정할 수 없습니다. 이동 전 대상 체계를 직접 선택해 주세요.");
                }

                if (IsTierAmbiguousForSystem(
                        sysType,
                        folderPath,
                        meta?.IsSystemCa ?? false,
                        meta?.IsInstitutional ?? false,
                        meta?.IsExplicitPersonal ?? false))
                {
                    ambiguityFlags |= RepairAmbiguityFlags.AmbiguousTier;
                    ambiguityReasons.Add($"{sysType} 인증서가 기관용(class1)인지 공무원·교원 개인용(class2)인지 명확하지 않습니다. 등급을 확인한 뒤 이동해 주세요.");
                }

                if (keyFile == null)
                {
                    ambiguityFlags |= RepairAmbiguityFlags.MissingOrAmbiguousKey;
                    ambiguityReasons.Add(siblingSignCount > 1
                        ? "공유 폴더에 여러 인증서가 섞여 있어 매칭되는 개인키(.key)를 자동 확정하지 못했습니다."
                        : "개인키(signPri.key)가 누락되어 공개키 파일만 존재합니다.");
                }

                if (siblingSignCount > 1)
                {
                    ambiguityFlags |= RepairAmbiguityFlags.SharedFolderSiblings;
                }

                var confidenceLevel = (ambiguityFlags & (RepairAmbiguityFlags.AmbiguousSystemType |
                                                         RepairAmbiguityFlags.AmbiguousTier |
                                                         RepairAmbiguityFlags.MissingOrAmbiguousKey)) != 0
                    ? RepairConfidenceLevel.NeedsConfirmation
                    : RepairConfidenceLevel.High;

                var plannedFiles = ResolveRepairFileSet(folderPath, specificDerPath, siblingSignCount > 1)
                    .Select(NormalizeTargetFileName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                string recAction = "인증서 상태가 양호하며 정상 사용 가능합니다.";
                if (flags != CertAnomalyFlags.None)
                {
                    if (confidenceLevel == RepairConfidenceLevel.NeedsConfirmation)
                    {
                        recAction = "⚠️ 자동 이동 전 체계·등급 또는 개인키 매칭 상태를 확인한 뒤 진행해 주세요.";
                    }
                    else if (flags.HasFlag(CertAnomalyFlags.PathMismatch) ||
                             flags.HasFlag(CertAnomalyFlags.NestedFolderError) ||
                             flags.HasFlag(CertAnomalyFlags.NonStandardRootPath))
                    {
                        recAction = $"💡 [표준 폴더로 이동(복구)]으로 [{canonicalSubPath}] 위치에 재배치하거나, 중복·불필요한 인증서라면 [휴지통 삭제]를 권장합니다.";
                    }
                    else if (flags.HasFlag(CertAnomalyFlags.MissingPrivateKey))
                    {
                        recAction = "⚠️ 개인키(signPri.key)가 없으므로 발급기관(은행/정부)에서 인증서를 재발급하거나 USB 원본에서 다시 복사해야 합니다.";
                    }
                    else if (flags.HasFlag(CertAnomalyFlags.ExpiredCertificate))
                    {
                        recAction = "🔄 유효기간이 만료되었으므로 인증서 서비스 센터에서 갱신 또는 재발급을 진행해 주세요.";
                    }
                    else
                    {
                        recAction = "⚠️ 인증서 구성 파일 손상이 감지되었습니다. 원본 백업본에서 복구를 권장합니다.";
                    }
                }

                string tierBasis = (meta?.IsSystemCa == true)
                    ? "SystemCA"
                    : (meta?.IsInstitutional == true)
                        ? "class1(기관·특수목적)"
                        : (meta?.IsExplicitPersonal == true)
                            ? "class2(개인명시)"
                            : isClass1
                                ? "class1(경로)"
                                : (sysType == CertSystemType.GPKI || sysType == CertSystemType.EPKI ? "미확정(등급확인필요)" : "class2(기본)");
                string oidStage = meta?.Policy.DetectionStage ?? "Unverified";
                string policySummary = KoreanCertPolicyOids.FormatOidVerificationSummary(meta?.Policy);
                string oidVerificationLog = $"{policySummary} | 등급판정={tierBasis} | 표준대상={canonicalSubPath}";
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor][{traceId}] {Path.GetFileName(folderPath)}: 이상플래그=[{flags}] | 모호성=[{ambiguityFlags}] | {oidVerificationLog}");

                return new CertDiagnosisReport
                {
                    TraceId = traceId,
                    InspectedPath = folderPath,
                    Anomalies = flags,
                    AmbiguityFlags = ambiguityFlags,
                    ConfidenceLevel = confidenceLevel,
                    SystemType = sysType,
                    CommonName = meta?.CommonName ?? Path.GetFileName(folderPath),
                    IssuerName = meta?.Issuer ?? string.Empty,
                    ValidTo = meta?.ValidTo,
                    DaysRemaining = meta?.DaysRemaining ?? 0,
                    HasPrivateKey = keyFile != null,
                    HasMultipleSiblingsInFolder = siblingSignCount > 1,
                    IsInstitutionalCert = meta?.IsInstitutional ?? isClass1,
                    IsExplicitPersonalCert = meta?.IsExplicitPersonal ?? false,
                    IsSystemCa = meta?.IsSystemCa ?? false,
                    FoundFiles = foundFiles,
                    PlannedRepairFileNames = plannedFiles,
                    DetailedIssues = issues,
                    AmbiguityReasons = ambiguityReasons,
                    DetectedPolicyOids = meta?.Policy.ExtractedOids != null
                        ? new List<string>(meta.Policy.ExtractedOids)
                        : new List<string>(),
                    OidDetectionStage = oidStage,
                    OidVerificationLog = oidVerificationLog,
                    RecommendedAction = recAction,
                    CanonicalSubPath = canonicalSubPath
                };
            }
            catch (Exception ex)
            {
                return new CertDiagnosisReport
                {
                    InspectedPath = folderPath,
                    Anomalies = CertAnomalyFlags.CorruptedAsn1Header,
                    ConfidenceLevel = RepairConfidenceLevel.NeedsConfirmation,
                    DetailedIssues = new() { $"진단 중 시스템 예외: {ex.Message}" },
                    AmbiguityReasons = new() { $"진단 중 시스템 예외가 발생했습니다: {ex.Message}" },
                    RecommendedAction = "인증서 폴더 접근 권한을 확인해 주세요."
                };
            }
        }

        /// <summary>
        /// 인증서 체계와 드라이브 성격에 따른 일관된 표준 루트 디렉터리를 반환합니다.
        /// (GPKI PC = C:\, EPKI/NPKI PC = AppData\LocalLow, USB·보조 드라이브 = 해당 드라이브 루트)
        /// </summary>
        public static string ResolveCanonicalDestinationRoot(
            CertSystemType systemType,
            string? sourcePath,
            string? driveLetter,
            bool isRemovableMedia)
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            string sysDriveTrimmed = sysRoot.TrimEnd('\\', '/').ToUpperInvariant();
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string localLow = Path.Combine(userProfile, "AppData", "LocalLow");

            string certDrive = (!string.IsNullOrWhiteSpace(driveLetter) ? driveLetter : Path.GetPathRoot(sourcePath ?? string.Empty)) ?? string.Empty;
            certDrive = certDrive.TrimEnd('\\', '/').ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(certDrive) && !certDrive.EndsWith(":")) certDrive += ":";

            bool isNonSystemDrive = !string.IsNullOrWhiteSpace(certDrive) &&
                                    !string.Equals(certDrive, sysDriveTrimmed, StringComparison.OrdinalIgnoreCase);

            if ((isRemovableMedia || isNonSystemDrive) && !string.IsNullOrWhiteSpace(certDrive))
            {
                return certDrive + "\\";
            }

            return systemType == CertSystemType.GPKI ? sysRoot : localLow;
        }

        /// <summary>
        /// 대상 체계(특히 Unknown ➔ GPKI/EPKI 오버라이드 포함)에서 기관/개인 등급(class1/class2)이 모호한지 판별합니다.
        /// </summary>
        public static bool IsTierAmbiguousForSystem(
            CertSystemType systemType,
            string folderPath,
            bool isSystemCa,
            bool isInstitutional,
            bool isExplicitPersonal)
        {
            return (systemType == CertSystemType.GPKI || systemType == CertSystemType.EPKI) &&
                   !isSystemCa &&
                   !isInstitutional &&
                   !isExplicitPersonal &&
                   !Regex.IsMatch(folderPath ?? string.Empty, @"(?:^|[\\/])class[12](?:$|[\\/])", RegexOptions.IgnoreCase);
        }

        private static string? FindPrimaryDerFile(string[] files, string? specificDerPath)
        {
            if (!string.IsNullOrWhiteSpace(specificDerPath) && File.Exists(specificDerPath))
            {
                return specificDerPath;
            }

            return files.FirstOrDefault(f =>
            {
                var fn = Path.GetFileName(f);
                return fn.Equals("signCert.der", StringComparison.OrdinalIgnoreCase) ||
                       fn.Equals("sigCert.der", StringComparison.OrdinalIgnoreCase) ||
                       fn.Equals("signCert.cer", StringComparison.OrdinalIgnoreCase) ||
                       fn.Equals("sigCert.cer", StringComparison.OrdinalIgnoreCase) ||
                       fn.Equals("user.der", StringComparison.OrdinalIgnoreCase) ||
                       fn.EndsWith("_sig.cer", StringComparison.OrdinalIgnoreCase) ||
                       fn.EndsWith("_sig.der", StringComparison.OrdinalIgnoreCase);
            }) ??
            files.FirstOrDefault(f =>
            {
                var fn = Path.GetFileName(f);
                return (fn.EndsWith(".der", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".cer", StringComparison.OrdinalIgnoreCase)) &&
                       !fn.StartsWith("km", StringComparison.OrdinalIgnoreCase) &&
                       !fn.EndsWith("_env.cer", StringComparison.OrdinalIgnoreCase) &&
                       !fn.EndsWith("_env.der", StringComparison.OrdinalIgnoreCase);
            });
        }

        /// <summary>
        /// 사용자 체계/등급 오버라이드를 반영한 표준 서브경로를 미리 계산합니다.
        /// </summary>
        public static string PreviewCanonicalSubPath(
            string folderPath,
            string? specificDerPath,
            CertSystemType? overrideSystemType,
            bool? overrideIsClass1)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                return string.Empty;
            }

            var files = Directory.GetFiles(folderPath);
            string? derFile = FindPrimaryDerFile(files, specificDerPath);

            KCertMetadata? meta = (derFile != null && File.Exists(derFile)) ? KCertParser.Parse(derFile) : null;
            int siblingCount = CountSiblingSigningCerts(files);
            var effectiveSystem = overrideSystemType ?? meta?.Policy.SystemType ?? CertSystemType.Unknown;
            return GenerateCanonicalSubPath(meta, folderPath, effectiveSystem, siblingCount > 1, overrideIsClass1);
        }

        /// <summary>
        /// 대상 표준 경로에 동일 파일명이 이미 존재하는지 SHA-256 해시 단위로 사전 검사합니다.
        /// </summary>
        public static RepairConflictSummary InspectDestinationConflicts(
            string sourceFolder,
            string targetDir,
            string? specificDerPath = null)
        {
            if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder) ||
                string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
            {
                return new RepairConflictSummary();
            }

            try
            {
                string normSrc = Path.GetFullPath(sourceFolder).TrimEnd('\\', '/');
                string normDst = Path.GetFullPath(targetDir).TrimEnd('\\', '/');
                if (string.Equals(normSrc, normDst, StringComparison.OrdinalIgnoreCase))
                {
                    return new RepairConflictSummary();
                }

                var allFiles = Directory.GetFiles(sourceFolder);
                var filesToCopy = ResolveRepairFileSet(sourceFolder, specificDerPath, CountSiblingSigningCerts(allFiles) > 1);

                int identicalCount = 0;
                var conflicts = new List<string>();
                var identicalFiles = new List<string>();

                foreach (var srcFile in filesToCopy)
                {
                    string targetFileName = NormalizeTargetFileName(srcFile);
                    string targetFilePath = Path.Combine(targetDir, targetFileName);
                    if (!File.Exists(targetFilePath)) continue;

                    string srcHash = ComputeSha256(srcFile);
                    string dstHash = ComputeSha256(targetFilePath);
                    if (string.Equals(srcHash, dstHash, StringComparison.OrdinalIgnoreCase))
                    {
                        identicalCount++;
                        identicalFiles.Add(targetFileName);
                    }
                    else
                    {
                        conflicts.Add(targetFileName);
                    }
                }

                DestinationCertSnapshot? snapshot = null;
                if (conflicts.Count > 0 || identicalCount > 0)
                {
                    var targetAllFiles = Directory.GetFiles(targetDir);
                    var targetDer = FindPrimaryDerFile(targetAllFiles, null);
                    var targetMeta = (targetDer != null && File.Exists(targetDer)) ? KCertParser.Parse(targetDer) : null;
                    bool targetHasKey = targetAllFiles.Any(f =>
                    {
                        var fn = Path.GetFileName(f);
                        return fn.Equals("signPri.key", StringComparison.OrdinalIgnoreCase) ||
                               fn.Equals("sigPri.key", StringComparison.OrdinalIgnoreCase) ||
                               fn.EndsWith("_sig.key", StringComparison.OrdinalIgnoreCase) ||
                               (fn.EndsWith(".key", StringComparison.OrdinalIgnoreCase) &&
                                !fn.StartsWith("km", StringComparison.OrdinalIgnoreCase) &&
                                !fn.StartsWith("env", StringComparison.OrdinalIgnoreCase));
                    });
                    bool targetHasKm = targetAllFiles.Any(f =>
                    {
                        var fn = Path.GetFileName(f);
                        return fn.StartsWith("kmCert", StringComparison.OrdinalIgnoreCase) ||
                               fn.EndsWith("_env.cer", StringComparison.OrdinalIgnoreCase) ||
                               fn.EndsWith("_km.cer", StringComparison.OrdinalIgnoreCase);
                    });
                    string derHash = (targetDer != null && File.Exists(targetDer)) ? ComputeSha256(targetDer) : string.Empty;

                    snapshot = new DestinationCertSnapshot
                    {
                        TargetDirectory = targetDir,
                        PrimaryDerPath = targetDer ?? string.Empty,
                        CommonName = !string.IsNullOrWhiteSpace(targetMeta?.CommonName)
                            ? targetMeta.CommonName
                            : (Path.GetFileName(normDst) ?? string.Empty),
                        IssuerName = targetMeta?.Issuer ?? string.Empty,
                        ValidTo = targetMeta?.ValidTo,
                        HasPrivateKey = targetHasKey,
                        HasKmPair = targetHasKm,
                        DerSha256 = derHash
                    };
                }

                string summaryText = string.Empty;
                if (conflicts.Count > 0)
                {
                    summaryText = $"대상 위치에 다른 내용의 기존 파일({string.Join(", ", conflicts.Take(3))})이 있어 백업 보관 후 안전 병합합니다.";
                }
                else if (identicalCount > 0)
                {
                    summaryText = $"대상 위치에 동일한 파일 {identicalCount}개가 이미 존재합니다.";
                }

                return new RepairConflictSummary
                {
                    HasConflict = conflicts.Count > 0,
                    HasIdenticalFiles = identicalCount > 0,
                    ConflictingFileCount = conflicts.Count,
                    IdenticalFileCount = identicalCount,
                    ConflictingFileNames = conflicts,
                    IdenticalFileNames = identicalFiles,
                    SummaryText = summaryText,
                    TargetSnapshot = snapshot
                };
            }
            catch
            {
                return new RepairConflictSummary();
            }
        }

        /// <summary>
        /// 비표준 또는 중첩된 인증서 디렉터리를 대상 루트 하위의 표준 계층 구조로 치료·이동합니다.
        /// </summary>
        public static CertRepairResult RepairToStandardHierarchy(string sourceFolder, string destinationRoot, string? specificDerPath = null)
        {
            return RepairToStandardHierarchy(sourceFolder, destinationRoot, specificDerPath, null);
        }

        /// <summary>
        /// 4단계 트랜잭션(사전 점검 ➔ SHA-256 충돌 백업 ➔ 스테이징 원자적 복사 및 해시 검증 ➔ 실패 시 완전 롤백)으로
        /// 비표준 인증서 디렉터리를 안전하게 표준 경로로 정규화합니다.
        /// </summary>
        public static CertRepairResult RepairToStandardHierarchy(
            string sourceFolder,
            string destinationRoot,
            string? specificDerPath,
            RepairOptions? options)
        {
            var diag = Diagnose(sourceFolder, specificDerPath);
            string traceId = !string.IsNullOrWhiteSpace(diag.TraceId)
                ? diag.TraceId
                : $"tr-{Guid.NewGuid().ToString("N").Substring(0, 8)}";
            var effectiveSystem = options?.OverrideSystemType ?? diag.SystemType;
            string effectiveSubPath = (options?.OverrideSystemType.HasValue == true || options?.OverrideIsClass1.HasValue == true)
                ? PreviewCanonicalSubPath(sourceFolder, specificDerPath, effectiveSystem, options?.OverrideIsClass1)
                : diag.CanonicalSubPath;

            string repairVerifyLog =
                $"[Trace={traceId}] {diag.OidVerificationLog} | 적용체계={effectiveSystem}" +
                (options?.OverrideSystemType.HasValue == true ? "(수동지정)" : "(자동)") +
                (options?.OverrideIsClass1.HasValue == true ? $" | 적용등급={(options.OverrideIsClass1.Value ? "class1(수동)" : "class2(수동)")}" : string.Empty);

            System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairStart][{traceId}] 원본={sourceFolder} -> 루트={destinationRoot} | {repairVerifyLog}");

            if (string.IsNullOrEmpty(effectiveSubPath))
            {
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairError][{traceId}] 표준 정규화 대상 경로 산출 실패 | {repairVerifyLog}");
                return new CertRepairResult
                {
                    TraceId = traceId,
                    IsSuccess = false,
                    SourcePath = sourceFolder,
                    OidVerificationLog = repairVerifyLog,
                    Message = "표준 정규화 대상 경로를 산출할 수 없습니다.",
                    ActionTip = "인증서 파일과 대상 드라이브 구성을 확인해 주세요."
                };
            }

            if (effectiveSystem == CertSystemType.Unknown && options?.OverrideSystemType == null)
            {
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairBlocked][{traceId}] 사유=AmbiguousSystemType | {repairVerifyLog}");
                return new CertRepairResult
                {
                    TraceId = traceId,
                    IsSuccess = false,
                    SourcePath = sourceFolder,
                    OidVerificationLog = repairVerifyLog,
                    Message = "인증서 체계(NPKI/GPKI/EPKI)가 불명확해 자동 이동을 보류했습니다.",
                    ActionTip = "복구 목록에서 대상 체계(NPKI/GPKI/EPKI)를 직접 선택한 뒤 다시 실행해 주세요."
                };
            }

            bool dynamicTierAmbiguous = IsTierAmbiguousForSystem(
                effectiveSystem,
                sourceFolder,
                diag.IsSystemCa,
                diag.IsInstitutionalCert,
                diag.IsExplicitPersonalCert);
            if ((diag.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.AmbiguousTier) || dynamicTierAmbiguous) &&
                options?.OverrideIsClass1 == null)
            {
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairBlocked][{traceId}] 사유=AmbiguousTier | {repairVerifyLog}");
                return new CertRepairResult
                {
                    TraceId = traceId,
                    IsSuccess = false,
                    SourcePath = sourceFolder,
                    OidVerificationLog = repairVerifyLog,
                    Message = "기관용(class1)과 개인용(class2) 등급 구분이 불명확해 자동 이동을 보류했습니다.",
                    ActionTip = "복구 목록에서 class1 또는 class2 등급을 확정한 뒤 다시 실행해 주세요."
                };
            }

            if (diag.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.MissingOrAmbiguousKey) && !(options?.AllowMissingPrivateKey ?? false))
            {
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairBlocked][{traceId}] 사유=MissingOrAmbiguousKey | {repairVerifyLog}");
                return new CertRepairResult
                {
                    TraceId = traceId,
                    IsSuccess = false,
                    SourcePath = sourceFolder,
                    OidVerificationLog = repairVerifyLog,
                    Message = "개인키(.key) 누락 또는 매칭 불명확 상태여서 자동 이동을 보류했습니다.",
                    ActionTip = "개인키가 별도 위치에 있는지 확인하거나 사용자 확인 후 진행해 주세요."
                };
            }

            string conflictBackupDir = string.Empty;
            var conflictRollbackMap = new List<(string BackupPath, string OriginalTargetPath)>();
            var newlyCreatedTargetPaths = new List<string>();
            var stagedTempFiles = new List<string>();

            try
            {
                string fullDestRoot = Path.GetFullPath(destinationRoot);
                string normalizedDestRoot = fullDestRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string targetDir = Path.GetFullPath(Path.Combine(fullDestRoot, effectiveSubPath));

                if (!targetDir.StartsWith(normalizedDestRoot, StringComparison.OrdinalIgnoreCase))
                {
                    System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairBlocked][{traceId}] 사유=PathTraversalGuard | 대상={targetDir}");
                    return new CertRepairResult
                    {
                        TraceId = traceId,
                        IsSuccess = false,
                        SourcePath = sourceFolder,
                        OidVerificationLog = repairVerifyLog,
                        Message = "보안 경고: 대상 경로가 허용된 표준 루트 범위를 벗어나 작업을 차단했습니다.",
                        ActionTip = "표준 드라이브 및 폴더 경로를 확인해 주세요."
                    };
                }

                string normSrcDir = Path.GetFullPath(sourceFolder).TrimEnd('\\', '/');
                string normDstDir = targetDir.TrimEnd('\\', '/');

                if (string.Equals(normSrcDir, normDstDir, StringComparison.OrdinalIgnoreCase))
                {
                    string samePathVerifyLog = $"{repairVerifyLog} | 결과=동일경로유지(SHA256검증=True)";
                    System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.Repair][{traceId}] {samePathVerifyLog}");
                    return new CertRepairResult
                    {
                        TraceId = traceId,
                        IsSuccess = true,
                        Sha256Verified = true,
                        SourcePath = sourceFolder,
                        RepairedPath = targetDir,
                        RepairedFileCount = 0,
                        OidVerificationLog = samePathVerifyLog,
                        Message = $"이미 표준 계층 구조({effectiveSubPath})에 위치해 있습니다."
                    };
                }

                var allFiles = Directory.GetFiles(sourceFolder);
                var filesToCopy = ResolveRepairFileSet(sourceFolder, specificDerPath, CountSiblingSigningCerts(allFiles) > 1).ToList();
                if (filesToCopy.Count == 0)
                {
                    System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairError][{traceId}] 복사 대상 파일 없음 | {repairVerifyLog}");
                    return new CertRepairResult
                    {
                        TraceId = traceId,
                        IsSuccess = false,
                        SourcePath = sourceFolder,
                        OidVerificationLog = repairVerifyLog,
                        Message = "이동할 유효한 인증서/개인키 파일을 찾지 못했습니다.",
                        ActionTip = "원본 폴더 내 .der/.cer/.key 파일 존재 여부를 확인해 주세요."
                    };
                }

                // Phase 1: Pre-flight path-length & target drive writability checks
                long totalRequiredBytes = 0;
                foreach (var srcFile in filesToCopy)
                {
                    string targetFileName = NormalizeTargetFileName(srcFile);
                    string targetFilePath = Path.Combine(targetDir, targetFileName);
                    if (targetFilePath.Length >= 255)
                    {
                        System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairError][{traceId}] 경로길이초과({targetFilePath.Length}자) | {targetFilePath}");
                        return new CertRepairResult
                        {
                            TraceId = traceId,
                            IsSuccess = false,
                            SourcePath = sourceFolder,
                            OidVerificationLog = repairVerifyLog,
                            Message = $"대상 파일 경로 길이({targetFilePath.Length}자)가 Windows 안전 한도를 초과했습니다.",
                            ActionTip = "짧은 표준 경로로 조정하거나 리프 폴더명을 간소화해 주세요."
                        };
                    }
                    try
                    {
                        totalRequiredBytes += new FileInfo(srcFile).Length;
                    }
                    catch { }
                }

                string? targetDriveRoot = Path.GetPathRoot(targetDir);
                if (!string.IsNullOrWhiteSpace(targetDriveRoot))
                {
                    var driveInfo = new DriveInfo(targetDriveRoot);
                    if (!driveInfo.IsReady)
                    {
                        System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairError][{traceId}] 드라이브미준비={targetDriveRoot}");
                        return new CertRepairResult
                        {
                            TraceId = traceId,
                            IsSuccess = false,
                            SourcePath = sourceFolder,
                            OidVerificationLog = repairVerifyLog,
                            Message = $"대상 드라이브({targetDriveRoot})가 준비되지 않았습니다.",
                            ActionTip = "USB 연결 상태나 드라이브 마운트 상태를 확인해 주세요."
                        };
                    }
                    if (driveInfo.DriveType == DriveType.CDRom)
                    {
                        System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairError][{traceId}] 읽기전용드라이브={targetDriveRoot}");
                        return new CertRepairResult
                        {
                            TraceId = traceId,
                            IsSuccess = false,
                            SourcePath = sourceFolder,
                            OidVerificationLog = repairVerifyLog,
                            Message = $"읽기 전용 미디어({targetDriveRoot})에는 인증서를 복구할 수 없습니다.",
                            ActionTip = "쓰기 가능한 로컬 디스크 또는 USB 드라이브를 선택해 주세요."
                        };
                    }
                    if (driveInfo.AvailableFreeSpace < (totalRequiredBytes * 2 + 4096))
                    {
                        System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairError][{traceId}] 여유공간부족={driveInfo.AvailableFreeSpace}");
                        return new CertRepairResult
                        {
                            TraceId = traceId,
                            IsSuccess = false,
                            SourcePath = sourceFolder,
                            OidVerificationLog = repairVerifyLog,
                            Message = $"대상 드라이브({targetDriveRoot}) 여유 공간이 부족합니다.",
                            ActionTip = "디스크 공간을 확보한 뒤 다시 시도해 주세요."
                        };
                    }
                }

                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                // Phase 2: Destination SHA-256 conflict inspection & atomic backup
                var copyPlan = new List<(string SrcPath, string TargetFileName, string DstPath, string TmpPath, string SrcHash, bool ExistsAtDest)>();
                int identicalSkippedCount = 0;

                foreach (var srcFile in filesToCopy)
                {
                    string targetFileName = NormalizeTargetFileName(srcFile);
                    string targetFilePath = Path.Combine(targetDir, targetFileName);
                    string srcHash = ComputeSha256(srcFile);

                    if (File.Exists(targetFilePath))
                    {
                        string dstHash = ComputeSha256(targetFilePath);
                        bool isIdentical = string.Equals(srcHash, dstHash, StringComparison.OrdinalIgnoreCase);
                        if (isIdentical && !(options?.ForceOverwriteIdentical ?? false))
                        {
                            identicalSkippedCount++;
                            System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.Phase2][{traceId}] 동일생략={targetFileName} (SHA256={srcHash.Substring(0, Math.Min(12, srcHash.Length))})");
                            continue;
                        }

                        if (string.IsNullOrEmpty(conflictBackupDir))
                        {
                            string backupRoot = !string.IsNullOrWhiteSpace(options?.ConflictBackupRoot)
                                ? options.ConflictBackupRoot
                                : Path.Combine(
                                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    "KCertManager",
                                    "RepairConflictBackups");
                            conflictBackupDir = Path.Combine(
                                backupRoot,
                                $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 8)}");
                            Directory.CreateDirectory(conflictBackupDir);
                        }

                        string backupPath = Path.Combine(conflictBackupDir, targetFileName);
                        File.Copy(targetFilePath, backupPath, true);
                        string verifyBackupHash = ComputeSha256(backupPath);
                        if (!string.Equals(dstHash, verifyBackupHash, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new IOException($"충돌 파일 백업 검증(SHA-256)에 실패했습니다: {targetFileName}");
                        }
                        string phaseLabel = isIdentical ? "동일강제백업덮어쓰기" : "충돌백업";
                        System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.Phase2][{traceId}] {phaseLabel}={targetFileName} (기존={dstHash.Substring(0, Math.Min(12, dstHash.Length))} -> 신규={srcHash.Substring(0, Math.Min(12, srcHash.Length))}, 백업위치={conflictBackupDir})");
                        conflictRollbackMap.Add((backupPath, targetFilePath));
                        copyPlan.Add((srcFile, targetFileName, targetFilePath, targetFilePath + ".kcert_repair.tmp", srcHash, true));
                    }
                    else
                    {
                        copyPlan.Add((srcFile, targetFileName, targetFilePath, targetFilePath + ".kcert_repair.tmp", srcHash, false));
                    }
                }

                if (!string.IsNullOrEmpty(conflictBackupDir) && conflictRollbackMap.Count > 0)
                {
                    var manifest = new
                    {
                        TraceId = traceId,
                        CreatedAtUtc = DateTime.UtcNow,
                        SourceFolder = sourceFolder,
                        TargetFolder = targetDir,
                        ArchivedFiles = conflictRollbackMap.Select(m => new
                        {
                            OriginalTargetPath = m.OriginalTargetPath,
                            BackupFilePath = m.BackupPath
                        }).ToList()
                    };
                    File.WriteAllText(
                        Path.Combine(conflictBackupDir, "conflict_manifest.json"),
                        JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
                }

                // Phase 3: Staged Copy (.tmp) -> Atomic Swap -> Post-Copy SHA-256 Verification
                foreach (var item in copyPlan)
                {
                    File.Copy(item.SrcPath, item.TmpPath, true);
                    stagedTempFiles.Add(item.TmpPath);
                }

                var copiedFileNames = new List<string>();
                foreach (var item in copyPlan)
                {
                    if (File.Exists(item.DstPath))
                    {
                        ClearReadOnlyAttribute(item.DstPath);
                        File.Delete(item.DstPath);
                    }
                    else
                    {
                        newlyCreatedTargetPaths.Add(item.DstPath);
                    }

                    ClearReadOnlyAttribute(item.TmpPath);
                    File.Move(item.TmpPath, item.DstPath);
                    ClearReadOnlyAttribute(item.DstPath);
                    stagedTempFiles.Remove(item.TmpPath);

                    string writtenHash = ComputeSha256(item.DstPath);
                    if (!string.Equals(item.SrcHash, writtenHash, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException($"복사 후 SHA-256 무결성 검증에 실패했습니다: {item.TargetFileName}");
                    }
                    System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.Phase3][{traceId}] 복사+SHA256검증완료={item.TargetFileName} ({writtenHash.Substring(0, Math.Min(12, writtenHash.Length))})");
                    copiedFileNames.Add(item.TargetFileName);
                }

                string msg = $"표준 계층 구조({effectiveSubPath})로 복구 완료 (복사 {copiedFileNames.Count}건";
                if (identicalSkippedCount > 0) msg += $", 동일 파일 생략 {identicalSkippedCount}건";
                if (conflictRollbackMap.Count > 0) msg += $", 충돌 파일 백업 병합 {conflictRollbackMap.Count}건";
                msg += ", SHA-256 검증 통과)";

                string finalVerifyLog =
                    $"{repairVerifyLog} | 복사={copiedFileNames.Count}[{string.Join(",", copiedFileNames)}], 동일생략={identicalSkippedCount}, 충돌백업={conflictRollbackMap.Count}, SHA256검증=True";
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.Repair][{traceId}] {finalVerifyLog}");

                return new CertRepairResult
                {
                    TraceId = traceId,
                    IsSuccess = true,
                    Sha256Verified = true,
                    SourcePath = sourceFolder,
                    RepairedPath = targetDir,
                    RepairedFileCount = copiedFileNames.Count,
                    IdenticalSkippedCount = identicalSkippedCount,
                    ArchivedConflictCount = conflictRollbackMap.Count,
                    ConflictBackupDirectory = conflictBackupDir,
                    CopiedFileNames = copiedFileNames,
                    OidVerificationLog = finalVerifyLog,
                    Message = msg
                };
            }
            catch (Exception ex)
            {
                bool rolledBack = TryRollbackRepairTransaction(stagedTempFiles, newlyCreatedTargetPaths, conflictRollbackMap);
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.Rollback][{traceId}] 롤백결과={rolledBack}, 임시정리={stagedTempFiles.Count}, 신규원복={newlyCreatedTargetPaths.Count}, 충돌복원={conflictRollbackMap.Count}");
                var friendly = KCert.Core.Common.UserFriendlyError.Explain(ex, "표준 폴더 자동 복구");
                string failVerifyLog = $"{repairVerifyLog} | 오류={ex.Message}, 롤백={rolledBack}";
                System.Diagnostics.Trace.WriteLine($"[KCert.Doctor.RepairError][{traceId}] {failVerifyLog}");
                return new CertRepairResult
                {
                    TraceId = traceId,
                    IsSuccess = false,
                    RolledBack = rolledBack,
                    SourcePath = sourceFolder,
                    OidVerificationLog = failVerifyLog,
                    Message = $"인증서 표준화 수리 실패{(rolledBack ? " (자동 롤백 완료)" : "")}: {friendly.Summary}",
                    ActionTip = friendly.ActionTip
                };
            }
        }

        private static bool TryRollbackRepairTransaction(
            List<string> stagedTempFiles,
            List<string> newlyCreatedTargetPaths,
            List<(string BackupPath, string OriginalTargetPath)> conflictRollbackMap)
        {
            bool ok = true;
            foreach (var tmp in stagedTempFiles)
            {
                try { if (File.Exists(tmp)) { ClearReadOnlyAttribute(tmp); File.Delete(tmp); } }
                catch { ok = false; }
            }

            foreach (var created in newlyCreatedTargetPaths)
            {
                try { if (File.Exists(created)) { ClearReadOnlyAttribute(created); File.Delete(created); } }
                catch { ok = false; }
            }

            foreach (var (backupPath, originalPath) in conflictRollbackMap)
            {
                try
                {
                    if (File.Exists(backupPath))
                    {
                        if (File.Exists(originalPath))
                        {
                            ClearReadOnlyAttribute(originalPath);
                            File.Delete(originalPath);
                        }
                        File.Copy(backupPath, originalPath, true);
                        ClearReadOnlyAttribute(originalPath);
                    }
                }
                catch { ok = false; }
            }
            return ok;
        }

        private static int CountSiblingSigningCerts(string[] files)
        {
            return files.Count(f =>
            {
                var fn = Path.GetFileName(f).ToLowerInvariant();
                return (fn.EndsWith(".der") || fn.EndsWith(".cer")) &&
                       !fn.StartsWith("km") && !fn.StartsWith("env") &&
                       !fn.Contains("_km.") && !fn.Contains("_env.") &&
                       !fn.Contains("kmcert") && !fn.Contains("envcert") &&
                       !fn.StartsWith("root") && !fn.StartsWith("crl") &&
                       !Regex.IsMatch(fn, @"^ca(?:\d|[._-]|cert|$)");
            });
        }

        private static IEnumerable<string> ResolveRepairFileSet(string sourceFolder, string? specificDerPath, bool hasMultipleSiblings)
        {
            var allFiles = Directory.GetFiles(sourceFolder);
            if (string.IsNullOrWhiteSpace(specificDerPath) || !File.Exists(specificDerPath) || !hasMultipleSiblings)
            {
                return allFiles;
            }

            var selectedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Path.GetFullPath(specificDerPath)
            };

            var matchedKey = Discovery.CertLocationScanner.FindMatchingPrivateKey(specificDerPath);
            if (!string.IsNullOrEmpty(matchedKey) && File.Exists(matchedKey))
            {
                selectedSet.Add(Path.GetFullPath(matchedKey));
            }

            string specStem = Path.GetFileNameWithoutExtension(specificDerPath);
            string? specPrefix = null;
            if (specStem.EndsWith("_sig", StringComparison.OrdinalIgnoreCase))
                specPrefix = specStem.Substring(0, specStem.Length - 4);
            else if (specStem.EndsWith("_sign", StringComparison.OrdinalIgnoreCase))
                specPrefix = specStem.Substring(0, specStem.Length - 5);

            if (!string.IsNullOrEmpty(specPrefix))
            {
                foreach (var companion in allFiles)
                {
                    var cfn = Path.GetFileName(companion);
                    if (cfn.StartsWith($"{specPrefix}_env.", StringComparison.OrdinalIgnoreCase) ||
                        cfn.StartsWith($"{specPrefix}_km.", StringComparison.OrdinalIgnoreCase))
                    {
                        selectedSet.Add(Path.GetFullPath(companion));
                    }
                }
            }

            return allFiles.Where(f => selectedSet.Contains(Path.GetFullPath(f)));
        }

        private static string NormalizeTargetFileName(string filePath)
        {
            string fileName = Path.GetFileName(filePath);
            if (fileName.Equals("signcert.der", StringComparison.OrdinalIgnoreCase)) return "signCert.der";
            if (fileName.Equals("signpri.key", StringComparison.OrdinalIgnoreCase)) return "signPri.key";
            if (fileName.Equals("kmcert.der", StringComparison.OrdinalIgnoreCase)) return "kmCert.der";
            if (fileName.Equals("kmpri.key", StringComparison.OrdinalIgnoreCase)) return "kmPri.key";
            return fileName;
        }

        private static void ClearReadOnlyAttribute(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return;
                var attr = File.GetAttributes(filePath);
                if ((attr & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    File.SetAttributes(filePath, FileAttributes.Normal);
                }
            }
            catch { }
        }

        private static string ComputeSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(filePath);
            var hash = sha.ComputeHash(stream);
            return BitConverter.ToString(hash).Replace("-", "");
        }

        private static string GenerateCanonicalSubPath(
            KCertMetadata? meta,
            string folderPath,
            CertSystemType sysType,
            bool hasMultipleSiblings = false,
            bool? overrideIsClass1 = null)
        {
            string trimmedFolder = (folderPath ?? string.Empty).TrimEnd('\\', '/');
            string existingLeaf = Path.GetFileName(trimmedFolder) ?? string.Empty;
            var containerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "npki", "gpki", "epki", "user", "certificate", "class1", "class2", "backup", "temp", "kcert", "인증서", "백업"
            };
            bool isValidExistingCnLeaf = !hasMultipleSiblings &&
                                         !string.IsNullOrWhiteSpace(existingLeaf) &&
                                         !containerNames.Contains(existingLeaf) &&
                                         existingLeaf.StartsWith("cn=", StringComparison.OrdinalIgnoreCase);

            bool isClass1 = overrideIsClass1 ?? (
                meta?.IsInstitutional == true
                    ? true
                    : (meta?.IsExplicitPersonal == true
                        ? false
                        : ((meta?.IsClass1 ?? false) ||
                           (!string.IsNullOrEmpty(folderPath) &&
                            Regex.IsMatch(folderPath, @"(?:^|[\\/])class1(?:$|[\\/])", RegexOptions.IgnoreCase)))));
            string classTier = isClass1 ? "class1" : "class2";

            if (sysType == CertSystemType.GPKI || sysType == CertSystemType.EPKI)
            {
                string gpkiLeaf;
                if (isValidExistingCnLeaf)
                {
                    gpkiLeaf = existingLeaf;
                }
                else
                {
                    string rawSubject = meta?.SubjectDn?.Trim() ?? string.Empty;
                    var cnMatch = Regex.Match(rawSubject, @"(?:^|,)\s*(cn\s*=\s*[^,]+)", RegexOptions.IgnoreCase);
                    if (cnMatch.Success)
                    {
                        var val = Regex.Replace(cnMatch.Groups[1].Value, @"^cn\s*=\s*", string.Empty, RegexOptions.IgnoreCase).Trim();
                        gpkiLeaf = $"cn={val}";
                    }
                    else if (!string.IsNullOrWhiteSpace(meta?.CommonName))
                    {
                        gpkiLeaf = $"cn={meta.CommonName.Trim()}";
                    }
                    else if (!string.IsNullOrWhiteSpace(existingLeaf) && !containerNames.Contains(existingLeaf))
                    {
                        gpkiLeaf = existingLeaf;
                    }
                    else
                    {
                        gpkiLeaf = "user";
                    }
                }

                string safeGpkiLeaf = ClampLeafForMaxPath(SanitizeFolderName(gpkiLeaf), 96);
                string rootType = sysType == CertSystemType.GPKI ? "GPKI" : "EPKI";
                return Path.Combine(rootType, "Certificate", classTier, safeGpkiLeaf);
            }

            string userFolder;
            if (isValidExistingCnLeaf)
            {
                userFolder = existingLeaf;
            }
            else if (!string.IsNullOrWhiteSpace(meta?.SubjectDn))
            {
                userFolder = meta.SubjectDn.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(meta?.CommonName))
            {
                userFolder = $"cn={meta.CommonName.Trim()}";
            }
            else if (!string.IsNullOrWhiteSpace(existingLeaf) && !containerNames.Contains(existingLeaf))
            {
                userFolder = existingLeaf;
            }
            else
            {
                userFolder = "user";
            }

            string safeUserFolder = ClampLeafForMaxPath(SanitizeFolderName(userFolder), 110);

            string caFolder = "yessign";
            if (!string.IsNullOrEmpty(meta?.Issuer))
            {
                if (meta.Issuer.Contains("yessign", StringComparison.OrdinalIgnoreCase) || meta.Issuer.Contains("금융결제원")) caFolder = "yessign";
                else if (meta.Issuer.Contains("SignKorea", StringComparison.OrdinalIgnoreCase) || meta.Issuer.Contains("코스콤")) caFolder = "SignKorea";
                else if (meta.Issuer.Contains("KICA", StringComparison.OrdinalIgnoreCase) || meta.Issuer.Contains("한국정보인증")) caFolder = "KICA";
                else if (meta.Issuer.Contains("CrossCert", StringComparison.OrdinalIgnoreCase) || meta.Issuer.Contains("한국전자인증")) caFolder = "CrossCert";
                else if (meta.Issuer.Contains("TradeSign", StringComparison.OrdinalIgnoreCase) || meta.Issuer.Contains("한국무역정보통신")) caFolder = "TradeSign";
            }

            return Path.Combine("NPKI", caFolder, "USER", safeUserFolder);
        }

        private static string ClampLeafForMaxPath(string sanitizedLeaf, int maxLeafLength)
        {
            if (string.IsNullOrWhiteSpace(sanitizedLeaf)) return "user";
            if (sanitizedLeaf.Length <= maxLeafLength) return sanitizedLeaf;
            using var sha = SHA256.Create();
            var hashBytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(sanitizedLeaf));
            string suffix = "_" + BitConverter.ToString(hashBytes, 0, 3).Replace("-", "").ToLowerInvariant();
            int keep = Math.Max(16, maxLeafLength - suffix.Length);
            return sanitizedLeaf.Substring(0, keep).TrimEnd('.', ' ') + suffix;
        }

        private static string SanitizeFolderName(string name)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var sanitized = new string(name.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
            return string.IsNullOrWhiteSpace(sanitized) ? "user" : sanitized;
        }
    }
}
