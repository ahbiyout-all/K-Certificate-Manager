using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KCert.Core.Parser
{
    /// <summary>
    /// PKCS#8 개인키 암호화 알고리즘 분석 결과
    /// </summary>
    public class KeyAnalysisResult
    {
        public bool IsValidAsn1 { get; set; }
        public bool IsEncrypted { get; set; } = true;
        public string AlgorithmName { get; set; } = "알 수 없음";
        public string AlgorithmOid { get; set; } = string.Empty;
        public string KdfName { get; set; } = string.Empty;
        public int IterationCount { get; set; }
        public string SaltHex { get; set; } = string.Empty;
        public string IvHex { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public string Description { get; set; } = string.Empty;
    }

    /// <summary>
    /// 대한민국 전자서명 개인키(signPri.key / kmPri.key) PKCS#8 암호화 구조 정밀 분석 엔진
    /// (KISA SEED, ARIA-128/256, 3DES, AES-128/256, PBKDF2/PBES2 파라미터 자체 식별)
    /// </summary>
    public static class KCertKeyAnalyzer
    {
        // -------------------------------------------------------------
        // 표준 및 한국형 대칭키 암호화 알고리즘 OID 매핑 테이블
        // -------------------------------------------------------------
        // KISA SEED-CBC
        public const string OidSeedCbc = "1.2.410.200004.1.4";
        public const string OidSeedCbcAlt = "1.2.410.200004.1.7";
        public const string OidPbeWithSha1AndSeedCbc = "1.2.410.200004.1.15";

        // KISA ARIA (RFC 5794 공식 OID 및 레거시 보조 OID)
        public const string OidAria128CbcOfficial = "1.2.410.200046.1.1.2";
        public const string OidAria192CbcOfficial = "1.2.410.200046.1.1.7";
        public const string OidAria256CbcOfficial = "1.2.410.200046.1.1.12";
        public const string OidAria128Cbc = "1.2.410.200004.1.11";
        public const string OidAria192Cbc = "1.2.410.200004.1.12";
        public const string OidAria256Cbc = "1.2.410.200004.1.13";

        // PKCS#5 PBES2 & PBKDF2 / scrypt
        public const string OidPbes2 = "1.2.840.113549.1.5.13";
        public const string OidPbkdf2 = "1.2.840.113549.1.5.12";
        public const string OidScrypt = "1.3.6.1.4.1.11591.4.11";
        public const string OidHmacSha1 = "1.2.840.113549.2.7";
        public const string OidHmacSha256 = "1.2.840.113549.2.9";

        // 3DES & AES
        public const string OidDesEde3Cbc = "1.2.840.113549.3.7";
        public const string OidAes128Cbc = "2.16.840.1.101.3.4.1.2";
        public const string OidAes192Cbc = "2.16.840.1.101.3.4.1.22";
        public const string OidAes256Cbc = "2.16.840.1.101.3.4.1.42";

        // RSA PKCS#1 Private Key (평문)
        public const string OidRsaEncryption = "1.2.840.113549.1.1.1";

        /// <summary>
        /// 개인키 파일(signPri.key)의 PKCS#8 ASN.1 구조를 정밀 분석하여 암호화 알고리즘 및 솔트 정보를 반환합니다.
        /// </summary>
        public static KeyAnalysisResult AnalyzeKeyFile(string keyFilePath)
        {
            if (string.IsNullOrWhiteSpace(keyFilePath) || !File.Exists(keyFilePath))
            {
                return new KeyAnalysisResult
                {
                    IsValidAsn1 = false,
                    Description = "개인키 파일이 디스크에 존재하지 않습니다."
                };
            }

            try
            {
                var fi = new FileInfo(keyFilePath);
                if (fi.Length <= 0 || fi.Length > 256 * 1024)
                {
                    return new KeyAnalysisResult
                    {
                        IsValidAsn1 = false,
                        FileSizeBytes = fi.Length,
                        Description = "개인키 파일 크기가 비정상적입니다."
                    };
                }

                byte[] keyBytes = File.ReadAllBytes(keyFilePath);
                return AnalyzeKeyBytes(keyBytes);
            }
            catch (Exception ex)
            {
                return new KeyAnalysisResult
                {
                    IsValidAsn1 = false,
                    Description = $"개인키 파싱 예외: {ex.Message}"
                };
            }
        }

        /// <summary>
        /// 개인키 바이트 배열을 파싱하여 알고리즘 및 PBES2 파라미터를 추출합니다.
        /// </summary>
        public static KeyAnalysisResult AnalyzeKeyBytes(byte[] keyBytes)
        {
            var result = new KeyAnalysisResult
            {
                FileSizeBytes = keyBytes.Length
            };

            var root = KCertAsn1Reader.Parse(keyBytes);
            if (root == null || root.Tag != Asn1Tags.Sequence)
            {
                result.IsValidAsn1 = false;
                result.Description = "유효한 ASN.1 SEQUENCE 헤더를 찾을 수 없습니다.";
                return result;
            }

            result.IsValidAsn1 = true;

            // 전체 OID 추출
            var allOids = KCertAsn1Reader.ExtractAllOids(keyBytes);

            // 1. PBES2 구조 검사
            bool isPbes2 = allOids.Contains(OidPbes2);
            if (isPbes2)
            {
                result.KdfName = allOids.Contains(OidScrypt) ? "scrypt" : "PBKDF2";
                result.IsEncrypted = true;

                // 세부 대칭키 암호화 알고리즘 식별
                if (allOids.Contains(OidSeedCbc) || allOids.Contains(OidSeedCbcAlt))
                {
                    result.AlgorithmName = "KISA SEED-CBC (128-bit)";
                    result.AlgorithmOid = allOids.Contains(OidSeedCbc) ? OidSeedCbc : OidSeedCbcAlt;
                }
                else if (allOids.Contains(OidAria128CbcOfficial) || allOids.Contains(OidAria128Cbc))
                {
                    result.AlgorithmName = "KISA ARIA-128-CBC";
                    result.AlgorithmOid = allOids.Contains(OidAria128CbcOfficial) ? OidAria128CbcOfficial : OidAria128Cbc;
                }
                else if (allOids.Contains(OidAria192CbcOfficial) || allOids.Contains(OidAria192Cbc))
                {
                    result.AlgorithmName = "KISA ARIA-192-CBC";
                    result.AlgorithmOid = allOids.Contains(OidAria192CbcOfficial) ? OidAria192CbcOfficial : OidAria192Cbc;
                }
                else if (allOids.Contains(OidAria256CbcOfficial) || allOids.Contains(OidAria256Cbc))
                {
                    result.AlgorithmName = "KISA ARIA-256-CBC";
                    result.AlgorithmOid = allOids.Contains(OidAria256CbcOfficial) ? OidAria256CbcOfficial : OidAria256Cbc;
                }
                else if (allOids.Contains(OidAes256Cbc))
                {
                    result.AlgorithmName = "AES-256-CBC";
                    result.AlgorithmOid = OidAes256Cbc;
                }
                else if (allOids.Contains(OidAes192Cbc))
                {
                    result.AlgorithmName = "AES-192-CBC";
                    result.AlgorithmOid = OidAes192Cbc;
                }
                else if (allOids.Contains(OidAes128Cbc))
                {
                    result.AlgorithmName = "AES-128-CBC";
                    result.AlgorithmOid = OidAes128Cbc;
                }
                else if (allOids.Contains(OidDesEde3Cbc))
                {
                    result.AlgorithmName = "Triple-DES (3DES-CBC)";
                    result.AlgorithmOid = OidDesEde3Cbc;
                }
                else
                {
                    result.AlgorithmName = "PBES2 표준 암호화";
                }
            }
            else if (allOids.Contains(OidPbeWithSha1AndSeedCbc))
            {
                result.AlgorithmName = "KISA SEED-CBC (PBES1 / pbeWithSHA1AndSEED-CBC)";
                result.AlgorithmOid = OidPbeWithSha1AndSeedCbc;
                result.KdfName = "PBKDF1 (SHA-1)";
                result.IsEncrypted = true;
            }
            else if (allOids.Contains(OidSeedCbc) || allOids.Contains(OidSeedCbcAlt))
            {
                result.AlgorithmName = "KISA SEED-CBC";
                result.AlgorithmOid = allOids.Contains(OidSeedCbc) ? OidSeedCbc : OidSeedCbcAlt;
                result.IsEncrypted = true;
            }
            else if (allOids.Contains(OidAria128CbcOfficial) || allOids.Contains(OidAria128Cbc))
            {
                result.AlgorithmName = "KISA ARIA-128-CBC";
                result.AlgorithmOid = allOids.Contains(OidAria128CbcOfficial) ? OidAria128CbcOfficial : OidAria128Cbc;
                result.IsEncrypted = true;
            }
            else if (allOids.Contains(OidAria192CbcOfficial) || allOids.Contains(OidAria192Cbc))
            {
                result.AlgorithmName = "KISA ARIA-192-CBC";
                result.AlgorithmOid = allOids.Contains(OidAria192CbcOfficial) ? OidAria192CbcOfficial : OidAria192Cbc;
                result.IsEncrypted = true;
            }
            else if (allOids.Contains(OidAria256CbcOfficial) || allOids.Contains(OidAria256Cbc))
            {
                result.AlgorithmName = "KISA ARIA-256-CBC";
                result.AlgorithmOid = allOids.Contains(OidAria256CbcOfficial) ? OidAria256CbcOfficial : OidAria256Cbc;
                result.IsEncrypted = true;
            }
            else if (allOids.Contains(OidRsaEncryption))
            {
                result.AlgorithmName = "RSA PKCS#1 (비암호화 평문 개인키)";
                result.AlgorithmOid = OidRsaEncryption;
                result.IsEncrypted = false;
            }
            else
            {
                result.AlgorithmName = "PKCS#8 암호화 개인키";
                result.IsEncrypted = true;
            }

            // PBES2 / PBES1 Salt, Iteration, IV 구조적 추출 시도
            try
            {
                ExtractEncryptionParameters(root, result);
            }
            catch { }

            result.Description = $"{result.AlgorithmName} | KDF: {(string.IsNullOrEmpty(result.KdfName) ? "표준" : result.KdfName)}{(result.IterationCount > 0 ? $" ({result.IterationCount}회)" : "")}";
            return result;
        }

        private static void ExtractEncryptionParameters(Asn1Node root, KeyAnalysisResult result)
        {
            if (root == null || root.Children.Count < 1) return;

            var encAlgSeq = root.Children[0];
            if (encAlgSeq.Tag != Asn1Tags.Sequence || encAlgSeq.Children.Count < 2) return;

            var outerParams = encAlgSeq.Children[1];
            if (outerParams.Tag != Asn1Tags.Sequence) return;

            // PBES2: SEQUENCE { kdf AlgorithmIdentifier, scheme AlgorithmIdentifier }
            if (outerParams.Children.Count >= 2 &&
                outerParams.Children[0].Tag == Asn1Tags.Sequence &&
                outerParams.Children[1].Tag == Asn1Tags.Sequence)
            {
                var kdfSeq = outerParams.Children[0];
                if (kdfSeq.Children.Count >= 2 && kdfSeq.Children[1].Tag == Asn1Tags.Sequence)
                {
                    var kdfParams = kdfSeq.Children[1];
                    if (kdfParams.Children.Count >= 1 && kdfParams.Children[0].Tag == Asn1Tags.OctetString)
                    {
                        result.SaltHex = ToLowerHex(kdfParams.Children[0].ContentBytes);
                    }
                    if (kdfParams.Children.Count >= 2 && kdfParams.Children[1].Tag == Asn1Tags.Integer &&
                        TryReadPositiveInt32(kdfParams.Children[1].ContentBytes, out int iter) && iter >= 1 && iter <= 10_000_000)
                    {
                        result.IterationCount = iter;
                    }
                }

                var schemeSeq = outerParams.Children[1];
                if (schemeSeq.Children.Count >= 2 && schemeSeq.Children[1].Tag == Asn1Tags.OctetString)
                {
                    result.IvHex = ToLowerHex(schemeSeq.Children[1].ContentBytes);
                }
                return;
            }

            // PBES1: PBEParameter ::= SEQUENCE { salt OCTET STRING, iterationCount INTEGER }
            if (outerParams.Children.Count >= 1 && outerParams.Children[0].Tag == Asn1Tags.OctetString)
            {
                result.SaltHex = ToLowerHex(outerParams.Children[0].ContentBytes);
            }
            if (outerParams.Children.Count >= 2 && outerParams.Children[1].Tag == Asn1Tags.Integer &&
                TryReadPositiveInt32(outerParams.Children[1].ContentBytes, out int pbeIter) && pbeIter >= 1 && pbeIter <= 10_000_000)
            {
                result.IterationCount = pbeIter;
            }
        }

        private static bool TryReadPositiveInt32(byte[] content, out int value)
        {
            value = 0;
            if (content == null || content.Length == 0 || (content[0] & 0x80) != 0) return false;
            int start = 0;
            while (start < content.Length - 1 && content[start] == 0x00) start++;
            if (content.Length - start > 4) return false;
            long acc = 0;
            for (int i = start; i < content.Length; i++)
            {
                acc = (acc << 8) | content[i];
            }
            if (acc > int.MaxValue) return false;
            value = (int)acc;
            return true;
        }

        private static string ToLowerHex(byte[] bytes) =>
            bytes == null || bytes.Length == 0 ? string.Empty : BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
    }
}
