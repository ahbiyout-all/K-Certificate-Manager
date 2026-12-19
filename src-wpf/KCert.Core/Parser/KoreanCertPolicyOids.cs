using System;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;

namespace KCert.Core.Parser
{
    /// <summary>
    /// 대한민국 전자서명 인증서(NPKI·GPKI·EPKI) 고유 정책 OID(Policy Object Identifier) 해석 딕셔너리
    /// </summary>
    public static class KoreanCertPolicyOids
    {
        private static readonly Dictionary<string, CertPolicyInfo> PolicyMap = new(StringComparer.OrdinalIgnoreCase);

        static KoreanCertPolicyOids()
        {
            RegisterPolicies();
        }

        private static void RegisterPolicies()
        {
            // -------------------------------------------------------------
            // 1. 금융결제원 (yessign) - 1.2.410.200005.1.1.*
            // -------------------------------------------------------------
            Add("1.2.410.200005.1.1.1", "금융결제원 (yessign)", "은행/보험/신용카드용 (개인)", CertSystemType.NPKI, CertUserType.Individual, false, true);
            Add("1.2.410.200005.1.1.2", "금융결제원 (yessign)", "은행/보험/신용카드용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, false, true);
            Add("1.2.410.200005.1.1.4", "금융결제원 (yessign)", "공동인증서 범용 (개인)", CertSystemType.NPKI, CertUserType.Individual, true, false);
            Add("1.2.410.200005.1.1.5", "금융결제원 (yessign)", "공동인증서 범용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, true, false);
            Add("1.2.410.200005.1.1.6.1", "금융결제원 (yessign)", "기업인터넷뱅킹용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, false, true);

            // -------------------------------------------------------------
            // 2. 코스콤 SignKorea - 1.2.410.200004.5.2.* / 1.2.410.200004.5.1.*
            // -------------------------------------------------------------
            Add("1.2.410.200004.5.2.1.1", "코스콤 (SignKorea)", "증권/보험용 (개인)", CertSystemType.NPKI, CertUserType.Individual, false, true);
            Add("1.2.410.200004.5.2.1.2", "코스콤 (SignKorea)", "증권/보험용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, false, true);
            Add("1.2.410.200004.5.1.1.5", "코스콤 (SignKorea)", "공동인증서 범용 (개인)", CertSystemType.NPKI, CertUserType.Individual, true, false);
            Add("1.2.410.200004.5.1.1.7", "코스콤 (SignKorea)", "공동인증서 범용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, true, false);

            // -------------------------------------------------------------
            // 3. 한국정보인증 KICA - 1.2.410.200004.5.4.*
            // -------------------------------------------------------------
            Add("1.2.410.200004.5.4.1.1", "한국정보인증 (KICA)", "공동인증서 범용 (개인)", CertSystemType.NPKI, CertUserType.Individual, true, false);
            Add("1.2.410.200004.5.4.1.2", "한국정보인증 (KICA)", "공동인증서 범용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, true, false);
            Add("1.2.410.200004.5.4.1.101", "한국정보인증 (KICA)", "은행/신용카드용 (개인)", CertSystemType.NPKI, CertUserType.Individual, false, true);
            Add("1.2.410.200004.5.4.1.102", "한국정보인증 (KICA)", "은행/신용카드용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, false, true);
            Add("1.2.410.200004.5.4.1.200", "한국정보인증 (KICA)", "전자세금계산서용 (특수목적)", CertSystemType.NPKI, CertUserType.Corporate, false, false);

            // -------------------------------------------------------------
            // 4. 한국전자인증 CrossCert - 1.2.410.200004.5.3.*
            // -------------------------------------------------------------
            Add("1.2.410.200004.5.3.1.1", "한국전자인증 (CrossCert)", "공동인증서 범용 (개인)", CertSystemType.NPKI, CertUserType.Individual, true, false);
            Add("1.2.410.200004.5.3.1.2", "한국전자인증 (CrossCert)", "공동인증서 범용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, true, false);
            Add("1.2.410.200004.5.3.1.9", "한국전자인증 (CrossCert)", "전자의무기록/의료용 (특수목적)", CertSystemType.NPKI, CertUserType.Corporate, false, false);

            // -------------------------------------------------------------
            // 5. 한국무역정보통신 TradeSign - 1.2.410.200012.*
            // -------------------------------------------------------------
            Add("1.2.410.200012.1.1.1", "한국무역정보통신 (TradeSign)", "공동인증서 범용 (개인)", CertSystemType.NPKI, CertUserType.Individual, true, false);
            Add("1.2.410.200012.1.1.3", "한국무역정보통신 (TradeSign)", "공동인증서 범용 (법인)", CertSystemType.NPKI, CertUserType.Corporate, true, false);
            Add("1.2.410.200012.1.1.101", "한국무역정보통신 (TradeSign)", "무역/전자상거래용", CertSystemType.NPKI, CertUserType.Corporate, false, false);

            // -------------------------------------------------------------
            // 6. 행정전자서명 (GPKI - 대한민국 정부 공무원용) - 1.2.410.100001.*
            // -------------------------------------------------------------
            Add("1.2.410.100001.2.2.1", "행정전자서명인증센터 (GPKI)", "국가/지방공무원 결재용 (개인)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.2", "행정전자서명인증센터 (GPKI)", "행정기관용 (기관서명)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.3", "행정전자서명인증센터 (GPKI)", "지방자치단체 공무원용", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.4", "행정전자서명인증센터 (GPKI)", "지방자치단체용 (기관서명)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.5", "행정전자서명인증센터 (GPKI)", "입법기관용 (국회 등)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.6", "행정전자서명인증센터 (GPKI)", "사법기관용 (법원 등)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.7", "행정전자서명인증센터 (GPKI)", "헌법재판소용 (공무원)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.8", "행정전자서명인증센터 (GPKI)", "중앙선거관리위원회용", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.9", "행정전자서명인증센터 (GPKI)", "공공기관용 (개인)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.2.2.10", "행정전자서명인증센터 (GPKI)", "공공기관용 (기관서명)", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.5.1.1", "행정전자서명인증센터 (GPKI)", "행정전자서명 범용 (공무원)", CertSystemType.GPKI, CertUserType.PublicSector, true, false);
            Add("1.2.410.100001.5.2.1", "행정전자서명인증센터 (GPKI)", "온-나라 문서결재/행정용", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100001.5.3.1", "행정전자서명인증센터 (GPKI)", "행정망 보안인증용", CertSystemType.GPKI, CertUserType.PublicSector, false, false);

            // -------------------------------------------------------------
            // 7. 교육기관 전자서명 (EPKI - 교육부/시도교육청) - 1.2.410.200005.2.* / 1.2.410.100005.*
            // -------------------------------------------------------------
            Add("1.2.410.200005.2.1.1", "교육부전자서명인증센터 (EPKI)", "초·중·고 교원 및 교육공무원용 (나이스/에듀파인)", CertSystemType.EPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.200005.2.1.2", "교육부전자서명인증센터 (EPKI)", "교육행정기관용 (기관서명)", CertSystemType.EPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.200005.2.1.3", "교육부전자서명인증센터 (EPKI)", "사립학교 교원용 (교육기관)", CertSystemType.EPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.200005.2.1.4", "교육부전자서명인증센터 (EPKI)", "대학교/교육유관기관용", CertSystemType.EPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.200005.2.1.5", "교육부전자서명인증센터 (EPKI)", "학생/학부모/일반 교육용", CertSystemType.EPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100005.1.1.1", "교육부전자서명인증센터 (EPKI)", "교육행정전자서명용", CertSystemType.EPKI, CertUserType.PublicSector, false, false);

            // -------------------------------------------------------------
            // 8. 국방전자서명 (MPKI - 국방부/군인) - 1.2.410.100003.*
            // -------------------------------------------------------------
            Add("1.2.410.100003.1.1.1", "국방전자서명인증센터 (MPKI)", "국방부/군인/군무원용", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
            Add("1.2.410.100003.1.1.2", "국방전자서명인증센터 (MPKI)", "군부대/군기관용", CertSystemType.GPKI, CertUserType.PublicSector, false, false);
        }

        private static void Add(string oid, string org, string desc, CertSystemType sys, CertUserType user, bool isUniversal, bool isBanking)
        {
            PolicyMap[oid] = new CertPolicyInfo
            {
                PolicyOid = oid,
                IssuerOrg = org,
                UsageDescription = desc,
                SystemType = sys,
                UserType = user,
                IsUniversal = isUniversal,
                IsBankingSpecific = isBanking
            };
        }

        /// <summary>
        /// 단일 정책 OID 문자열로 등록된 한국 공인/공공 정책 정보를 조회합니다.
        /// </summary>
        public static CertPolicyInfo? LookupPolicyByOid(string? oid)
        {
            if (string.IsNullOrWhiteSpace(oid)) return null;
            string trimmed = oid.Trim();
            if (PolicyMap.TryGetValue(trimmed, out var exact))
            {
                return exact with
                {
                    ExtractedOids = new List<string> { trimmed },
                    DetectionStage = "ExactOidMap",
                    VerificationLog = $"[ExactOidMap] 정책OID={trimmed} -> 체계={exact.SystemType}, 기관={exact.IssuerOrg}"
                };
            }

            if (trimmed.StartsWith("1.2.410.100001.", StringComparison.OrdinalIgnoreCase))
            {
                return new CertPolicyInfo
                {
                    PolicyOid = trimmed,
                    IssuerOrg = "행정전자서명인증센터 (GPKI)",
                    UsageDescription = "행정전자서명 공무원용 (결재/행정)",
                    SystemType = CertSystemType.GPKI,
                    UserType = CertUserType.PublicSector,
                    ExtractedOids = new List<string> { trimmed },
                    DetectionStage = "OidPrefixMatch",
                    VerificationLog = $"[OidPrefixMatch] 접두OID={trimmed} -> 체계=GPKI"
                };
            }

            if (trimmed.StartsWith("1.2.410.200005.2.", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("1.2.410.100005.", StringComparison.OrdinalIgnoreCase))
            {
                return new CertPolicyInfo
                {
                    PolicyOid = trimmed,
                    IssuerOrg = "교육부전자서명인증센터 (EPKI)",
                    UsageDescription = "교육행정전자서명 교원용 (나이스/에듀파인)",
                    SystemType = CertSystemType.EPKI,
                    UserType = CertUserType.PublicSector,
                    ExtractedOids = new List<string> { trimmed },
                    DetectionStage = "OidPrefixMatch",
                    VerificationLog = $"[OidPrefixMatch] 접두OID={trimmed} -> 체계=EPKI"
                };
            }

            if (trimmed.StartsWith("1.2.410.100003.", StringComparison.OrdinalIgnoreCase))
            {
                return new CertPolicyInfo
                {
                    PolicyOid = trimmed,
                    IssuerOrg = "국방전자서명인증센터 (MPKI)",
                    UsageDescription = "국방전자서명 군인/군무원용",
                    SystemType = CertSystemType.GPKI,
                    UserType = CertUserType.PublicSector,
                    ExtractedOids = new List<string> { trimmed },
                    DetectionStage = "OidPrefixMatch",
                    VerificationLog = $"[OidPrefixMatch] 접두OID={trimmed} -> 체계=GPKI(MPKI)"
                };
            }

            return null;
        }

        /// <summary>
        /// 정책 판별 결과에 대한 감사/진단용 한 줄 검증 요약을 반환합니다.
        /// </summary>
        public static string FormatOidVerificationSummary(CertPolicyInfo? policy)
        {
            if (policy == null) return "[Unverified] 정책 정보 없음";
            if (!string.IsNullOrWhiteSpace(policy.VerificationLog)) return policy.VerificationLog;
            string oidText = !string.IsNullOrWhiteSpace(policy.PolicyOid)
                ? policy.PolicyOid
                : (policy.ExtractedOids.Count > 0 ? string.Join(",", policy.ExtractedOids) : "없음");
            return $"[{policy.DetectionStage}] OID={oidText} -> 체계={policy.SystemType}, 기관={policy.IssuerOrg}";
        }

        /// <summary>
        /// X.509 인증서의 Certificate Policies 확장 필드(2.5.29.32) 및 ASN.1 바이너리 RawData를 읽어 한국 정책 OID를 자동 매핑합니다.
        /// </summary>
        public static CertPolicyInfo LookupPolicy(X509Certificate2 cert)
        {
            var extractedOids = new List<string>();
            string rawFormatText = string.Empty;
            string certSerial = cert.SerialNumber ?? string.Empty;

            CertPolicyInfo TraceAndReturn(CertPolicyInfo info)
            {
                System.Diagnostics.Trace.WriteLine($"[KCert.OID] {info.VerificationLog} | Serial={certSerial}");
                return info;
            }

            try
            {
                foreach (var extension in cert.Extensions)
                {
                    // 2.5.29.32 = Certificate Policies
                    if (extension.Oid?.Value == "2.5.29.32")
                    {
                        // 1차: 순수 ASN.1 DER 바이너리 OID 추출 (가장 정확하고 OS 로케일에 무관)
                        foreach (var oid in KCertAsn1Reader.ExtractAllOids(extension.RawData))
                        {
                            if (!extractedOids.Contains(oid)) extractedOids.Add(oid);
                        }

                        string oidsSummary = extractedOids.Count > 0 ? string.Join(", ", extractedOids) : "없음";
                        int oidCount = extractedOids.Count;

                        foreach (var oid in extractedOids)
                        {
                            if (PolicyMap.TryGetValue(oid, out var match))
                            {
                                return TraceAndReturn(match with
                                {
                                    ExtractedOids = new List<string>(extractedOids),
                                    DetectionStage = "ExactOidMap",
                                    VerificationLog = $"[ExactOidMap] 정책OID={oid} -> 체계={match.SystemType}, 기관={match.IssuerOrg}, 추출수={oidCount}, 추출OID=[{oidsSummary}]"
                                });
                            }

                            if (oid.StartsWith("1.2.410.100001."))
                            {
                                return TraceAndReturn(new CertPolicyInfo
                                {
                                    PolicyOid = oid,
                                    IssuerOrg = "행정전자서명인증센터 (GPKI)",
                                    UsageDescription = "행정전자서명 공무원용 (결재/행정)",
                                    SystemType = CertSystemType.GPKI,
                                    UserType = CertUserType.PublicSector,
                                    ExtractedOids = new List<string>(extractedOids),
                                    DetectionStage = "OidPrefixMatch",
                                    VerificationLog = $"[OidPrefixMatch] 접두OID={oid} -> 체계=GPKI, 추출OID=[{oidsSummary}]"
                                });
                            }
                            if (oid.StartsWith("1.2.410.200005.2.") || oid.StartsWith("1.2.410.100005."))
                            {
                                return TraceAndReturn(new CertPolicyInfo
                                {
                                    PolicyOid = oid,
                                    IssuerOrg = "교육부전자서명인증센터 (EPKI)",
                                    UsageDescription = "교육행정전자서명 교원용 (나이스/에듀파인)",
                                    SystemType = CertSystemType.EPKI,
                                    UserType = CertUserType.PublicSector,
                                    ExtractedOids = new List<string>(extractedOids),
                                    DetectionStage = "OidPrefixMatch",
                                    VerificationLog = $"[OidPrefixMatch] 접두OID={oid} -> 체계=EPKI, 추출OID=[{oidsSummary}]"
                                });
                            }
                            if (oid.StartsWith("1.2.410.100003."))
                            {
                                return TraceAndReturn(new CertPolicyInfo
                                {
                                    PolicyOid = oid,
                                    IssuerOrg = "국방전자서명인증센터 (MPKI)",
                                    UsageDescription = "국방전자서명 군인/군무원용",
                                    SystemType = CertSystemType.GPKI,
                                    UserType = CertUserType.PublicSector,
                                    ExtractedOids = new List<string>(extractedOids),
                                    DetectionStage = "OidPrefixMatch",
                                    VerificationLog = $"[OidPrefixMatch] 접두OID={oid} -> 체계=GPKI(MPKI), 추출OID=[{oidsSummary}]"
                                });
                            }
                        }

                        // 2차 폴백: Format(false) 문자열 기반 보조 검색
                        rawFormatText = extension.Format(false);
                        foreach (var kvp in PolicyMap)
                        {
                            if (rawFormatText.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                            {
                                return TraceAndReturn(kvp.Value with
                                {
                                    ExtractedOids = new List<string>(extractedOids),
                                    DetectionStage = "FormatTextFallback",
                                    VerificationLog = $"[FormatTextFallback] 확장문자열={kvp.Key} -> 체계={kvp.Value.SystemType}, 기관={kvp.Value.IssuerOrg}, 추출OID=[{oidsSummary}]"
                                });
                            }
                        }

                        // Prefix based lookup if exact OID sub-index varies
                        if (rawFormatText.Contains("1.2.410.100001", StringComparison.OrdinalIgnoreCase))
                        {
                            return TraceAndReturn(new CertPolicyInfo
                            {
                                PolicyOid = "1.2.410.100001",
                                IssuerOrg = "행정전자서명인증센터 (GPKI)",
                                UsageDescription = "행정전자서명 공무원용 (결재/행정)",
                                SystemType = CertSystemType.GPKI,
                                UserType = CertUserType.PublicSector,
                                ExtractedOids = new List<string>(extractedOids),
                                DetectionStage = "FormatTextFallback",
                                VerificationLog = $"[FormatTextFallback] 접두문자열=1.2.410.100001 -> 체계=GPKI, 추출OID=[{oidsSummary}]"
                            });
                        }

                        if (rawFormatText.Contains("1.2.410.200005.2", StringComparison.OrdinalIgnoreCase) ||
                            rawFormatText.Contains("1.2.410.100005", StringComparison.OrdinalIgnoreCase))
                        {
                            return TraceAndReturn(new CertPolicyInfo
                            {
                                PolicyOid = "1.2.410.200005.2",
                                IssuerOrg = "교육부전자서명인증센터 (EPKI)",
                                UsageDescription = "교육행정전자서명 교원용 (나이스/에듀파인)",
                                SystemType = CertSystemType.EPKI,
                                UserType = CertUserType.PublicSector,
                                ExtractedOids = new List<string>(extractedOids),
                                DetectionStage = "FormatTextFallback",
                                VerificationLog = $"[FormatTextFallback] 접두문자열=1.2.410.200005.2/100005 -> 체계=EPKI, 추출OID=[{oidsSummary}]"
                            });
                        }

                        if (rawFormatText.Contains("1.2.410.100003", StringComparison.OrdinalIgnoreCase))
                        {
                            return TraceAndReturn(new CertPolicyInfo
                            {
                                PolicyOid = "1.2.410.100003",
                                IssuerOrg = "국방전자서명인증센터 (MPKI)",
                                UsageDescription = "국방전자서명 군인/군무원용",
                                SystemType = CertSystemType.GPKI,
                                UserType = CertUserType.PublicSector,
                                ExtractedOids = new List<string>(extractedOids),
                                DetectionStage = "FormatTextFallback",
                                VerificationLog = $"[FormatTextFallback] 접두문자열=1.2.410.100003 -> 체계=GPKI(MPKI), 추출OID=[{oidsSummary}]"
                            });
                        }
                    }
                }
            }
            catch
            {
                // Format 파싱 실패 시 안전한 폴백 처리
            }

            // OID 확장 필드에서 매핑되지 않은 경우 Issuer/Subject 및 RawData 기반 강력한 추론
            var issuer = cert.Issuer ?? string.Empty;
            var subject = cert.Subject ?? string.Empty;
            var combined = $"{issuer} {subject}";
            string oidsText = extractedOids.Count > 0 ? string.Join(", ", extractedOids) : "없음";

            // GPKI (행정전자서명)
            if (combined.Contains("GPKI", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("정부공인", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("행정전자서명", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("행정안전부", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Government of Korea", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("대한민국정부", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("MOIS", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Government Root", StringComparison.OrdinalIgnoreCase))
            {
                return TraceAndReturn(new CertPolicyInfo
                {
                    IssuerOrg = "행정전자서명인증센터 (GPKI)",
                    UsageDescription = "행정전자서명 공무원용",
                    SystemType = CertSystemType.GPKI,
                    UserType = CertUserType.PublicSector,
                    ExtractedOids = new List<string>(extractedOids),
                    DetectionStage = "DnKeywordInference",
                    VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> DN 키워드 판별=GPKI"
                });
            }

            // EPKI (교육기관 전자서명)
            if (combined.Contains("EPKI", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("교육부", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("교육청", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("교육학술정보원", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("KERIS", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("나이스", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("NEIS", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("에듀파인", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("Korea Education", StringComparison.OrdinalIgnoreCase))
            {
                return TraceAndReturn(new CertPolicyInfo
                {
                    IssuerOrg = "교육부전자서명인증센터 (EPKI)",
                    UsageDescription = "교육행정전자서명 교원용",
                    SystemType = CertSystemType.EPKI,
                    UserType = CertUserType.PublicSector,
                    ExtractedOids = new List<string>(extractedOids),
                    DetectionStage = "DnKeywordInference",
                    VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> DN 키워드 판별=EPKI"
                });
            }

            // MPKI (국방전자서명)
            if (combined.Contains("MPKI", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("국방부", StringComparison.OrdinalIgnoreCase) ||
                combined.Contains("국방전자서명", StringComparison.OrdinalIgnoreCase))
            {
                return TraceAndReturn(new CertPolicyInfo
                {
                    IssuerOrg = "국방전자서명인증센터 (MPKI)",
                    UsageDescription = "국방전자서명 군인용",
                    SystemType = CertSystemType.GPKI,
                    UserType = CertUserType.PublicSector,
                    ExtractedOids = new List<string>(extractedOids),
                    DetectionStage = "DnKeywordInference",
                    VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> DN 키워드 판별=GPKI(MPKI)"
                });
            }

            // NPKI 5대 공인인증기관
            if (issuer.Contains("yessign", StringComparison.OrdinalIgnoreCase))
                return TraceAndReturn(new CertPolicyInfo { IssuerOrg = "금융결제원 (yessign)", UsageDescription = "은행/보험 공동인증서", SystemType = CertSystemType.NPKI, IsBankingSpecific = true, ExtractedOids = new List<string>(extractedOids), DetectionStage = "DnKeywordInference", VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> 발급기관(yessign) 판별=NPKI" });
            if (issuer.Contains("SignKorea", StringComparison.OrdinalIgnoreCase) || issuer.Contains("KOSCOM", StringComparison.OrdinalIgnoreCase) || issuer.Contains("코스콤", StringComparison.OrdinalIgnoreCase))
                return TraceAndReturn(new CertPolicyInfo { IssuerOrg = "코스콤 (SignKorea)", UsageDescription = "증권/보험 공동인증서", SystemType = CertSystemType.NPKI, ExtractedOids = new List<string>(extractedOids), DetectionStage = "DnKeywordInference", VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> 발급기관(SignKorea) 판별=NPKI" });
            if (issuer.Contains("KICA", StringComparison.OrdinalIgnoreCase) || issuer.Contains("한국정보인증", StringComparison.OrdinalIgnoreCase))
                return TraceAndReturn(new CertPolicyInfo { IssuerOrg = "한국정보인증 (KICA)", UsageDescription = "공동인증서", SystemType = CertSystemType.NPKI, ExtractedOids = new List<string>(extractedOids), DetectionStage = "DnKeywordInference", VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> 발급기관(KICA) 판별=NPKI" });
            if (issuer.Contains("CrossCert", StringComparison.OrdinalIgnoreCase) || issuer.Contains("한국전자인증", StringComparison.OrdinalIgnoreCase))
                return TraceAndReturn(new CertPolicyInfo { IssuerOrg = "한국전자인증 (CrossCert)", UsageDescription = "범용 공동인증서", SystemType = CertSystemType.NPKI, ExtractedOids = new List<string>(extractedOids), DetectionStage = "DnKeywordInference", VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> 발급기관(CrossCert) 판별=NPKI" });
            if (issuer.Contains("TradeSign", StringComparison.OrdinalIgnoreCase) || issuer.Contains("한국무역정보통신", StringComparison.OrdinalIgnoreCase))
                return TraceAndReturn(new CertPolicyInfo { IssuerOrg = "한국무역정보통신 (TradeSign)", UsageDescription = "무역/전자상거래용", SystemType = CertSystemType.NPKI, ExtractedOids = new List<string>(extractedOids), DetectionStage = "DnKeywordInference", VerificationLog = $"[DnKeywordInference] 정책OID 미일치(추출=[{oidsText}]) -> 발급기관(TradeSign) 판별=NPKI" });

            return TraceAndReturn(new CertPolicyInfo
            {
                IssuerOrg = cert.Issuer ?? "미확인",
                UsageDescription = "미확인 외부/시스템 인증서",
                SystemType = CertSystemType.Unknown,
                ExtractedOids = new List<string>(extractedOids),
                DetectionStage = "Unresolved",
                VerificationLog = $"[Unresolved] 정책OID·발급기관 미일치(추출OID=[{oidsText}]) -> Unknown(사용자 확인 필요)"
            });
        }
    }
}
