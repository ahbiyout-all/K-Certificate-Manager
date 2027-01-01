using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace KCert.Core.Parser
{
    /// <summary>
    /// 대한민국 공인/공동/행정(GPKI)/교육(EPKI)/국방(MPKI) 인증서 원클릭 고속 파서 엔진
    /// </summary>
    public static class KCertParser
    {
        private static readonly string[] CertCandidates = { "signCert.der", "SignCert.der", "signcert.der", "sigCert.der", "SigCert.der", "sigcert.der", "envCert.der", "user.der", "signCert.cer", "sigCert.cer", "SignCert.cer", "UserCert.der" };

        /// <summary>
        /// signCert.der 파일 또는 인증서 디렉터리 경로를 입력받아 풍부한 메타데이터를 추출합니다.
        /// </summary>
        /// <param name="path">인증서 DER 파일 경로 또는 인증서 폴더 경로</param>
        public static KCertMetadata? Parse(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            string derPath = string.Empty;
            string dirPath = string.Empty;

            if (Directory.Exists(path))
            {
                dirPath = path;

                // 1. 표준 파일명 우선 순위 검사
                foreach (var candidate in CertCandidates)
                {
                    var testPath = Path.Combine(dirPath, candidate);
                    if (File.Exists(testPath))
                    {
                        derPath = testPath;
                        break;
                    }
                }

                // 2. 표준 파일명이 없으면 폴더 내 임의의 .der 또는 .cer 검색 (kmCert 제외)
                if (string.IsNullOrEmpty(derPath))
                {
                    try
                    {
                        var derFiles = Directory.GetFiles(dirPath, "*.der");
                        var cerFiles = Directory.GetFiles(dirPath, "*.cer");
                        var all = derFiles.Concat(cerFiles).ToArray();
                        derPath = all.FirstOrDefault(f => {
                            var fn = Path.GetFileName(f).ToLowerInvariant();
                            return !fn.StartsWith("km") && !fn.StartsWith("env") &&
                                   !fn.Contains("_km.") && !fn.Contains("_env.") &&
                                   !fn.Contains("kmcert") && !fn.Contains("envcert") &&
                                   !fn.StartsWith("root") && !Regex.IsMatch(fn, @"^ca(?:\d|[._-]|cert|$)") && !fn.StartsWith("crl");
                        }) ?? all.FirstOrDefault() ?? string.Empty;
                    }
                    catch
                    {
                        // 디렉터리 접근 오류 시 무시
                    }
                }
            }
            else if (File.Exists(path))
            {
                derPath = path;
                dirPath = Path.GetDirectoryName(derPath) ?? string.Empty;
            }
            else
            {
                return null;
            }

            if (string.IsNullOrEmpty(derPath) || !File.Exists(derPath)) return null;

            try
            {
                // 보안 검증: 비정상 대용량 파일(512KB 초과)로 인한 메모리 고갈(DoS) 방지
                var derFileInfo = new FileInfo(derPath);
                if (derFileInfo.Length <= 0 || derFileInfo.Length > 512 * 1024)
                {
                    return null;
                }

                var derBytes = File.ReadAllBytes(derPath);
                using var cert = new X509Certificate2(derBytes);

                // Windows OEM, Windows Phone, Microsoft 내부 테스트/OS 시스템 인증서 원천 제외
                var issuerUpper = (cert.Issuer ?? "").ToUpperInvariant();
                var subjectUpper = (cert.Subject ?? "").ToUpperInvariant();
                if (issuerUpper.Contains("WINDOWS OEM") || issuerUpper.Contains("WINDOWS PHONE") ||
                    subjectUpper.Contains("WINDOWS OEM") || subjectUpper.Contains("WINDOWS PHONE") ||
                    issuerUpper.Contains("OEM TEST") || subjectUpper.Contains("OEM TEST") ||
                    subjectUpper.Contains("TEST ONLY") || issuerUpper.Contains("TEST ONLY") ||
                    issuerUpper.Contains("MICROSOFT TESTING") || issuerUpper.Contains("WINDOWS KITS") ||
                    subjectUpper.Contains("MICROSOFT TESTING"))
                {
                    return null;
                }

                // 개인키 탐색 (다중 인증서 혼재 class1 폴더 스템 매칭 우선)
                string keyPath = Discovery.CertLocationScanner.FindMatchingPrivateKey(derPath);

                bool hasKey = !string.IsNullOrEmpty(keyPath) && File.Exists(keyPath);

                var (status, daysLeft) = CertPairValidator.EvaluateValidity(cert.NotBefore, cert.NotAfter);
                var (isPairValid, pairReason) = hasKey 
                    ? CertPairValidator.ValidatePair(derPath, keyPath) 
                    : (false, "개인키(signPri.key) 누락");

                if (!isPairValid)
                {
                    System.Diagnostics.Trace.WriteLine($"[KCert.Parser.PairCheck] 파일={Path.GetFileName(derPath)}, 키존재={hasKey}, 사유={pairReason}");
                }

                var policyInfo = KoreanCertPolicyOids.LookupPolicy(cert);

                // 경로 기반 체계 보정: OID/발급기관으로 체계를 식별하지 못한(Unknown) 경우에만 폴더/파일명 단서를 폴백으로 사용
                // (잘못된 폴더 예: NPKI 폴더에 들어있는 GPKI 인증서, GPKI 폴더에 들어있는 NPKI 인증서의 실제 체계를 보존해 위치 오류 감지)
                var normalizedPath = (dirPath + " " + derPath).Replace('/', '\\');
                if (policyInfo.SystemType == CertSystemType.Unknown)
                {
                    if (Regex.IsMatch(normalizedPath, @"(?:^|[\\\s])GPKI(?:$|[\\\s])", RegexOptions.IgnoreCase))
                    {
                        policyInfo = policyInfo with
                        {
                            SystemType = CertSystemType.GPKI,
                            UsageDescription = policyInfo.UsageDescription.Contains("공무원") || policyInfo.UsageDescription.Contains("기관") ? policyInfo.UsageDescription : "행정전자서명 (GPKI)",
                            DetectionStage = "PathFallback",
                            VerificationLog = $"{policyInfo.VerificationLog} -> [PathFallback] 경로(GPKI) 기준 보정"
                        };
                    }
                    else if (Regex.IsMatch(normalizedPath, @"(?:^|[\\\s])EPKI(?:$|[\\\s])", RegexOptions.IgnoreCase))
                    {
                        policyInfo = policyInfo with
                        {
                            SystemType = CertSystemType.EPKI,
                            UsageDescription = policyInfo.UsageDescription.Contains("교원") || policyInfo.UsageDescription.Contains("교육") ? policyInfo.UsageDescription : "교육부 전자서명용 (나이스/에듀파인)",
                            DetectionStage = "PathFallback",
                            VerificationLog = $"{policyInfo.VerificationLog} -> [PathFallback] 경로(EPKI) 기준 보정"
                        };
                    }
                    else if (Regex.IsMatch(normalizedPath, @"(?:^|[\\\s])MPKI(?:$|[\\\s])", RegexOptions.IgnoreCase))
                    {
                        policyInfo = policyInfo with
                        {
                            SystemType = CertSystemType.GPKI,
                            UsageDescription = "국방전자서명 군인/군기관용",
                            DetectionStage = "PathFallback",
                            VerificationLog = $"{policyInfo.VerificationLog} -> [PathFallback] 경로(MPKI->GPKI) 기준 보정"
                        };
                    }
                    else
                    {
                        // OID도 없고 한국 CA 발급자도 아닌 경우, 폴더명이나 Issuer/Subject에 한국 공인인증 키워드가 없으면 제외
                        bool isKoreanFolder = Regex.IsMatch(normalizedPath, @"(?:^|[\\\s])(NPKI|GPKI|EPKI)(?:$|[\\\s])", RegexOptions.IgnoreCase) ||
                                              normalizedPath.Contains("공인인증", StringComparison.OrdinalIgnoreCase) ||
                                              normalizedPath.Contains("인증서", StringComparison.OrdinalIgnoreCase);
                        bool hasKoreanText = Regex.IsMatch(cert.Subject ?? "", @"[가-힣]") || Regex.IsMatch(cert.Issuer ?? "", @"[가-힣]");

                        if (!isKoreanFolder && !hasKoreanText)
                        {
                            return null; // 한국 공인/행정 인증서가 아닌 일반 시스템 파일 제외
                        }

                        policyInfo = policyInfo with
                        {
                            SystemType = CertSystemType.NPKI,
                            UsageDescription = "기타 공동인증서",
                            DetectionStage = "PathFallback",
                            VerificationLog = $"{policyInfo.VerificationLog} -> [PathFallback] 한국어/인증서폴더 단서로 NPKI 보정"
                        };
                    }

                    System.Diagnostics.Trace.WriteLine($"[KCert.Parser.PathFallback] 파일={Path.GetFileName(derPath)}, 키매칭={hasKey} | {policyInfo.VerificationLog}");
                }

                string rootDrive = Path.GetPathRoot(derPath) ?? string.Empty;
                bool isRemovable = Discovery.CertLocationScanner.IsRemovableDrive(derPath);

                // SHA256 해시 계산
                string sha256 = string.Empty;
                try
                {
                    using var sha = SHA256.Create();
                    sha256 = BitConverter.ToString(sha.ComputeHash(derBytes)).Replace("-", "").ToLowerInvariant();
                }
                catch
                {
                    // 해시 계산 실패 무시
                }

                // 루트 / 중계 CA / 정부 시스템 공용 체인 인증서 검출
                bool isCaExtension = false;
                foreach (var ext in cert.Extensions)
                {
                    if (ext is X509BasicConstraintsExtension bc)
                    {
                        if (bc.CertificateAuthority)
                        {
                            isCaExtension = true;
                            break;
                        }
                    }
                }

                var cn = ParseDnAttribute(cert.Subject, "CN") ?? string.Empty;
                var o = ParseDnAttribute(cert.Subject, "O") ?? string.Empty;
                var ous = ParseAllDnAttributes(cert.Subject, "OU");
                var dirName = Path.GetFileName(dirPath)?.ToLowerInvariant() ?? string.Empty;
                var derFileName = Path.GetFileName(derPath).ToLowerInvariant();

                bool isCaName = cn.StartsWith("GPKIRoot", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("Root CA", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("RootCA", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("CA134", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("CA974", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("CA128", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("KICA", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("signGATE", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("SignKorea", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("CrossCert", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("yessign", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("INIPASS", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("TradeSign", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("CertRSA", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("KISA Root", StringComparison.OrdinalIgnoreCase) ||
                                cn.StartsWith("KISA", StringComparison.OrdinalIgnoreCase) ||
                                (cert.Subject != null && cert.Subject.Contains("OU=LicensedCA", StringComparison.OrdinalIgnoreCase)) ||
                                (cert.Issuer != null && cert.Issuer.Contains("KISA RootCA", StringComparison.OrdinalIgnoreCase) && !hasKey);

                bool isInSystemCaFolder = dirName == "ca" || dirName == "root" || dirName == "crl" ||
                                          Regex.IsMatch(dirPath, @"[\\/](?:GPKI|EPKI)[\\/](?:CA|root|CRL)(?:$|[\\/])", RegexOptions.IgnoreCase);

                bool isClass1 = dirName == "class1" ||
                                Regex.IsMatch(dirPath, @"(?:^|[\\/])class1(?:$|[\\/])", RegexOptions.IgnoreCase);

                bool isSystemCa = false;
                if (isCaExtension || isCaName || isInSystemCaFolder)
                {
                    // 전용 CA 폴더에 있거나, 확장 필드가 CA이거나, 발급사 CA 명칭이면서 개인키가 없는 경우 시스템 CA로 판정
                    if (isInSystemCaFolder || (isCaExtension && !hasKey) || (isCaName && !hasKey && !isClass1))
                    {
                        isSystemCa = true;
                    }
                }

                if ((derFileName.StartsWith("root") || derFileName.StartsWith("gpkica")) && isInSystemCaFolder)
                {
                    isSystemCa = true;
                }

                // 주체 및 기관 정보 정밀 포맷팅
                var (formattedName, formattedOrg, formattedIssuer, caSignatureName, isInstitutional, isExplicitPersonal) = FormatSubjectAndOrg(
                    cn, o, ous, cert.Issuer, cert.Subject, policyInfo, dirPath, derFileName, isSystemCa, isClass1);

                // 개인키 분석
                KeyAnalysisResult? keyInfo = hasKey ? KCertKeyAnalyzer.AnalyzeKeyFile(keyPath) : null;

                // 공개키 알고리즘 및 비트 길이 추출 (RSA 2048/3072/1024, ECDSA 256/384)
                var sigAlgName = cert.SignatureAlgorithm.FriendlyName ?? cert.SignatureAlgorithm.Value ?? "sha256RSA";
                var (pubKeyAlg, pubKeyBits) = ExtractPublicKeySpecs(cert);
                var securityPosture = ClassifySecurityPosture(pubKeyAlg, pubKeyBits, sigAlgName);

                bool finalInstitutional = !isSystemCa && (isInstitutional || (isClass1 && hasKey && !isExplicitPersonal));

                var meta = new KCertMetadata
                {
                    DirectoryPath = dirPath,
                    DerFilePath = derPath,
                    KeyFilePath = hasKey ? keyPath : string.Empty,
                    DriveRoot = rootDrive,
                    IsOnRemovableMedia = isRemovable,
                    SubjectDn = cert.Subject ?? string.Empty,
                    Issuer = formattedIssuer,
                    CaSignatureName = caSignatureName,
                    SerialNumber = cert.SerialNumber ?? string.Empty,
                    SignatureAlgorithm = sigAlgName,
                    PublicKeyAlgorithm = pubKeyAlg,
                    PublicKeyBitLength = pubKeyBits,
                    SecurityPosture = securityPosture,
                    CommonName = formattedName,
                    Organization = formattedOrg,
                    OrganizationalUnit = string.Join(" / ", ous),
                    Policy = policyInfo,
                    ValidFrom = cert.NotBefore,
                    ValidTo = cert.NotAfter,
                    DaysRemaining = daysLeft,
                    Status = status,
                    IsPairIntegrityValid = isPairValid,
                    IntegrityMessage = pairReason,
                    DerSha256 = sha256,
                    DerFileSize = derBytes.Length,
                    KeyFileSize = hasKey ? new FileInfo(keyPath).Length : 0,
                    KeyInfo = keyInfo,
                    IsSystemCa = isSystemCa,
                    IsInstitutional = finalInstitutional,
                    IsExplicitPersonal = !isSystemCa && !finalInstitutional && isExplicitPersonal,
                    IsClass1 = isClass1,
                    CleanDisplayName = formattedName
                };

                return meta;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[KCert.Parser.Error] {derPath}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// GPKI/EPKI CLASS1 및 시스템 CA, 공공기관/관인 인증서의 실명, 서명명칭, 기관명을 정밀 포맷팅합니다.
        /// </summary>
        private static (string formattedName, string formattedOrg, string formattedIssuer, string caSignatureName, bool isInstitutional, bool isExplicitPersonal) FormatSubjectAndOrg(
            string rawCn,
            string rawO,
            List<string> ous,
            string? rawIssuerDn,
            string? subjectDn,
            CertPolicyInfo policy,
            string dirPath,
            string derFileName,
            bool isSystemCa,
            bool isClass1)
        {
            string cleanName = rawCn.Trim();
            string cleanOrg = rawO.Trim();
            bool isInstitutional = false;
            string caSignatureName = string.Empty;

            // 추가 DN 속성(UID, SERIALNUMBER, GN, SURNAME 등)을 통한 명칭 폴백 보강
            string uid = ParseDnAttribute(subjectDn, "UID") ?? ParseDnAttribute(subjectDn, "USERID") ?? string.Empty;
            string sn = ParseDnAttribute(subjectDn, "SERIALNUMBER") ?? ParseDnAttribute(subjectDn, "SN") ?? string.Empty;
            string gn = ParseDnAttribute(subjectDn, "GN") ?? ParseDnAttribute(subjectDn, "GIVENNAME") ?? string.Empty;
            string surname = ParseDnAttribute(subjectDn, "SURNAME") ?? string.Empty;

            if (string.IsNullOrWhiteSpace(cleanName) || Regex.IsMatch(cleanName, @"^\d+$"))
            {
                if (!string.IsNullOrWhiteSpace(gn) || !string.IsNullOrWhiteSpace(surname))
                {
                    cleanName = $"{surname}{gn}".Trim();
                    if (string.IsNullOrEmpty(cleanName)) cleanName = !string.IsNullOrWhiteSpace(gn) ? gn : surname;
                }
                else if (!string.IsNullOrWhiteSpace(uid) && !Regex.IsMatch(uid, @"^\d+$"))
                {
                    cleanName = uid;
                }
                else if (!string.IsNullOrWhiteSpace(sn) && !Regex.IsMatch(sn, @"^\d+$"))
                {
                    cleanName = sn;
                }
                else
                {
                    foreach (var ou in ous)
                    {
                        if (!string.IsNullOrWhiteSpace(ou) && 
                            !ou.Equals("personal4IB", StringComparison.OrdinalIgnoreCase) &&
                            !ou.Equals("server", StringComparison.OrdinalIgnoreCase) &&
                            !ou.Equals("class1", StringComparison.OrdinalIgnoreCase) &&
                            !ou.Equals("GPKI", StringComparison.OrdinalIgnoreCase) &&
                            !ou.Equals("EPKI", StringComparison.OrdinalIgnoreCase))
                        {
                            cleanName = ou;
                            break;
                        }
                    }
                }
            }

            // 1. 발급기관(Issuer) 및 기관 서명 이름(caSignatureName) 정제
            string cleanIssuer = ParseDnAttribute(rawIssuerDn, "CN") ?? ParseDnAttribute(rawIssuerDn, "O") ?? rawIssuerDn ?? string.Empty;
            if (rawIssuerDn != null && (rawIssuerDn.Contains("GPKI", StringComparison.OrdinalIgnoreCase) || rawIssuerDn.Contains("Government of Korea", StringComparison.OrdinalIgnoreCase)))
            {
                if (cleanIssuer.StartsWith("CA134040001", StringComparison.OrdinalIgnoreCase))
                {
                    cleanIssuer = "행정전자서명인증센터 (행정기관용 CA134)";
                    caSignatureName = "행정전자서명 행정기관용 인증센터 (CA134040001)";
                }
                else if (cleanIssuer.StartsWith("CA134040002", StringComparison.OrdinalIgnoreCase))
                {
                    cleanIssuer = "행정전자서명인증센터 (공공기관용 CA134)";
                    caSignatureName = "행정전자서명 공공기관용 인증센터 (CA134040002)";
                }
                else if (cleanIssuer.StartsWith("CA134040003", StringComparison.OrdinalIgnoreCase))
                {
                    cleanIssuer = "행정전자서명인증센터 (특수목적용 CA134)";
                    caSignatureName = "행정전자서명 특수목적용 인증센터 (CA134040003)";
                }
                else if (cleanIssuer.StartsWith("CA134", StringComparison.OrdinalIgnoreCase))
                {
                    string rawCaCn = cleanIssuer;
                    cleanIssuer = $"행정전자서명인증센터 ({rawCaCn})";
                    caSignatureName = $"행정전자서명인증센터 ({rawCaCn})";
                }
                else if (cleanIssuer.StartsWith("GPKIRoot", StringComparison.OrdinalIgnoreCase))
                {
                    cleanIssuer = "행정전자서명 최상위인증센터 (GPKIRootCA)";
                    caSignatureName = "행정전자서명 최상위인증센터 (GPKIRootCA)";
                }
                else
                {
                    cleanIssuer = "행정전자서명인증센터 (GPKI)";
                    caSignatureName = "행정전자서명인증센터 (GPKI)";
                }
            }
            else if (rawIssuerDn != null && (rawIssuerDn.Contains("EPKI", StringComparison.OrdinalIgnoreCase) || rawIssuerDn.Contains("Korea Education", StringComparison.OrdinalIgnoreCase)))
            {
                if (cleanIssuer.StartsWith("CA974", StringComparison.OrdinalIgnoreCase))
                {
                    string rawCaCn = cleanIssuer;
                    cleanIssuer = $"교육부전자서명인증센터 ({rawCaCn})";
                    caSignatureName = $"교육부전자서명인증센터 ({rawCaCn})";
                }
                else if (cleanIssuer.StartsWith("CA973", StringComparison.OrdinalIgnoreCase))
                {
                    string rawCaCn = cleanIssuer;
                    cleanIssuer = $"교육부전자서명인증센터 ({rawCaCn})";
                    caSignatureName = $"한국교육학술정보원 전자서명인증센터 ({rawCaCn})";
                }
                else if (cleanIssuer.StartsWith("EPKIRoot", StringComparison.OrdinalIgnoreCase))
                {
                    cleanIssuer = "교육부전자서명 최상위인증센터 (EPKIRootCA)";
                    caSignatureName = "교육부전자서명 최상위인증센터 (EPKIRootCA)";
                }
                else
                {
                    cleanIssuer = "교육부전자서명인증센터 (EPKI)";
                    caSignatureName = "교육부전자서명인증센터 (EPKI)";
                }
            }
            else if (rawIssuerDn != null && rawIssuerDn.Contains("yessign", StringComparison.OrdinalIgnoreCase))
            {
                cleanIssuer = "금융결제원 (yessign)";
                caSignatureName = "금융결제원 전자인증센터 (yessignCA Class 1)";
            }
            else if (rawIssuerDn != null && (rawIssuerDn.Contains("SignKorea", StringComparison.OrdinalIgnoreCase) || rawIssuerDn.Contains("KOSCOM", StringComparison.OrdinalIgnoreCase)))
            {
                cleanIssuer = "코스콤 (SignKorea)";
                caSignatureName = "코스콤 공인인증센터 (SignKorea CA)";
            }
            else if (rawIssuerDn != null && (rawIssuerDn.Contains("KICA", StringComparison.OrdinalIgnoreCase) || rawIssuerDn.Contains("한국정보인증", StringComparison.OrdinalIgnoreCase)))
            {
                cleanIssuer = "한국정보인증 (KICA)";
                caSignatureName = "한국정보인증 공인인증센터 (KICA CA)";
            }
            else if (rawIssuerDn != null && (rawIssuerDn.Contains("CrossCert", StringComparison.OrdinalIgnoreCase) || rawIssuerDn.Contains("한국전자인증", StringComparison.OrdinalIgnoreCase)))
            {
                cleanIssuer = "한국전자인증 (CrossCert)";
                caSignatureName = "한국전자인증 공인인증센터 (CrossCert CA)";
            }
            else if (rawIssuerDn != null && (rawIssuerDn.Contains("TradeSign", StringComparison.OrdinalIgnoreCase) || rawIssuerDn.Contains("한국무역정보통신", StringComparison.OrdinalIgnoreCase)))
            {
                cleanIssuer = "한국무역정보통신 (TradeSign)";
                caSignatureName = "한국무역정보통신 무역인증센터 (TradeSign CA)";
            }

            // 2. 시스템 CA 명칭 처리
            if (cleanName.StartsWith("CA134040001", StringComparison.OrdinalIgnoreCase))
            {
                return ("행정전자서명 행정기관용 중계CA (CA134040001)", "행정안전부 (정부GPKI)", cleanIssuer, caSignatureName, false, false);
            }
            if (cleanName.StartsWith("CA134040002", StringComparison.OrdinalIgnoreCase))
            {
                return ("행정전자서명 공공기관용 중계CA (CA134040002)", "행정안전부 (정부GPKI)", cleanIssuer, caSignatureName, false, false);
            }
            if (cleanName.StartsWith("CA134040003", StringComparison.OrdinalIgnoreCase))
            {
                return ("행정전자서명 특수목적용 중계CA (CA134040003)", "행정안전부 (정부GPKI)", cleanIssuer, caSignatureName, false, false);
            }
            if (cleanName.StartsWith("CA134", StringComparison.OrdinalIgnoreCase))
            {
                return ($"행정전자서명 중계CA ({cleanName})", "행정안전부 (정부GPKI)", cleanIssuer, caSignatureName, false, false);
            }
            if (cleanName.StartsWith("CA974", StringComparison.OrdinalIgnoreCase) || cleanName.StartsWith("CA973", StringComparison.OrdinalIgnoreCase))
            {
                return ($"교육부 전자서명 중계CA ({cleanName})", "교육부 (한국교육학술정보원)", cleanIssuer, caSignatureName, false, false);
            }
            if (cleanName.StartsWith("CA128", StringComparison.OrdinalIgnoreCase))
            {
                return ($"사법부/대법원 전자서명 중계CA ({cleanName})", "대법원 (사법부)", cleanIssuer, caSignatureName, false, false);
            }
            if (cleanName.StartsWith("GPKIRoot", StringComparison.OrdinalIgnoreCase))
            {
                return ($"대한민국 정부 행정전자서명 최상위 루트CA ({cleanName})", "행정안전부 (대한민국정부)", cleanIssuer, caSignatureName, false, false);
            }
            if (cleanName.StartsWith("EPKIRoot", StringComparison.OrdinalIgnoreCase))
            {
                return ($"대한민국 교육부 전자서명 최상위 루트CA ({cleanName})", "교육부 (대한민국)", cleanIssuer, caSignatureName, false, false);
            }

            // 3. 기관용 공용 인증서 (GPKI / EPKI) 패턴 분석
            // 예: 001행정안전부001, 001대법원(특수목적용)001, 경상북도교육감001, 서울특별시장001, 001한국지능정보사회진흥원001
            // 주의: 김지원, 이정원, 김진실, 최부영, 우청하 등 일반 개인 성명에 포함된 단일 음절('원','실','부','청','처') 오탐 방지
            var agencyMatch = Regex.Match(cleanName, @"^(?:[0-9]{3})?([가-힣A-Za-z0-9\(\)\s_\-]+?)(?:[0-9]{3,})?$");
            string strippedName = agencyMatch.Success ? agencyMatch.Groups[1].Value.Trim() : cleanName;

            string policyOid = policy.PolicyOid ?? string.Empty;
            bool isInstitutionalOid =
                policyOid == "1.2.410.100001.2.2.2" ||
                policyOid == "1.2.410.100001.2.2.4" ||
                policyOid == "1.2.410.100001.2.2.10" ||
                policyOid == "1.2.410.200005.2.1.2" ||
                policyOid == "1.2.410.100003.1.1.2";

            bool isPersonalOid =
                policyOid == "1.2.410.100001.2.2.1" ||
                policyOid == "1.2.410.100001.2.2.3" ||
                policyOid == "1.2.410.100001.2.2.9" ||
                policyOid == "1.2.410.200005.2.1.1" ||
                policyOid == "1.2.410.200005.2.1.3" ||
                policyOid == "1.2.410.100003.1.1.1";

            bool hasPersonalOu = ous.Any(u =>
                u.Equals("personal4IB", StringComparison.OrdinalIgnoreCase) ||
                u.Equals("personal", StringComparison.OrdinalIgnoreCase) ||
                u.Equals("개인", StringComparison.OrdinalIgnoreCase));
            bool hasServerOrClass1Ou = ous.Any(u =>
                u.Equals("server", StringComparison.OrdinalIgnoreCase) ||
                u.Equals("class1", StringComparison.OrdinalIgnoreCase));
            bool isSpecialPurposeIssuer = (rawIssuerDn ?? string.Empty).Contains("CA134040003", StringComparison.OrdinalIgnoreCase);
            bool isSvrFileName = !string.IsNullOrEmpty(derFileName) &&
                                 Regex.IsMatch(derFileName, @"^svr\d*", RegexOptions.IgnoreCase);

            bool hasParenthesizedPersonalCn = Regex.IsMatch(cleanName, @"^[가-힣]{2,6}\([A-Za-z\s\-]*\)(?:[0-9]{4,})?$");
            bool isExplicitPersonal =
                !isInstitutionalOid &&
                !isSpecialPurposeIssuer &&
                !hasServerOrClass1Ou &&
                !isSvrFileName &&
                (hasParenthesizedPersonalCn ||
                 isPersonalOid ||
                 hasPersonalOu ||
                 (policy.SystemType == CertSystemType.NPKI &&
                  !policy.UsageDescription.Contains("법인") &&
                  !policy.UsageDescription.Contains("기관") &&
                  !policy.UsageDescription.Contains("특수목적")));

            string[] multiCharAgencyTerms =
            {
                "교육청", "국세청", "관세청", "경찰청", "소방청", "병무청", "조달청", "통계청", "기상청", "산림청", "특허청",
                "검찰청", "해양경찰청", "문화재청", "방위사업청", "식품의약품안전처", "질병관리청", "농촌진흥청", "중소벤처기업부",
                "행정안전부", "기획재정부", "외교부", "법무부", "국방부", "교육부", "통일부", "환경부", "보건복지부",
                "고용노동부", "국토교통부", "농림축산식품부", "산업통상자원부", "과학기술정보통신부", "문화체육관광부",
                "해양수산부", "여성가족부", "국가보훈부", "법제처", "인사혁신처", "감사원", "국정원", "국가정보원",
                "대법원", "헌법재판소", "대통령실", "국무조정실", "연구원", "진흥원", "교육원", "연수원", "개발원", "정보원",
                "위원회", "대한민국정부", "시청", "구청", "군청", "도청", "관리청", "본부", "교육감", "도지사", "구청장",
                "군수", "특별시장", "광역시장", "기관", "관인", "특수목적", "서버", "센터", "공단", "공사"
            };

            bool hasLeadingAgencyCode = Regex.IsMatch(cleanName, @"^\d{3}[가-힣]");
            bool hasShortSuffixCue = !isExplicitPersonal &&
                                     (isClass1 || hasLeadingAgencyCode || strippedName.Length >= 4) &&
                                     (strippedName.EndsWith("청") || strippedName.EndsWith("부") || strippedName.EndsWith("원") ||
                                      strippedName.EndsWith("처") || strippedName.EndsWith("실") || strippedName.EndsWith("시장"));

            bool hasAgencyKeywords =
                isInstitutionalOid ||
                isSpecialPurposeIssuer ||
                hasServerOrClass1Ou ||
                isSvrFileName ||
                (!isExplicitPersonal && multiCharAgencyTerms.Any(term => strippedName.Contains(term, StringComparison.OrdinalIgnoreCase))) ||
                hasShortSuffixCue ||
                (!isExplicitPersonal && (policy.UsageDescription.Contains("기관") || policy.UsageDescription.Contains("관인") || policy.UsageDescription.Contains("특수목적")));

            if (hasAgencyKeywords)
            {
                isInstitutional = true;
                isExplicitPersonal = false;
                if (!string.IsNullOrWhiteSpace(strippedName) && !isSvrFileName)
                {
                    cleanName = strippedName;
                }
                if (!cleanName.Contains("기관") && !cleanName.Contains("관인") && !cleanName.Contains("용") && !cleanName.Contains("(") &&
                    (cleanName.EndsWith("감") || cleanName.EndsWith("장") || cleanName.EndsWith("사")))
                {
                    cleanName = $"{cleanName} (전자관인)";
                }
                else if (!cleanName.Contains("(") && !cleanName.Contains("용") && !cleanName.Contains("관인"))
                {
                    cleanName = $"{cleanName} (기관용)";
                }
            }
            else
            {
                // 4. 일반 개인(공무원/교원/시민) 이름 정제
                // 예: 홍길동(Hong Gildong)0000001004 -> 홍길동 (Hong Gildong)
                // 예: 홍길동()0000001004 -> 홍길동
                // 예: (주)한국테크-김철수0000009876 -> (주)한국테크 - 김철수
                var personMatch = Regex.Match(cleanName, @"^([가-힣A-Za-z0-9_\-\(\)]+?)(?:\(([^\)]*)\))?(?:[0-9]{4,})?$");
                if (personMatch.Success)
                {
                    var baseName = personMatch.Groups[1].Value.Trim();
                    var engName = personMatch.Groups[2].Success ? personMatch.Groups[2].Value.Trim() : "";

                    // 불필요한 숫자 접미사 제거
                    baseName = Regex.Replace(baseName, @"\d{4,}$", "").Trim();

                    if (!string.IsNullOrEmpty(engName))
                    {
                        cleanName = $"{baseName} ({engName})";
                    }
                    else
                    {
                        cleanName = baseName;
                    }
                }
            }

            // 5. 소속 조직/부서(Organization / OU) 정제
            var validOus = ous.Where(u => !u.Equals("Government of Korea", StringComparison.OrdinalIgnoreCase) &&
                                          !u.Equals("Korea Education", StringComparison.OrdinalIgnoreCase) &&
                                          !u.Equals("GPKI", StringComparison.OrdinalIgnoreCase) &&
                                          !u.Equals("EPKI", StringComparison.OrdinalIgnoreCase) &&
                                          !u.Equals("personal4IB", StringComparison.OrdinalIgnoreCase) &&
                                          !u.Equals("server", StringComparison.OrdinalIgnoreCase) &&
                                          !u.Equals("class1", StringComparison.OrdinalIgnoreCase)).ToList();

            if (validOus.Count > 0)
            {
                cleanOrg = string.Join(" / ", validOus);
            }
            else if (cleanOrg.Equals("Government of Korea", StringComparison.OrdinalIgnoreCase))
            {
                cleanOrg = "대한민국 행정안전부 (정부)";
            }
            else if (cleanOrg.Equals("Korea Education", StringComparison.OrdinalIgnoreCase))
            {
                cleanOrg = "대한민국 교육부";
            }
            else if (string.IsNullOrEmpty(cleanOrg))
            {
                cleanOrg = cleanIssuer;
            }

            if (string.IsNullOrWhiteSpace(cleanName))
            {
                if (!string.IsNullOrWhiteSpace(cleanOrg) && cleanOrg != cleanIssuer)
                {
                    cleanName = $"[명칭 미지정] {cleanOrg}";
                }
                else if (!string.IsNullOrWhiteSpace(dirPath))
                {
                    var folder = Path.GetFileName(dirPath);
                    cleanName = !string.IsNullOrWhiteSpace(folder) ? $"[명칭 미지정] {folder}" : "미식별 인증서 (명칭 없음)";
                }
                else
                {
                    cleanName = "미식별 인증서 (명칭 없음)";
                }
            }

            return (cleanName, cleanOrg, cleanIssuer, caSignatureName, isInstitutional, isExplicitPersonal);
        }

        private static string? ParseDnAttribute(string? dn, string attribute)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            var match = Regex.Match(dn, $@"(?:^|[,\s]+){Regex.Escape(attribute)}=([^,]*)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }

        private static List<string> ParseAllDnAttributes(string? dn, string attribute)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(dn)) return list;

            var matches = Regex.Matches(dn, $@"(?:^|[,\s]+){Regex.Escape(attribute)}=([^,]*)", RegexOptions.IgnoreCase);
            foreach (Match m in matches)
            {
                if (m.Success && m.Groups.Count > 1)
                {
                    var val = m.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(val) && !list.Contains(val))
                    {
                        list.Add(val);
                    }
                }
            }
            return list;
        }

        private static (string Algorithm, int BitLength) ExtractPublicKeySpecs(X509Certificate2 cert)
        {
            try
            {
                using var rsa = cert.GetRSAPublicKey();
                if (rsa != null && rsa.KeySize > 0)
                {
                    return ("RSA", rsa.KeySize);
                }
            }
            catch { }

            try
            {
                using var ecdsa = cert.GetECDsaPublicKey();
                if (ecdsa != null && ecdsa.KeySize > 0)
                {
                    return ("ECDSA", ecdsa.KeySize);
                }
            }
            catch { }

            try
            {
                var oid = cert.PublicKey?.Oid?.Value ?? string.Empty;
                var rawKeyLen = cert.PublicKey?.EncodedKeyValue?.RawData?.Length ?? 0;
                if (oid == "1.2.840.10045.2.1")
                {
                    int ecBits = rawKeyLen >= 96 ? 384 : 256;
                    return ("ECDSA", ecBits);
                }
                if (rawKeyLen >= 380) return ("RSA", 3072);
                if (rawKeyLen >= 250) return ("RSA", 2048);
                if (rawKeyLen > 0 && rawKeyLen < 200) return ("RSA", 1024);
            }
            catch { }

            return ("RSA", 2048);
        }

        public static CryptoSecurityPosture ClassifySecurityPosture(string keyAlgorithm, int keyBitLength, string signatureAlgorithm)
        {
            var sigLower = (signatureAlgorithm ?? string.Empty).ToLowerInvariant();
            if (sigLower.Contains("sha1") || sigLower.Contains("md5"))
            {
                return CryptoSecurityPosture.LegacyWeak;
            }

            var algUpper = (keyAlgorithm ?? "RSA").ToUpperInvariant();
            if (algUpper.Contains("EC"))
            {
                return (keyBitLength > 0 && keyBitLength < 256)
                    ? CryptoSecurityPosture.LegacyWeak
                    : CryptoSecurityPosture.Recommended3072;
            }

            if (keyBitLength > 0 && keyBitLength < 2048)
            {
                return CryptoSecurityPosture.LegacyWeak;
            }
            if (keyBitLength >= 3072)
            {
                return CryptoSecurityPosture.Recommended3072;
            }

            return CryptoSecurityPosture.Standard2048Transition;
        }
    }
}

