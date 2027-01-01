using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using KCert.Core.Parser;

namespace KCert.Core.Vault
{
    /// <summary>
    /// PFX/PKCS#12 번들 작업 결과
    /// </summary>
    public record BundleOperationResult
    {
        public bool IsSuccess { get; init; }
        public string OutputPath { get; init; } = string.Empty;
        public string CommonName { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
    }

    /// <summary>
    /// 대한민국 전자서명 인증서(signCert.der + signPri.key)와 국제 표준 PKCS#12 (.pfx/.p12) 간의
    /// 상호 변환 및 패키징을 지원하는 순수 창작 보안 번들 엔진
    /// </summary>
    public static class CertBundleSecurityEngine
    {
        /// <summary>
        /// 인증서(X.509)의 공개키와 복호화된 RSA 개인키가 동일한 키 쌍인지 검증합니다.
        /// </summary>
        public static bool VerifyRsaKeyPairMatches(X509Certificate2 cert, RSA privateKey)
        {
            using var pubRsa = cert.GetRSAPublicKey();
            if (pubRsa == null) return false;

            var pubParams = pubRsa.ExportParameters(false);
            var privParams = privateKey.ExportParameters(false);

            return pubParams.Modulus != null &&
                   privParams.Modulus != null &&
                   CryptographicOperations.FixedTimeEquals(pubParams.Modulus, privParams.Modulus) &&
                   pubParams.Exponent != null &&
                   privParams.Exponent != null &&
                   CryptographicOperations.FixedTimeEquals(pubParams.Exponent, privParams.Exponent);
        }

        /// <summary>
        /// signCert.der 공개키와 signPri.key 개인키를 결합하여 표준 PFX (.pfx) 파일로 내보냅니다.
        /// 개인키 파일이 존재하는 경우 비밀번호 복호화 및 키 쌍 일치가 실패하면 오류를 반환합니다.
        /// (공개키 전용 추출이 반드시 필요한 경우에만 allowPublicKeyOnly=true 지정)
        /// </summary>
        public static BundleOperationResult ExportToPfx(
            string derPath,
            string keyPath,
            string pfxOutputPath,
            string pfxPassword,
            string? certPassword = null,
            bool allowPublicKeyOnly = false)
        {
            if (!File.Exists(derPath))
                return new BundleOperationResult { IsSuccess = false, Message = "signCert.der 파일이 존재하지 않습니다." };

            try
            {
                byte[] certBytes = File.ReadAllBytes(derPath);
                using var cert = new X509Certificate2(certBytes);

                bool hasKeyFile = !string.IsNullOrWhiteSpace(keyPath) && File.Exists(keyPath);
                var keyAnalysis = hasKeyFile ? KCertKeyAnalyzer.AnalyzeKeyFile(keyPath) : null;
                bool hasPrivateKeyAttached = false;
                string usedPassword = certPassword ?? pfxPassword;

                byte[] pfxBytes;

                if (hasKeyFile && !allowPublicKeyOnly)
                {
                    using var decryptedResult = KCert.Crypto.Engine.KCertPrivateKeyDecryptor.DecryptKeyFile(keyPath, usedPassword ?? string.Empty);
                    if (!decryptedResult.IsSuccess || decryptedResult.RsaInstance == null)
                    {
                        string reason = string.IsNullOrEmpty(usedPassword)
                            ? "개인키(signPri.key) 비밀번호를 입력해 주세요."
                            : $"개인키(signPri.key) 복호화에 실패했습니다. 비밀번호를 다시 확인해 주세요. ({decryptedResult.Message})";

                        return new BundleOperationResult
                        {
                            IsSuccess = false,
                            CommonName = cert.Subject,
                            Message = reason
                        };
                    }

                    if (!VerifyRsaKeyPairMatches(cert, decryptedResult.RsaInstance))
                    {
                        return new BundleOperationResult
                        {
                            IsSuccess = false,
                            CommonName = cert.Subject,
                            Message = "개인키(signPri.key)와 인증서(signCert.der)의 공개키가 일치하지 않습니다. 서로 다른 인증서 파일이 섞여 있을 수 있습니다."
                        };
                    }

                    using var certWithKey = cert.CopyWithPrivateKey(decryptedResult.RsaInstance);
                    pfxBytes = certWithKey.Export(X509ContentType.Pfx, pfxPassword);
                    hasPrivateKeyAttached = true;
                }
                else
                {
                    if (!allowPublicKeyOnly && !hasKeyFile)
                    {
                        return new BundleOperationResult
                        {
                            IsSuccess = false,
                            CommonName = cert.Subject,
                            Message = "개인키 파일(signPri.key)을 찾을 수 없어 서명 가능한 PFX를 생성할 수 없습니다."
                        };
                    }

                    pfxBytes = cert.Export(X509ContentType.Pfx, pfxPassword);
                }

                var outDir = Path.GetDirectoryName(pfxOutputPath);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                File.WriteAllBytes(pfxOutputPath, pfxBytes);

                string keyStatusMsg = hasPrivateKeyAttached
                    ? $"개인키 결합·검증 성공 ({keyAnalysis?.AlgorithmName ?? "SEED/ARIA"})"
                    : "공개키 전용 패키징 (개인키 미포함)";

                return new BundleOperationResult
                {
                    IsSuccess = true,
                    OutputPath = pfxOutputPath,
                    CommonName = cert.Subject,
                    Message = $"표준 PKCS#12 PFX 내보내기 완료 ({keyStatusMsg})"
                };
            }
            catch (Exception ex)
            {
                return new BundleOperationResult
                {
                    IsSuccess = false,
                    Message = $"PFX 내보내기 실패: {ex.Message}"
                };
            }
        }

        /// <summary>
        /// PFX (.pfx / .p12) 파일로부터 X.509 DER 인증서(signCert.der)를 추출합니다.
        /// </summary>
        public static BundleOperationResult ExtractDerFromPfx(
            string pfxPath,
            string pfxPassword,
            string outputDirectory)
        {
            if (!File.Exists(pfxPath))
                return new BundleOperationResult { IsSuccess = false, Message = "PFX 파일이 존재하지 않습니다." };

            var collection = new X509Certificate2Collection();
            try
            {
                collection.Import(pfxPath, pfxPassword, X509KeyStorageFlags.Exportable);
                X509Certificate2? cert = null;
                foreach (X509Certificate2 candidate in collection)
                {
                    if (candidate.HasPrivateKey)
                    {
                        cert = candidate;
                        break;
                    }
                    cert ??= candidate;
                }

                if (cert == null)
                {
                    return new BundleOperationResult
                    {
                        IsSuccess = false,
                        Message = "PFX 파일에서 추출할 인증서를 찾지 못했습니다."
                    };
                }

                if (!Directory.Exists(outputDirectory))
                {
                    Directory.CreateDirectory(outputDirectory);
                }

                byte[] derBytes = cert.Export(X509ContentType.Cert);
                string outDerPath = Path.Combine(outputDirectory, "signCert.der");
                File.WriteAllBytes(outDerPath, derBytes);

                return new BundleOperationResult
                {
                    IsSuccess = true,
                    OutputPath = outDerPath,
                    CommonName = cert.Subject,
                    Message = $"PFX에서 signCert.der 인증서 추출 성공"
                };
            }
            catch (Exception ex)
            {
                return new BundleOperationResult
                {
                    IsSuccess = false,
                    Message = $"PFX 인증서 추출 실패: {ex.Message}"
                };
            }
            finally
            {
                foreach (X509Certificate2 c in collection)
                {
                    c.Dispose();
                }
            }
        }
    }
}
