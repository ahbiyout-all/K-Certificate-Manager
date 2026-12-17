using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using KCert.Core.Diagnostics;
using KCert.Core.Discovery;
using KCert.Core.Parser;
using KCert.Core.Vault;
using Xunit;
using Xunit.Abstractions;

namespace KCert.Core.Tests
{
    public sealed class CertIntegrityDoctorTests : IDisposable
    {
        private readonly string _sandboxRoot;
        private readonly ITestOutputHelper _output;

        public CertIntegrityDoctorTests(ITestOutputHelper output)
        {
            _output = output;
            _sandboxRoot = Path.Combine(
                Path.GetTempPath(),
                "KCertCoreTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_sandboxRoot);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_sandboxRoot))
                {
                    Directory.Delete(_sandboxRoot, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }

        private sealed class OidTraceCapture : TraceListener
        {
            private readonly ITestOutputHelper _output;
            private readonly object _sync = new();
            private readonly List<string> _lines = new();

            public OidTraceCapture(ITestOutputHelper output)
            {
                _output = output;
                Trace.Listeners.Add(this);
            }

            public IReadOnlyList<string> Lines
            {
                get
                {
                    lock (_sync)
                    {
                        return _lines.ToList();
                    }
                }
            }

            public override void Write(string? message)
            {
                if (string.IsNullOrEmpty(message)) return;
                lock (_sync)
                {
                    _lines.Add(message);
                }
            }

            public override void WriteLine(string? message)
            {
                if (string.IsNullOrEmpty(message)) return;
                lock (_sync)
                {
                    _lines.Add(message);
                }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Trace.Flush();
                    Trace.Listeners.Remove(this);
                    List<string> snapshot;
                    lock (_sync)
                    {
                        snapshot = _lines.ToList();
                    }
                    foreach (var line in snapshot)
                    {
                        try
                        {
                            _output.WriteLine($"[TraceCapture] {line}");
                        }
                        catch
                        {
                            // Ignore if test output already closed
                        }
                    }
                }
                base.Dispose(disposing);
            }
        }

        private string CreateSubDir(params string[] segments)
        {
            var path = Path.Combine(new[] { _sandboxRoot }.Concat(segments).ToArray());
            Directory.CreateDirectory(path);
            return path;
        }

        private static (byte[] DerBytes, byte[] KeyBytes) GenerateTestCertAndKey(
            string subjectDn,
            string issuerDn,
            params string?[] policyOids)
        {
            using var rsa = RSA.Create(2048);
            var subject = new X500DistinguishedName(subjectDn);
            var req = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

            var validOids = (policyOids ?? Array.Empty<string?>())
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .Select(o => o!.Trim())
                .ToList();

            if (validOids.Count > 0)
            {
                var policyInfos = new List<byte>();
                foreach (var oid in validOids)
                {
                    byte[] oidContent = KCertAsn1Reader.EncodeOid(oid);
                    byte[] oidTlv = new byte[2 + oidContent.Length];
                    oidTlv[0] = 0x06;
                    oidTlv[1] = (byte)oidContent.Length;
                    Buffer.BlockCopy(oidContent, 0, oidTlv, 2, oidContent.Length);

                    policyInfos.Add(0x30);
                    policyInfos.Add((byte)oidTlv.Length);
                    policyInfos.AddRange(oidTlv);
                }

                byte[] policiesSeq = new byte[2 + policyInfos.Count];
                policiesSeq[0] = 0x30;
                policiesSeq[1] = (byte)policyInfos.Count;
                policyInfos.CopyTo(policiesSeq, 2);

                req.CertificateExtensions.Add(new X509Extension("2.5.29.32", policiesSeq, false));
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            using var issuerRsa = RSA.Create(2048);
            byte[] derBytes;
            if (string.Equals(subjectDn, issuerDn, StringComparison.OrdinalIgnoreCase))
            {
                using var cert = req.CreateSelfSigned(now.AddDays(-10), now.AddDays(365));
                derBytes = cert.Export(X509ContentType.Cert);
            }
            else
            {
                var issuerReq = new CertificateRequest(new X500DistinguishedName(issuerDn), issuerRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                issuerReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                using var issuerCert = issuerReq.CreateSelfSigned(now.AddDays(-30), now.AddDays(730));
                byte[] serial = BitConverter.GetBytes(DateTime.UtcNow.Ticks);
                using var cert = req.Create(issuerCert, now.AddDays(-10), now.AddDays(365), serial);
                derBytes = cert.Export(X509ContentType.Cert);
            }

            byte[] keyBytes = rsa.ExportEncryptedPkcs8PrivateKey(
                "kcert-test-pin",
                new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 2048));

            return (derBytes, keyBytes);
        }

        private static string ComputeSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(filePath);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        [Fact]
        public void LookupPolicy_RecordsVerificationStageExtractedOidsAndTraceLogs()
        {
            using var trace = new OidTraceCapture(_output);

            var (exactBytes, _) = GenerateTestCertAndKey(
                "CN=001행정안전부001, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");
            using var exactCert = new X509Certificate2(exactBytes);
            var exactPolicy = KoreanCertPolicyOids.LookupPolicy(exactCert);

            Assert.Equal(CertSystemType.GPKI, exactPolicy.SystemType);
            Assert.Equal("ExactOidMap", exactPolicy.DetectionStage);
            Assert.Equal("1.2.410.100001.2.2.2", exactPolicy.PolicyOid);
            Assert.Contains("1.2.410.100001.2.2.2", exactPolicy.ExtractedOids);
            Assert.Contains("[ExactOidMap]", exactPolicy.VerificationLog);

            var (prefixBytes, _) = GenerateTestCertAndKey(
                "CN=이교사(Lee)0001, OU=EPKI, O=Korea Education, C=KR",
                "CN=CA974000001, OU=EPKI, O=Korea Education, C=KR",
                "1.2.410.200005.2.99.9");
            using var prefixCert = new X509Certificate2(prefixBytes);
            var prefixPolicy = KoreanCertPolicyOids.LookupPolicy(prefixCert);

            Assert.Equal(CertSystemType.EPKI, prefixPolicy.SystemType);
            Assert.Equal("OidPrefixMatch", prefixPolicy.DetectionStage);
            Assert.Contains("[OidPrefixMatch]", prefixPolicy.VerificationLog);

            // 정책 OID가 없고 DN 발급기관 단서만 있는 경우 DnKeywordInference 단계 확인
            var (dnFallbackBytes, _) = GenerateTestCertAndKey(
                "CN=김증권(Kim)0001, OU=personal, O=SignKorea, C=KR",
                "CN=SignKorea CA, OU=LicensedCA, O=SignKorea, C=KR");
            using var dnFallbackCert = new X509Certificate2(dnFallbackBytes);
            var dnPolicy = KoreanCertPolicyOids.LookupPolicy(dnFallbackCert);

            Assert.Equal(CertSystemType.NPKI, dnPolicy.SystemType);
            Assert.Equal("DnKeywordInference", dnPolicy.DetectionStage);
            Assert.Contains("[DnKeywordInference]", dnPolicy.VerificationLog);

            var (unknownBytes, _) = GenerateTestCertAndKey(
                "CN=UnknownUser, O=CustomOrg, C=KR",
                "CN=UnknownCA, O=CustomOrg, C=KR",
                "1.3.6.1.4.1.99999.7");
            using var unknownCert = new X509Certificate2(unknownBytes);
            var unknownPolicy = KoreanCertPolicyOids.LookupPolicy(unknownCert);

            Assert.Equal(CertSystemType.Unknown, unknownPolicy.SystemType);
            Assert.Equal("Unresolved", unknownPolicy.DetectionStage);
            Assert.Contains("[Unresolved]", unknownPolicy.VerificationLog);

            Assert.Contains(trace.Lines, l => l.Contains("[KCert.OID]") && l.Contains("[ExactOidMap]"));
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.OID]") && l.Contains("[OidPrefixMatch]"));
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.OID]") && l.Contains("[DnKeywordInference]"));
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.OID]") && l.Contains("[Unresolved]"));
        }

        [Fact]
        public void LookupPolicy_And_KCertParser_ResolveFullCaMatrixMultiOidAndPathFallback()
        {
            using var trace = new OidTraceCapture(_output);

            var matrix = new (string Oid, CertSystemType Sys, string OrgFragment)[]
            {
                ("1.2.410.200005.1.1.1", CertSystemType.NPKI, "yessign"),
                ("1.2.410.200004.5.2.1.1", CertSystemType.NPKI, "SignKorea"),
                ("1.2.410.200004.5.4.1.2", CertSystemType.NPKI, "KICA"),
                ("1.2.410.200004.5.3.1.1", CertSystemType.NPKI, "CrossCert"),
                ("1.2.410.200012.1.1.3", CertSystemType.NPKI, "TradeSign"),
                ("1.2.410.100001.2.2.1", CertSystemType.GPKI, "GPKI"),
                ("1.2.410.200005.2.1.1", CertSystemType.EPKI, "EPKI"),
                ("1.2.410.100003.1.1.1", CertSystemType.GPKI, "MPKI")
            };

            foreach (var item in matrix)
            {
                var (bytes, _) = GenerateTestCertAndKey(
                    "CN=테스트소유자, O=Korea, C=KR",
                    "CN=TestCA, O=Korea, C=KR",
                    item.Oid);
                using var cert = new X509Certificate2(bytes);
                var info = KoreanCertPolicyOids.LookupPolicy(cert);
                Assert.Equal(item.Sys, info.SystemType);
                Assert.Equal("ExactOidMap", info.DetectionStage);
                Assert.Contains(item.OrgFragment, info.IssuerOrg);
            }

            // 다중 OID 포함 시 ExtractedOids 전체 보존 검증
            var (multiBytes, _) = GenerateTestCertAndKey(
                "CN=001기관다중OID, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.3.6.1.4.1.88888.1",
                "1.2.410.100001.2.2.2");
            using var multiCert = new X509Certificate2(multiBytes);
            var multiPolicy = KoreanCertPolicyOids.LookupPolicy(multiCert);
            Assert.Equal("ExactOidMap", multiPolicy.DetectionStage);
            Assert.Equal("1.2.410.100001.2.2.2", multiPolicy.PolicyOid);
            Assert.Contains("1.3.6.1.4.1.88888.1", multiPolicy.ExtractedOids);
            Assert.Contains("1.2.410.100001.2.2.2", multiPolicy.ExtractedOids);

            // Unknown OID + 한국어 DN + GPKI 폴더 경로 ➔ KCertParser PathFallback 동작 및 Trace 기록 확인
            string fallbackDir = CreateSubDir("GPKI", "CustomSubFolder");
            var (fallbackDer, fallbackKey) = GenerateTestCertAndKey(
                "CN=김경로보정, O=UnknownOrg, C=KR",
                "CN=UnknownCA, O=UnknownOrg, C=KR",
                "1.3.6.1.4.1.99999.33");
            string fallbackDerPath = Path.Combine(fallbackDir, "signCert.der");
            File.WriteAllBytes(fallbackDerPath, fallbackDer);
            File.WriteAllBytes(Path.Combine(fallbackDir, "signPri.key"), fallbackKey);

            var parsed = KCertParser.Parse(fallbackDerPath);
            Assert.NotNull(parsed);
            Assert.Equal(CertSystemType.GPKI, parsed!.Policy.SystemType);
            Assert.Equal("PathFallback", parsed.Policy.DetectionStage);
            Assert.Contains("[PathFallback]", parsed.Policy.VerificationLog);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Parser.PathFallback]") && l.Contains("GPKI"));
        }

        [Fact]
        public void Diagnose_DetectsNestedFolderAndBuildsOidVerificationLog()
        {
            using var trace = new OidTraceCapture(_output);

            string srcDir = CreateSubDir("NPKI", "NPKI", "yessign", "USER", "cn=홍길동(Hong)0001,ou=personal4IB,o=yessign,c=kr");
            var (derBytes, keyBytes) = GenerateTestCertAndKey(
                "CN=홍길동(Hong)0001, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, OU=LicensedCA, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");

            File.WriteAllBytes(Path.Combine(srcDir, "signcert.der"), derBytes);
            File.WriteAllBytes(Path.Combine(srcDir, "signpri.key"), keyBytes);

            var report = CertIntegrityDoctor.Diagnose(srcDir);

            Assert.True(report.Anomalies.HasFlag(CertAnomalyFlags.NestedFolderError));
            Assert.Equal(CertSystemType.NPKI, report.SystemType);
            Assert.Equal("ExactOidMap", report.OidDetectionStage);
            Assert.Contains("1.2.410.200005.1.1.1", report.DetectedPolicyOids);
            Assert.Contains("[ExactOidMap]", report.OidVerificationLog);
            Assert.StartsWith(Path.Combine("NPKI", "yessign", "USER"), report.CanonicalSubPath);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor]") && l.Contains("[ExactOidMap]"));
        }

        [Fact]
        public void Diagnose_DetectsSystemMismatch_AndTierMismatch_AcrossGpkiEpkiNpki()
        {
            using var trace = new OidTraceCapture(_output);

            // 1. GPKI 개인 인증서가 NPKI 폴더에 잘못 보관됨
            string gpkiInNpki = CreateSubDir("NPKI", "yessign", "USER", "cn=박행정(Park)0001");
            var (gpkiDer, gpkiKey) = GenerateTestCertAndKey(
                "CN=박행정(Park)0001, OU=people, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.1");
            File.WriteAllBytes(Path.Combine(gpkiInNpki, "signCert.der"), gpkiDer);
            File.WriteAllBytes(Path.Combine(gpkiInNpki, "signPri.key"), gpkiKey);

            var gpkiReport = CertIntegrityDoctor.Diagnose(gpkiInNpki);
            Assert.True(gpkiReport.Anomalies.HasFlag(CertAnomalyFlags.PathMismatch));
            Assert.True(gpkiReport.Anomalies.HasFlag(CertAnomalyFlags.NonStandardRootPath));
            Assert.StartsWith(Path.Combine("GPKI", "Certificate", "class2"), gpkiReport.CanonicalSubPath);

            // 2. EPKI 기관 인증서가 EPKI\Certificate\class2 폴더에 잘못 보관됨 (class1 권장)
            string epkiInClass2 = CreateSubDir("EPKI", "Certificate", "class2", "cn=001한국초등학교001");
            var (epkiInstDer, epkiInstKey) = GenerateTestCertAndKey(
                "CN=001한국초등학교001, OU=EPKI, O=Korea Education, C=KR",
                "CN=CA974000001, OU=EPKI, O=Korea Education, C=KR",
                "1.2.410.200005.2.1.2");
            File.WriteAllBytes(Path.Combine(epkiInClass2, "signCert.der"), epkiInstDer);
            File.WriteAllBytes(Path.Combine(epkiInClass2, "signPri.key"), epkiInstKey);

            var epkiReport = CertIntegrityDoctor.Diagnose(epkiInClass2);
            Assert.True(epkiReport.Anomalies.HasFlag(CertAnomalyFlags.PathMismatch));
            Assert.StartsWith(Path.Combine("EPKI", "Certificate", "class1"), epkiReport.CanonicalSubPath);

            // 3. NPKI CrossCert 인증서가 GPKI 폴더에 잘못 보관됨
            string npkiInGpki = CreateSubDir("GPKI", "Certificate", "class2", "cn=이금융");
            var (npkiDer, npkiKey) = GenerateTestCertAndKey(
                "CN=이금융(Lee)0001, OU=personal, O=CrossCert, C=KR",
                "CN=CrossCertCA2, OU=AccreditedCA, O=CrossCert, C=KR",
                "1.2.410.200004.5.3.1.1");
            File.WriteAllBytes(Path.Combine(npkiInGpki, "signCert.der"), npkiDer);
            File.WriteAllBytes(Path.Combine(npkiInGpki, "signPri.key"), npkiKey);

            var npkiReport = CertIntegrityDoctor.Diagnose(npkiInGpki);
            Assert.True(npkiReport.Anomalies.HasFlag(CertAnomalyFlags.PathMismatch));
            Assert.StartsWith(Path.Combine("NPKI", "CrossCert", "USER"), npkiReport.CanonicalSubPath);

            Assert.True(trace.Lines.Count(l => l.Contains("[KCert.Doctor]")) >= 3);
        }

        [Fact]
        public void Diagnose_DetectsMissingPrivateKey_MissingKmPair_AndCorruptedAsn1Files()
        {
            using var trace = new OidTraceCapture(_output);
            string destRoot = CreateSubDir("SafetyDest");

            // Case A: 개인키 누락 -> MissingPrivateKey + AllowMissingPrivateKey=false 시 자동 복구 차단, true 시 허용
            string missingKeyDir = CreateSubDir("DesktopBackup", "cn=김키누락");
            var (validDer, _) = GenerateTestCertAndKey(
                "CN=김키누락(Kim)0001, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, OU=LicensedCA, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");
            string missingKeyDerPath = Path.Combine(missingKeyDir, "signCert.der");
            File.WriteAllBytes(missingKeyDerPath, validDer);

            var missingKeyReport = CertIntegrityDoctor.Diagnose(missingKeyDir);
            Assert.True(missingKeyReport.Anomalies.HasFlag(CertAnomalyFlags.MissingPrivateKey));
            Assert.True(missingKeyReport.AmbiguityFlags.HasFlag(RepairAmbiguityFlags.MissingOrAmbiguousKey));
            Assert.True(missingKeyReport.NeedsUserConfirmation);

            var blockedNoKey = CertIntegrityDoctor.RepairToStandardHierarchy(missingKeyDir, destRoot, missingKeyDerPath);
            Assert.False(blockedNoKey.IsSuccess);
            Assert.Contains("개인키", blockedNoKey.Message);

            var allowedNoKey = CertIntegrityDoctor.RepairToStandardHierarchy(
                missingKeyDir,
                destRoot,
                missingKeyDerPath,
                new RepairOptions { AllowMissingPrivateKey = true });
            Assert.True(allowedNoKey.IsSuccess);
            Assert.Single(allowedNoKey.CopiedFileNames);
            Assert.Contains("signCert.der", allowedNoKey.CopiedFileNames);

            // Case B: GPKI 개인(class2)은 kmCert/kmPri 누락 시 MissingKmPairForGpki 플래그 발생,
            // 반면 GPKI 기관(class1) _sig 단독 발급은 부분 누락이 아니면 정상 허용
            string gpkiNoKmDir = CreateSubDir("GpkiNoKm", "cn=오개인");
            var (gpkiPersDer, gpkiPersKey) = GenerateTestCertAndKey(
                "CN=오개인(Oh)0001, OU=people, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.1");
            File.WriteAllBytes(Path.Combine(gpkiNoKmDir, "signCert.der"), gpkiPersDer);
            File.WriteAllBytes(Path.Combine(gpkiNoKmDir, "signPri.key"), gpkiPersKey);
            var gpkiNoKmReport = CertIntegrityDoctor.Diagnose(gpkiNoKmDir);
            Assert.True(gpkiNoKmReport.Anomalies.HasFlag(CertAnomalyFlags.MissingKmPairForGpki));

            string gpkiClass1SigOnlyDir = CreateSubDir("GpkiClass1SigOnly");
            var (gpkiInstDer, gpkiInstKey) = GenerateTestCertAndKey(
                "CN=001기관단독001, OU=class1, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");
            string sigOnlyPath = Path.Combine(gpkiClass1SigOnlyDir, "001기관단독_sig.cer");
            File.WriteAllBytes(sigOnlyPath, gpkiInstDer);
            File.WriteAllBytes(Path.Combine(gpkiClass1SigOnlyDir, "001기관단독_sig.key"), gpkiInstKey);
            var gpkiClass1Report = CertIntegrityDoctor.Diagnose(gpkiClass1SigOnlyDir, sigOnlyPath);
            Assert.False(gpkiClass1Report.Anomalies.HasFlag(CertAnomalyFlags.MissingKmPairForGpki));

            // Case C: 0바이트 및 손상된 ASN.1 헤더 파일 진단 + 자동 이동 차단
            string zeroDir = CreateSubDir("CorruptZero");
            File.WriteAllBytes(Path.Combine(zeroDir, "signCert.der"), Array.Empty<byte>());
            var zeroReport = CertIntegrityDoctor.Diagnose(zeroDir);
            Assert.True(zeroReport.Anomalies.HasFlag(CertAnomalyFlags.ZeroByteFile));

            string badHeaderDir = CreateSubDir("CorruptHeader");
            byte[] badBytes = Enumerable.Repeat((byte)0x41, 48).ToArray();
            string badDerPath = Path.Combine(badHeaderDir, "signCert.der");
            File.WriteAllBytes(badDerPath, badBytes);
            File.WriteAllBytes(Path.Combine(badHeaderDir, "signPri.key"), gpkiInstKey);
            var badHeaderReport = CertIntegrityDoctor.Diagnose(badHeaderDir);
            Assert.True(badHeaderReport.Anomalies.HasFlag(CertAnomalyFlags.CorruptedAsn1Header));
            Assert.Equal(CertSystemType.Unknown, badHeaderReport.SystemType);

            var blockedCorrupt = CertIntegrityDoctor.RepairToStandardHierarchy(badHeaderDir, destRoot, badDerPath);
            Assert.False(blockedCorrupt.IsSuccess);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor.RepairBlocked]"));
        }

        [Fact]
        public void RepairToStandardHierarchy_SucceedsAndNormalizesNamesWithSha256Verification()
        {
            using var trace = new OidTraceCapture(_output);

            string srcDir = CreateSubDir("인증서백업", "cn=김공무원(Kim)0001");
            string destRoot = CreateSubDir("StandardDest");

            var (derBytes, keyBytes) = GenerateTestCertAndKey(
                "CN=김공무원(Kim)0001, OU=people, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.1");

            string srcDer = Path.Combine(srcDir, "signcert.der");
            string srcKey = Path.Combine(srcDir, "signpri.key");
            File.WriteAllBytes(srcDer, derBytes);
            File.WriteAllBytes(srcKey, keyBytes);

            var result = CertIntegrityDoctor.RepairToStandardHierarchy(srcDir, destRoot, srcDer, new RepairOptions
            {
                ConflictBackupRoot = CreateSubDir("ConflictBackups")
            });

            Assert.True(result.IsSuccess);
            Assert.True(result.Sha256Verified);
            Assert.Equal(2, result.RepairedFileCount);
            Assert.Contains("signCert.der", result.CopiedFileNames);
            Assert.Contains("signPri.key", result.CopiedFileNames);
            Assert.Contains("[ExactOidMap]", result.OidVerificationLog);
            Assert.Contains("SHA256검증=True", result.OidVerificationLog);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor.Repair]") && l.Contains("SHA256검증=True"));

            string expectedDer = Path.Combine(result.RepairedPath, "signCert.der");
            string expectedKey = Path.Combine(result.RepairedPath, "signPri.key");
            Assert.True(File.Exists(expectedDer));
            Assert.True(File.Exists(expectedKey));
            Assert.Equal(ComputeSha256(srcDer), ComputeSha256(expectedDer));
            Assert.Equal(ComputeSha256(srcKey), ComputeSha256(expectedKey));
        }

        [Fact]
        public void RepairToStandardHierarchy_BlocksAmbiguousSystemAndTierUntilUserOverrides()
        {
            using var trace = new OidTraceCapture(_output);

            string destRoot = CreateSubDir("AmbiguousDest");

            string gpkiTierAmbiguousDir = CreateSubDir("TempMixed", "GpkiNoTierHint");
            var (gpkiAmbDer, gpkiAmbKey) = GenerateTestCertAndKey(
                "CN=임시공용인증서, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.9.8.7");
            string gpkiAmbDerPath = Path.Combine(gpkiTierAmbiguousDir, "signCert.der");
            File.WriteAllBytes(gpkiAmbDerPath, gpkiAmbDer);
            File.WriteAllBytes(Path.Combine(gpkiTierAmbiguousDir, "signPri.key"), gpkiAmbKey);

            var blockedResult = CertIntegrityDoctor.RepairToStandardHierarchy(
                gpkiTierAmbiguousDir,
                destRoot,
                gpkiAmbDerPath,
                new RepairOptions());

            Assert.False(blockedResult.IsSuccess);
            Assert.Contains("등급", blockedResult.Message);
            Assert.Contains("OidPrefixMatch", blockedResult.OidVerificationLog);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor.RepairBlocked]"));

            var overrideResult = CertIntegrityDoctor.RepairToStandardHierarchy(
                gpkiTierAmbiguousDir,
                destRoot,
                gpkiAmbDerPath,
                new RepairOptions
                {
                    OverrideSystemType = CertSystemType.GPKI,
                    OverrideIsClass1 = true
                });

            Assert.True(overrideResult.IsSuccess);
            Assert.Contains(Path.Combine("GPKI", "Certificate", "class1"), overrideResult.RepairedPath);
            Assert.Contains("적용등급=class1(수동)", overrideResult.OidVerificationLog);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor.Repair]") && l.Contains("class1(수동)"));
        }

        [Fact]
        public void RepairToStandardHierarchy_SkipsIdenticalAndBackupsConflictingTargetFiles()
        {
            string srcDir = CreateSubDir("SourceBackup", "cn=이기관(기관용)");
            string destRoot = CreateSubDir("ConflictDest");
            string backupRoot = CreateSubDir("ConflictArchive");

            var (derBytes, keyBytes) = GenerateTestCertAndKey(
                "CN=001법제처001, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");

            string srcDer = Path.Combine(srcDir, "signCert.der");
            string srcKey = Path.Combine(srcDir, "signPri.key");
            File.WriteAllBytes(srcDer, derBytes);
            File.WriteAllBytes(srcKey, keyBytes);

            string subPath = CertIntegrityDoctor.PreviewCanonicalSubPath(srcDir, srcDer, null, null);
            string targetDir = Path.Combine(destRoot, subPath);
            Directory.CreateDirectory(targetDir);

            // Seed target with one identical file (signCert.der) and one conflicting file (signPri.key)
            File.WriteAllBytes(Path.Combine(targetDir, "signCert.der"), derBytes);
            var (_, otherKeyBytes) = GenerateTestCertAndKey(
                "CN=001법제처001, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");
            string targetKeyPath = Path.Combine(targetDir, "signPri.key");
            File.WriteAllBytes(targetKeyPath, otherKeyBytes);
            string originalConflictKeyHash = ComputeSha256(targetKeyPath);

            var preCheck = CertIntegrityDoctor.InspectDestinationConflicts(srcDir, targetDir, srcDer);
            Assert.True(preCheck.HasIdenticalFiles);
            Assert.True(preCheck.HasConflict);
            Assert.Contains("signPri.key", preCheck.ConflictingFileNames);

            var result = CertIntegrityDoctor.RepairToStandardHierarchy(srcDir, destRoot, srcDer, new RepairOptions
            {
                ConflictBackupRoot = backupRoot
            });

            Assert.True(result.IsSuccess);
            Assert.Equal(1, result.IdenticalSkippedCount);
            Assert.Equal(1, result.RepairedFileCount);
            Assert.Equal(1, result.ArchivedConflictCount);
            Assert.False(string.IsNullOrWhiteSpace(result.ConflictBackupDirectory));
            Assert.True(File.Exists(Path.Combine(result.ConflictBackupDirectory, "conflict_manifest.json")));

            string backedUpKey = Path.Combine(result.ConflictBackupDirectory, "signPri.key");
            Assert.True(File.Exists(backedUpKey));
            Assert.Equal(originalConflictKeyHash, ComputeSha256(backedUpKey));
            Assert.Equal(ComputeSha256(srcKey), ComputeSha256(targetKeyPath));
        }

        [Fact]
        public void RepairToStandardHierarchy_IsolatesOnlySelectedCertFilesInSharedFolder()
        {
            string sharedDir = CreateSubDir("Backup", "SharedClass1");
            string destRoot = CreateSubDir("SharedDest");

            var (derA, keyA) = GenerateTestCertAndKey(
                "CN=001기관A001, OU=class1, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");
            var (derB, keyB) = GenerateTestCertAndKey(
                "CN=002기관B002, OU=class1, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");

            string pathDerA = Path.Combine(sharedDir, "865기관A_sig.cer");
            File.WriteAllBytes(pathDerA, derA);
            File.WriteAllBytes(Path.Combine(sharedDir, "865기관A_sig.key"), keyA);
            File.WriteAllBytes(Path.Combine(sharedDir, "865기관A_env.cer"), derA);
            File.WriteAllBytes(Path.Combine(sharedDir, "865기관A_env.key"), keyA);

            string pathDerB = Path.Combine(sharedDir, "999기관B_sig.cer");
            File.WriteAllBytes(pathDerB, derB);
            File.WriteAllBytes(Path.Combine(sharedDir, "999기관B_sig.key"), keyB);

            var diagA = CertIntegrityDoctor.Diagnose(sharedDir, pathDerA);
            Assert.True(diagA.HasMultipleSiblingsInFolder);
            Assert.Contains("865기관A_sig.cer", diagA.PlannedRepairFileNames);
            Assert.DoesNotContain("999기관B_sig.cer", diagA.PlannedRepairFileNames);

            var repairA = CertIntegrityDoctor.RepairToStandardHierarchy(sharedDir, destRoot, pathDerA);
            Assert.True(repairA.IsSuccess);
            Assert.Contains("865기관A_sig.cer", repairA.CopiedFileNames);
            Assert.Contains("865기관A_sig.key", repairA.CopiedFileNames);
            Assert.Contains("865기관A_env.cer", repairA.CopiedFileNames);
            Assert.Contains("865기관A_env.key", repairA.CopiedFileNames);
            Assert.DoesNotContain("999기관B_sig.cer", repairA.CopiedFileNames);
            Assert.DoesNotContain("999기관B_sig.key", repairA.CopiedFileNames);
            Assert.True(File.Exists(pathDerB));
        }

        [Fact]
        public void RepairToStandardHierarchy_SameCanonicalPathIsSafeNoOp()
        {
            using var trace = new OidTraceCapture(_output);

            string destRoot = _sandboxRoot;
            string alreadyStdDir = CreateSubDir("NPKI", "yessign", "USER", "cn=홍길동(Hong)0001,ou=personal4IB,o=yessign,c=kr");

            var (derBytes, keyBytes) = GenerateTestCertAndKey(
                "CN=홍길동(Hong)0001, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, OU=LicensedCA, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");

            string derPath = Path.Combine(alreadyStdDir, "signCert.der");
            File.WriteAllBytes(derPath, derBytes);
            File.WriteAllBytes(Path.Combine(alreadyStdDir, "signPri.key"), keyBytes);

            var result = CertIntegrityDoctor.RepairToStandardHierarchy(alreadyStdDir, destRoot, derPath);
            Assert.True(result.IsSuccess);
            Assert.True(result.Sha256Verified);
            Assert.Equal(0, result.RepairedFileCount);
            Assert.Contains("이미 표준 계층 구조", result.Message);
            Assert.Contains("동일경로유지", result.OidVerificationLog);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor.Repair]") && l.Contains("동일경로유지"));
        }

        [Fact]
        public void PreviewCanonicalSubPath_ClampsLongGpkiAndNpkiLeafNamesSafely()
        {
            string longGpkiDir = CreateSubDir("LongGpki");
            string longCnGpki = string.Concat(Enumerable.Repeat("아주긴행정기관전자관인명칭", 10));
            var (gpkiDer, gpkiKey) = GenerateTestCertAndKey(
                $"CN={longCnGpki}, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");
            string gpkiDerPath = Path.Combine(longGpkiDir, "signCert.der");
            File.WriteAllBytes(gpkiDerPath, gpkiDer);
            File.WriteAllBytes(Path.Combine(longGpkiDir, "signPri.key"), gpkiKey);

            string gpkiSub = CertIntegrityDoctor.PreviewCanonicalSubPath(longGpkiDir, gpkiDerPath, null, null);
            string gpkiLeaf = Path.GetFileName(gpkiSub);
            Assert.StartsWith(Path.Combine("GPKI", "Certificate", "class1"), gpkiSub);
            Assert.True(gpkiLeaf.Length <= 96);
            Assert.Matches("_[0-9a-f]{6}$", gpkiLeaf);

            string longNpkiDir = CreateSubDir("LongNpki");
            string longCnNpki = string.Concat(Enumerable.Repeat("아주긴공동인증서사용자", 12));
            var (npkiDer, npkiKey) = GenerateTestCertAndKey(
                $"CN={longCnNpki}, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, OU=LicensedCA, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");
            string npkiDerPath = Path.Combine(longNpkiDir, "signCert.der");
            File.WriteAllBytes(npkiDerPath, npkiDer);
            File.WriteAllBytes(Path.Combine(longNpkiDir, "signPri.key"), npkiKey);

            string npkiSub = CertIntegrityDoctor.PreviewCanonicalSubPath(longNpkiDir, npkiDerPath, null, null);
            string npkiLeaf = Path.GetFileName(npkiSub);
            Assert.StartsWith(Path.Combine("NPKI", "yessign", "USER"), npkiSub);
            Assert.True(npkiLeaf.Length <= 110);
            Assert.Matches("_[0-9a-f]{6}$", npkiLeaf);
        }

        [Fact]
        public void SafetyTrashManager_QuarantinesNonStandardSourceAndRestoresToOriginalCustomDirectory()
        {
            string customSourceDir = CreateSubDir("MyCustomCerts", "cn=박서명(Park)0001");
            string trashRoot = CreateSubDir("IsolatedTrash");

            var (derBytes, keyBytes) = GenerateTestCertAndKey(
                "CN=박서명(Park)0001, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, OU=LicensedCA, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");

            string derPath = Path.Combine(customSourceDir, "signCert.der");
            string keyPath = Path.Combine(customSourceDir, "signPri.key");
            File.WriteAllBytes(derPath, derBytes);
            File.WriteAllBytes(keyPath, keyBytes);
            string origHash = ComputeSha256(derPath);

            var trashMgr = new SafetyTrashManager(trashRoot);
            var moveResult = trashMgr.MoveBatchToTrash(new[]
            {
                new TrashMoveRequest
                {
                    DirectoryPath = customSourceDir,
                    DerFilePath = derPath,
                    KeyFilePath = keyPath,
                    CommonName = "박서명",
                    Category = "NPKI",
                    DeleteReason = "정위치 복구 후 원본 비표준 파일 정리"
                }
            });

            Assert.True(moveResult.IsSuccess);
            Assert.Single(moveResult.Items);
            Assert.False(File.Exists(derPath));

            var restoreResult = trashMgr.RestoreDetailed(moveResult.Items[0].Id);
            Assert.True(restoreResult.IsSuccess);
            Assert.True(File.Exists(derPath));
            Assert.Equal(origHash, ComputeSha256(derPath));
        }

        [Fact]
        public void SafetyTrashManager_SharedFolderFileIsolation_QuarantinesTargetAndPreservesSibling()
        {
            string sharedDir = CreateSubDir("Backup", "SharedNonStd");
            string trashRoot = CreateSubDir("IsolatedSharedTrash");

            var (derA, keyA) = GenerateTestCertAndKey(
                "CN=001격리대상001, OU=class1, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");
            var (derB, keyB) = GenerateTestCertAndKey(
                "CN=002보존대상002, OU=class1, OU=GPKI, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.2");

            string derPathA = Path.Combine(sharedDir, "865격리_sig.cer");
            string keyPathA = Path.Combine(sharedDir, "865격리_sig.key");
            string envDerA = Path.Combine(sharedDir, "865격리_env.cer");
            string envKeyA = Path.Combine(sharedDir, "865격리_env.key");
            File.WriteAllBytes(derPathA, derA);
            File.WriteAllBytes(keyPathA, keyA);
            File.WriteAllBytes(envDerA, derA);
            File.WriteAllBytes(envKeyA, keyA);

            string derPathB = Path.Combine(sharedDir, "999보존_sig.cer");
            string keyPathB = Path.Combine(sharedDir, "999보존_sig.key");
            File.WriteAllBytes(derPathB, derB);
            File.WriteAllBytes(keyPathB, keyB);

            string origHashA = ComputeSha256(derPathA);
            string origHashB = ComputeSha256(derPathB);

            var trashMgr = new SafetyTrashManager(trashRoot);
            var moveResult = trashMgr.MoveBatchToTrash(new[]
            {
                new TrashMoveRequest
                {
                    DirectoryPath = sharedDir,
                    DerFilePath = derPathA,
                    KeyFilePath = keyPathA,
                    CommonName = "001격리대상001",
                    Category = "GPKI",
                    DeleteReason = "공유 폴더 비표준 원본 정리"
                }
            });

            Assert.True(moveResult.IsSuccess);
            Assert.Single(moveResult.Items);
            Assert.Equal("IsolatedFileSet", moveResult.Items[0].IsolationMode);
            Assert.False(File.Exists(derPathA));
            Assert.False(File.Exists(keyPathA));
            Assert.True(File.Exists(derPathB));
            Assert.True(File.Exists(keyPathB));
            Assert.Equal(origHashB, ComputeSha256(derPathB));

            var restoreResult = trashMgr.RestoreDetailed(moveResult.Items[0].Id);
            Assert.True(restoreResult.IsSuccess);
            Assert.True(File.Exists(derPathA));
            Assert.True(File.Exists(keyPathA));
            Assert.Equal(origHashA, ComputeSha256(derPathA));
        }

        [Fact]
        public void KCertAsn1Reader_RoundtripsMultibyteOids_AndHandlesTruncatedDerSafely()
        {
            var oids = new[]
            {
                "1.2.410.200005.1.1.1",
                "1.2.410.100001.2.2.2",
                "1.2.410.200004.5.4.1.200",
                "1.2.840.113549.1.1.11",
                "1.3.6.1.4.1.99999.42"
            };

            foreach (var oid in oids)
            {
                byte[] content = KCertAsn1Reader.EncodeOid(oid);
                Assert.True(content.Length >= 2);
                byte[] tlv = new byte[2 + content.Length];
                tlv[0] = Asn1Tags.ObjectIdentifier;
                tlv[1] = (byte)content.Length;
                Buffer.BlockCopy(content, 0, tlv, 2, content.Length);

                var extracted = KCertAsn1Reader.ExtractAllOids(tlv);
                Assert.Single(extracted);
                Assert.Equal(oid, extracted[0]);
            }

            Assert.Empty(KCertAsn1Reader.EncodeOid(string.Empty));
            Assert.Empty(KCertAsn1Reader.EncodeOid("1"));
            Assert.Empty(KCertAsn1Reader.ExtractAllOids(new byte[] { 0x06, 0x50, 0x2A, 0x83 }));
        }

        [Fact]
        public void KoreanCertPolicyOids_LookupPolicyByOid_And_MultiCaDnInference_EmitVerificationLogs()
        {
            using var trace = new OidTraceCapture(_output);

            var exactEpki = KoreanCertPolicyOids.LookupPolicyByOid("1.2.410.200005.2.1.2");
            Assert.NotNull(exactEpki);
            Assert.Equal(CertSystemType.EPKI, exactEpki!.SystemType);
            Assert.Equal("ExactOidMap", exactEpki.DetectionStage);
            Assert.Contains("[ExactOidMap]", exactEpki.VerificationLog);

            var prefixMpki = KoreanCertPolicyOids.LookupPolicyByOid("1.2.410.100003.99.1");
            Assert.NotNull(prefixMpki);
            Assert.Equal(CertSystemType.GPKI, prefixMpki!.SystemType);
            Assert.Equal("OidPrefixMatch", prefixMpki.DetectionStage);
            Assert.Contains("GPKI(MPKI)", prefixMpki.VerificationLog);

            Assert.Null(KoreanCertPolicyOids.LookupPolicyByOid(null));
            Assert.Null(KoreanCertPolicyOids.LookupPolicyByOid("1.3.6.1.4.1.99999.1"));
            Assert.Contains("[Unverified]", KoreanCertPolicyOids.FormatOidVerificationSummary(null));

            var dnCases = new (string IssuerDn, CertSystemType ExpectedSys, string StageToken)[]
            {
                ("CN=EPKI Sub CA, O=Korea Education, C=KR", CertSystemType.EPKI, "EPKI"),
                ("CN=MPKI Sub CA, O=국방전자서명인증센터, C=KR", CertSystemType.GPKI, "MPKI"),
                ("CN=KICA CA, O=KICA, C=KR", CertSystemType.NPKI, "KICA"),
                ("CN=CrossCert CA, O=CrossCert, C=KR", CertSystemType.NPKI, "CrossCert"),
                ("CN=TradeSign CA, O=TradeSign, C=KR", CertSystemType.NPKI, "TradeSign")
            };

            foreach (var tc in dnCases)
            {
                var (bytes, _) = GenerateTestCertAndKey("CN=테스트사용자, O=Korea, C=KR", tc.IssuerDn);
                using var cert = new X509Certificate2(bytes);
                var policy = KoreanCertPolicyOids.LookupPolicy(cert);
                Assert.Equal(tc.ExpectedSys, policy.SystemType);
                Assert.Equal("DnKeywordInference", policy.DetectionStage);
                Assert.Contains("[DnKeywordInference]", policy.VerificationLog);
                Assert.Contains(tc.StageToken, policy.VerificationLog);
            }

            Assert.True(trace.Lines.Count(l => l.Contains("[KCert.OID]") && l.Contains("[DnKeywordInference]")) >= dnCases.Length);
        }

        [Fact]
        public void Diagnose_DetectsOrphanedKeyWithoutDer_And_NormalizesFullGpkiFourFileCaseSet()
        {
            using var trace = new OidTraceCapture(_output);
            string destRoot = CreateSubDir("DestRoot");

            // 1. 개인키만 존재하고 공개키(.der/.cer) 누락 ➔ OrphanedKeyWithoutDer
            string orphanDir = CreateSubDir("OrphanKeyFolder");
            var (_, orphanKeyBytes) = GenerateTestCertAndKey(
                "CN=김고아, O=yessign, C=KR",
                "CN=yessignCA, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");
            File.WriteAllBytes(Path.Combine(orphanDir, "signPri.key"), orphanKeyBytes);

            var orphanReport = CertIntegrityDoctor.Diagnose(orphanDir);
            Assert.True(orphanReport.Anomalies.HasFlag(CertAnomalyFlags.OrphanedKeyWithoutDer));
            Assert.False(orphanReport.HasPrivateKey);
            Assert.True(orphanReport.NeedsUserConfirmation);

            var blockedOrphan = CertIntegrityDoctor.RepairToStandardHierarchy(orphanDir, destRoot);
            Assert.False(blockedOrphan.IsSuccess);

            // 2. GPKI 백업 폴더 내 소문자 4종 파일(signcert/signpri/kmcert/kmpri) 표준 대소문자 복구 및 해시 검증
            string backupFourDir = CreateSubDir("GPKI", "BACKUP", "cn=박공무원(Park)0001");
            var (signDer, signKey) = GenerateTestCertAndKey(
                "CN=박공무원(Park)0001, OU=people, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.1");
            var (kmDer, kmKey) = GenerateTestCertAndKey(
                "CN=박공무원(Park)0001, OU=people, O=Government of Korea, C=KR",
                "CN=CA134040001, OU=GPKI, O=Government of Korea, C=KR",
                "1.2.410.100001.2.2.1");

            string srcSignDer = Path.Combine(backupFourDir, "signcert.der");
            string srcSignKey = Path.Combine(backupFourDir, "signpri.key");
            string srcKmDer = Path.Combine(backupFourDir, "kmcert.der");
            string srcKmKey = Path.Combine(backupFourDir, "kmpri.key");
            File.WriteAllBytes(srcSignDer, signDer);
            File.WriteAllBytes(srcSignKey, signKey);
            File.WriteAllBytes(srcKmDer, kmDer);
            File.WriteAllBytes(srcKmKey, kmKey);

            var diagFour = CertIntegrityDoctor.Diagnose(backupFourDir, srcSignDer);
            Assert.False(diagFour.Anomalies.HasFlag(CertAnomalyFlags.MissingKmPairForGpki));
            Assert.True(diagFour.Anomalies.HasFlag(CertAnomalyFlags.NestedFolderError));

            var repairFour = CertIntegrityDoctor.RepairToStandardHierarchy(backupFourDir, destRoot, srcSignDer);
            Assert.True(repairFour.IsSuccess);
            Assert.True(repairFour.Sha256Verified);
            Assert.Equal(4, repairFour.RepairedFileCount);
            Assert.Contains("signCert.der", repairFour.CopiedFileNames);
            Assert.Contains("signPri.key", repairFour.CopiedFileNames);
            Assert.Contains("kmCert.der", repairFour.CopiedFileNames);
            Assert.Contains("kmPri.key", repairFour.CopiedFileNames);
            Assert.Equal(ComputeSha256(srcKmDer), ComputeSha256(Path.Combine(repairFour.RepairedPath, "kmCert.der")));
            Assert.Equal(ComputeSha256(srcKmKey), ComputeSha256(Path.Combine(repairFour.RepairedPath, "kmPri.key")));
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor.Repair]") && l.Contains("복사=4"));
        }

        [Fact]
        public void CertLocationScanner_ValidateCertificatePath_EnforcesSystemDriveNpki_LocalLowGpki_AndTempUserBoundary()
        {
            var cRootNpki = CertLocationScanner.ValidateCertificatePath(
                @"C:\NPKI\yessign\USER\cn=홍길동",
                CertSystemType.NPKI,
                isInstitutional: false,
                isExplicitPersonal: true,
                isSystemCa: false,
                isRemovableMedia: false);
            Assert.False(cRootNpki.IsValid);
            Assert.Equal(CertLocationScanner.CertPathIssueKind.SystemFolderMismatch, cRootNpki.IssueKind);

            var localLowGpki = CertLocationScanner.ValidateCertificatePath(
                @"C:\Users\Admin\AppData\LocalLow\GPKI\Certificate\class2\cn=박공무원",
                CertSystemType.GPKI,
                isInstitutional: false,
                isExplicitPersonal: true,
                isSystemCa: false,
                isRemovableMedia: false);
            Assert.False(localLowGpki.IsValid);
            Assert.Equal(CertLocationScanner.CertPathIssueKind.LocalLowGpki, localLowGpki.IssueKind);

            // TempUser 계정은 TEMP 비표준 경로로 오탐되면 안 됨
            var tempUserValid = CertLocationScanner.ValidateCertificatePath(
                @"C:\Users\TempUser\AppData\LocalLow\NPKI\yessign\USER\cn=홍길동",
                CertSystemType.NPKI,
                isInstitutional: false,
                isExplicitPersonal: true,
                isSystemCa: false,
                isRemovableMedia: false);
            Assert.True(tempUserValid.IsValid);

            var usbNpkiValid = CertLocationScanner.ValidateCertificatePath(
                @"E:\NPKI\yessign\USER\cn=홍길동",
                CertSystemType.NPKI,
                isInstitutional: false,
                isExplicitPersonal: true,
                isSystemCa: false,
                isRemovableMedia: true);
            Assert.True(usbNpkiValid.IsValid);

            var stdGpkiClass1 = CertLocationScanner.ValidateCertificatePath(
                @"C:\GPKI\Certificate\class1\cn=001행정기관001",
                CertSystemType.GPKI,
                isInstitutional: true,
                isExplicitPersonal: false,
                isSystemCa: false,
                isRemovableMedia: false);
            Assert.True(stdGpkiClass1.IsValid);
        }

        [Fact]
        public void RepairToStandardHierarchy_UnknownSystemOverride_BranchesBetweenNpkiDirectAndEpkiTierGate()
        {
            using var trace = new OidTraceCapture(_output);

            string unknownDir = CreateSubDir("CustomDir", "SampleLeaf");
            string destRoot = CreateSubDir("OverrideDest");

            // X.509 파서가 거부하는 비표준 더미 DER + 유효 개인키로 SystemType == Unknown 상황 재현
            var (_, validKey) = GenerateTestCertAndKey(
                "CN=김사용자, O=CustomOrg, C=KR",
                "CN=CustomCA, O=CustomOrg, C=KR");
            string derPath = Path.Combine(unknownDir, "signCert.der");
            File.WriteAllBytes(derPath, Enumerable.Repeat((byte)0x41, 48).ToArray());
            File.WriteAllBytes(Path.Combine(unknownDir, "signPri.key"), validKey);

            // 1. EPKI 지정 시 class1/class2 미확정이면 등급 게이트에 의해 차단
            var epkiNoTier = CertIntegrityDoctor.RepairToStandardHierarchy(
                unknownDir,
                destRoot,
                derPath,
                new RepairOptions { OverrideSystemType = CertSystemType.EPKI });
            Assert.False(epkiNoTier.IsSuccess);
            Assert.Contains("등급", epkiNoTier.Message);
            Assert.Contains(trace.Lines, l => l.Contains("[KCert.Doctor.RepairBlocked]") && l.Contains("EPKI(수동지정)"));

            // 2. EPKI + class2(OverrideIsClass1 = false) 지정 시 정상 복구
            var epkiWithTier = CertIntegrityDoctor.RepairToStandardHierarchy(
                unknownDir,
                destRoot,
                derPath,
                new RepairOptions
                {
                    OverrideSystemType = CertSystemType.EPKI,
                    OverrideIsClass1 = false
                });
            Assert.True(epkiWithTier.IsSuccess);
            Assert.Contains(Path.Combine("EPKI", "Certificate", "class2"), epkiWithTier.RepairedPath);
            Assert.Contains("적용등급=class2(수동)", epkiWithTier.OidVerificationLog);

            // 3. NPKI 지정 시 class1/class2 구분 없이 즉시 복구 성공
            var npkiDirect = CertIntegrityDoctor.RepairToStandardHierarchy(
                unknownDir,
                destRoot,
                derPath,
                new RepairOptions { OverrideSystemType = CertSystemType.NPKI });
            Assert.True(npkiDirect.IsSuccess);
            Assert.Contains(Path.Combine("NPKI", "yessign", "USER"), npkiDirect.RepairedPath);
            Assert.Contains("적용체계=NPKI(수동지정)", npkiDirect.OidVerificationLog);
            Assert.StartsWith("tr-", npkiDirect.TraceId);
        }

        [Fact]
        public void RepairToStandardHierarchy_EmitsPhase2AndPhase3TraceIds_OnConflictMergeAndIdenticalSkip()
        {
            using var trace = new OidTraceCapture(_output);

            string srcDir = CreateSubDir("BackupCopy", "cn=정추적(Jung)0001");
            string destRoot = CreateSubDir("TraceDestRoot");
            string backupRoot = CreateSubDir("TraceConflictBackups");

            var (derBytes, keyBytes) = GenerateTestCertAndKey(
                "CN=정추적(Jung)0001, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");

            File.WriteAllBytes(Path.Combine(srcDir, "signCert.der"), derBytes);
            File.WriteAllBytes(Path.Combine(srcDir, "signPri.key"), keyBytes);

            string stdDir = Path.Combine(destRoot, "NPKI", "yessign", "USER", "cn=정추적(Jung)0001");
            Directory.CreateDirectory(stdDir);
            // signCert.der는 동일 파일(동일 생략), signPri.key는 다른 바이트(충돌 백업 병합)
            File.WriteAllBytes(Path.Combine(stdDir, "signCert.der"), derBytes);
            File.WriteAllBytes(Path.Combine(stdDir, "signPri.key"), Enumerable.Repeat((byte)0x55, keyBytes.Length).ToArray());

            var res = CertIntegrityDoctor.RepairToStandardHierarchy(
                srcDir,
                destRoot,
                Path.Combine(srcDir, "signCert.der"),
                new RepairOptions { ConflictBackupRoot = backupRoot });

            Assert.True(res.IsSuccess);
            Assert.True(res.Sha256Verified);
            Assert.StartsWith("tr-", res.TraceId);
            Assert.Equal(1, res.IdenticalSkippedCount);
            Assert.Equal(1, res.ArchivedConflictCount);
            Assert.Equal(1, res.RepairedFileCount);
            Assert.Contains($"[Trace={res.TraceId}]", res.OidVerificationLog);
            Assert.Contains(trace.Lines, l => l.Contains($"[KCert.Doctor][{res.TraceId}]"));
            Assert.Contains(trace.Lines, l => l.Contains($"[KCert.Doctor.RepairStart][{res.TraceId}]"));
            Assert.Contains(trace.Lines, l => l.Contains($"[KCert.Doctor.Phase2][{res.TraceId}]") && l.Contains("동일생략=signCert.der"));
            Assert.Contains(trace.Lines, l => l.Contains($"[KCert.Doctor.Phase2][{res.TraceId}]") && l.Contains("충돌백업=signPri.key"));
            Assert.Contains(trace.Lines, l => l.Contains($"[KCert.Doctor.Phase3][{res.TraceId}]") && l.Contains("복사+SHA256검증완료=signPri.key"));
            Assert.Contains(trace.Lines, l => l.Contains($"[KCert.Doctor.Repair][{res.TraceId}]"));
        }

        [Fact]
        public void KCertParser_Parse_EmitsPairCheckTraceOnMissingKey_And_ErrorTraceOnMalformedDer()
        {
            using var trace = new OidTraceCapture(_output);

            string missingKeyDir = CreateSubDir("NPKI", "yessign", "USER", "cn=오누락(Oh)0001");
            var (derBytes, _) = GenerateTestCertAndKey(
                "CN=오누락(Oh)0001, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");
            string validDerPath = Path.Combine(missingKeyDir, "signCert.der");
            File.WriteAllBytes(validDerPath, derBytes);

            var parsedWithoutKey = KCertParser.Parse(validDerPath);
            Assert.NotNull(parsedWithoutKey);
            Assert.False(parsedWithoutKey!.IsPairIntegrityValid);
            Assert.Contains(trace.Lines, l =>
                l.Contains("[KCert.Parser.PairCheck]") &&
                l.Contains("파일=signCert.der") &&
                l.Contains("키존재=False"));

            string malformedDir = CreateSubDir("MalformedCert");
            string malformedDerPath = Path.Combine(malformedDir, "signCert.der");
            File.WriteAllBytes(malformedDerPath, Enumerable.Repeat((byte)0x30, 64).ToArray());

            var parsedMalformed = KCertParser.Parse(malformedDerPath);
            Assert.Null(parsedMalformed);
            Assert.Contains(trace.Lines, l =>
                l.Contains("[KCert.Parser.Error]") &&
                l.Contains(malformedDerPath));
        }

        [Fact]
        public void KoreanCertPolicyOids_LookupPolicy_EmitsSerialAndExtractedCount_InVerificationLog()
        {
            using var trace = new OidTraceCapture(_output);

            var (derBytes, _) = GenerateTestCertAndKey(
                "CN=김시리얼(Kim)0002, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, O=yessign, C=KR",
                "1.2.410.200005.1.1.4",
                "1.2.410.200005.1.1.1");
            using var cert = new X509Certificate2(derBytes);

            var policy = KoreanCertPolicyOids.LookupPolicy(cert);

            Assert.Equal(CertSystemType.NPKI, policy.SystemType);
            Assert.Equal("ExactOidMap", policy.DetectionStage);
            Assert.Equal(2, policy.ExtractedOids.Count);
            Assert.Contains("추출수=2", policy.VerificationLog);
            Assert.Contains("1.2.410.200005.1.1.4", policy.VerificationLog);
            Assert.Contains("1.2.410.200005.1.1.1", policy.VerificationLog);
            Assert.Contains(trace.Lines, l =>
                l.Contains("[KCert.OID]") &&
                l.Contains("추출수=2") &&
                l.Contains($"| Serial={cert.SerialNumber}"));
        }

        [Fact]
        public void RepairToStandardHierarchy_AllowMissingPrivateKeyFalse_BlocksWithTraceId_And_SamePathEmitsTrace()
        {
            using var trace = new OidTraceCapture(_output);

            string missingKeySrc = CreateSubDir("BackupCopy", "cn=박키누락(Park)0003");
            string destRoot = CreateSubDir("GateDestRoot");
            var (derBytes, keyBytes) = GenerateTestCertAndKey(
                "CN=박키누락(Park)0003, OU=personal4IB, O=yessign, C=KR",
                "CN=yessignCA Class 1, O=yessign, C=KR",
                "1.2.410.200005.1.1.1");
            File.WriteAllBytes(Path.Combine(missingKeySrc, "signCert.der"), derBytes);

            var blockedResult = CertIntegrityDoctor.RepairToStandardHierarchy(
                missingKeySrc,
                destRoot,
                Path.Combine(missingKeySrc, "signCert.der"),
                new RepairOptions { AllowMissingPrivateKey = false });

            Assert.False(blockedResult.IsSuccess);
            Assert.StartsWith("tr-", blockedResult.TraceId);
            Assert.Contains("개인키", blockedResult.Message);
            Assert.Contains(trace.Lines, l =>
                l.Contains($"[KCert.Doctor.RepairBlocked][{blockedResult.TraceId}]") &&
                l.Contains("사유=MissingOrAmbiguousKey"));

            // 이미 표준 계층에 위치한 인증서는 동일경로유지 로그와 함께 무손실 완료
            string stdRoot = CreateSubDir("AlreadyStdRoot");
            string stdCertDir = Path.Combine(stdRoot, "NPKI", "yessign", "USER", "cn=박키누락(Park)0003");
            Directory.CreateDirectory(stdCertDir);
            File.WriteAllBytes(Path.Combine(stdCertDir, "signCert.der"), derBytes);
            File.WriteAllBytes(Path.Combine(stdCertDir, "signPri.key"), keyBytes);

            var samePathResult = CertIntegrityDoctor.RepairToStandardHierarchy(
                stdCertDir,
                stdRoot,
                Path.Combine(stdCertDir, "signCert.der"));

            Assert.True(samePathResult.IsSuccess);
            Assert.True(samePathResult.Sha256Verified);
            Assert.Equal(0, samePathResult.RepairedFileCount);
            Assert.StartsWith("tr-", samePathResult.TraceId);
            Assert.Contains("동일경로유지(SHA256검증=True)", samePathResult.OidVerificationLog);
            Assert.Contains(trace.Lines, l =>
                l.Contains($"[KCert.Doctor.Repair][{samePathResult.TraceId}]") &&
                l.Contains("동일경로유지(SHA256검증=True)"));
        }

        [Fact]
        public void Diagnose_NonExistentFolder_ReturnsTraceIdAndAnomalyReport()
        {
            string nonExistent = Path.Combine(_sandboxRoot, "DoesNotExist_CertDir");

            var report = CertIntegrityDoctor.Diagnose(nonExistent);

            Assert.StartsWith("tr-", report.TraceId);
            Assert.False(report.IsHealthy);
            Assert.True(report.Anomalies.HasFlag(CertAnomalyFlags.ZeroByteFile));
            Assert.Contains(report.DetailedIssues, msg => msg.Contains("존재하지 않습니다"));
        }
    }
}
