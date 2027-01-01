using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using KCert.Crypto.Ciphers;

namespace KCert.Crypto.Engine
{
    /// <summary>
    /// 개인키 복호화 및 RSA 인스턴스 복원 결과
    /// </summary>
    public class PrivateKeyDecryptionResult : IDisposable
    {
        public bool IsSuccess { get; set; }
        public RSA? RsaInstance { get; set; }
        public int KeySizeBits { get; set; }
        public string AlgorithmName { get; set; } = string.Empty;
        public string KdfName { get; set; } = string.Empty;
        public int IterationCount { get; set; }
        public string Message { get; set; } = string.Empty;
        public byte[]? DecryptedPlainBytes { get; set; }

        public void Dispose()
        {
            RsaInstance?.Dispose();
            RsaInstance = null;
            if (DecryptedPlainBytes != null)
            {
                CryptographicOperations.ZeroMemory(DecryptedPlainBytes);
                DecryptedPlainBytes = null;
            }
        }
    }

    /// <summary>
    /// 대한민국 NPKI, GPKI, EPKI 공인인증서 개인키(signPri.key) PKCS#8 암호화 구조를 정밀 분석하고
    /// 사용자 비밀번호 기반 KISA SEED-128, ARIA, 3DES, AES 복호화를 수행하여 순수 RSA 키를 복원하는 순수 창작 엔진
    /// (BouncyCastle 등 외부 종속성 0%)
    /// </summary>
    public static class KCertPrivateKeyDecryptor
    {
        // KISA SEED & ARIA OID
        public const string OidSeedCbc = "1.2.410.200004.1.4";
        public const string OidSeedCbcAlt = "1.2.410.200004.1.7";
        public const string OidPbeWithSha1AndSeedCbc = "1.2.410.200004.1.15";
        public const string OidAria128CbcOfficial = "1.2.410.200046.1.1.2";
        public const string OidAria192CbcOfficial = "1.2.410.200046.1.1.7";
        public const string OidAria256CbcOfficial = "1.2.410.200046.1.1.12";
        public const string OidAria128Cbc = "1.2.410.200004.1.11";
        public const string OidAria192Cbc = "1.2.410.200004.1.12";
        public const string OidAria256Cbc = "1.2.410.200004.1.13";

        // PKCS#5 PBES2, PBKDF2 & KDFs
        public const string OidPbes2 = "1.2.840.113549.1.5.13";
        public const string OidPbkdf2 = "1.2.840.113549.1.5.12";
        public const string OidScrypt = "1.3.6.1.4.1.11591.4.11";
        public const string OidHmacSha1 = "1.2.840.113549.2.7";
        public const string OidHmacSha256 = "1.2.840.113549.2.9";
        public const string OidHmacSha384 = "1.2.840.113549.2.10";
        public const string OidHmacSha512 = "1.2.840.113549.2.11";

        // 3DES & AES
        public const string OidDesEde3Cbc = "1.2.840.113549.3.7";
        public const string OidAes128Cbc = "2.16.840.1.101.3.4.1.2";
        public const string OidAes256Cbc = "2.16.840.1.101.3.4.1.42";

        // RSA PKCS#1 OID
        public const string OidRsaEncryption = "1.2.840.113549.1.1.1";

        /// <summary>
        /// 파일 경로로부터 개인키를 읽어 복호화를 수행합니다.
        /// </summary>
        public static PrivateKeyDecryptionResult DecryptKeyFile(string keyFilePath, string password)
        {
            if (string.IsNullOrWhiteSpace(keyFilePath) || !File.Exists(keyFilePath))
            {
                return new PrivateKeyDecryptionResult
                {
                    IsSuccess = false,
                    Message = "개인키 파일(signPri.key)이 디스크에 존재하지 않습니다."
                };
            }

            try
            {
                byte[] keyBytes = File.ReadAllBytes(keyFilePath);
                return DecryptKeyBytes(keyBytes, password);
            }
            catch (Exception ex)
            {
                return new PrivateKeyDecryptionResult
                {
                    IsSuccess = false,
                    Message = $"개인키 파일 읽기 예외: {ex.Message}"
                };
            }
        }

        /// <summary>
        /// PKCS#8 바이너리 바이트 배열과 사용자 비밀번호를 받아 RSA 개인키를 복원합니다.
        /// </summary>
        public static PrivateKeyDecryptionResult DecryptKeyBytes(byte[] keyBytes, string password)
        {
            var result = new PrivateKeyDecryptionResult();

            if (keyBytes == null || keyBytes.Length < 32)
            {
                result.IsSuccess = false;
                result.Message = "개인키 파일 크기가 너무 작아 유효하지 않습니다.";
                return result;
            }

            // 1. 평문 RSA 키인지 확인 (SEQUENCE 태그로 시작하고 비암호화인 경우)
            try
            {
                var rsaDirect = RSA.Create();
                try
                {
                    rsaDirect.ImportPkcs8PrivateKey(keyBytes, out _);
                    result.IsSuccess = true;
                    result.RsaInstance = rsaDirect;
                    result.KeySizeBits = rsaDirect.KeySize;
                    result.AlgorithmName = "RSA (비암호화 평문 개인키)";
                    result.Message = $"비암호화 개인키 복원 성공 ({rsaDirect.KeySize}비트)";
                    return result;
                }
                catch
                {
                    try
                    {
                        rsaDirect.ImportRSAPrivateKey(keyBytes, out _);
                        result.IsSuccess = true;
                        result.RsaInstance = rsaDirect;
                        result.KeySizeBits = rsaDirect.KeySize;
                        result.AlgorithmName = "RSA PKCS#1 (비암호화 평문)";
                        result.Message = $"PKCS#1 평문 개인키 복원 성공 ({rsaDirect.KeySize}비트)";
                        return result;
                    }
                    catch
                    {
                        rsaDirect.Dispose();
                    }
                }
            }
            catch { }

            // 2. PKCS#8 EncryptedPrivateKeyInfo 파싱
            try
            {
                var parsedParams = ParseEncryptedPrivateKeyInfo(keyBytes);
                if (parsedParams == null)
                {
                    result.IsSuccess = false;
                    result.Message = "PKCS#8 암호화 구조를 해석할 수 없습니다.";
                    return result;
                }

                result.AlgorithmName = parsedParams.AlgorithmName;
                result.KdfName = parsedParams.KdfName;
                result.IterationCount = parsedParams.IterationCount;

                if (!string.IsNullOrEmpty(parsedParams.ErrorMessage))
                {
                    result.IsSuccess = false;
                    result.Message = parsedParams.ErrorMessage;
                    return result;
                }

                if (string.IsNullOrEmpty(parsedParams.AlgorithmOid))
                {
                    result.IsSuccess = false;
                    result.Message = "지원하지 않는 개인키 암호화 알고리즘입니다. (지원: SEED-CBC, ARIA-128/192/256-CBC, AES-128/256-CBC, 3DES-CBC)";
                    return result;
                }

                // 3. PBKDF2 키 유도 (Password + Salt + Iterations + HashAlgorithm)
                byte[] passwordBytes = Encoding.UTF8.GetBytes(password ?? string.Empty);
                byte[] derivedKey;
                try
                {
                    int keyLen = parsedParams.KeyLengthBytes;
                    if (keyLen <= 0) keyLen = 16; // 기본 SEED/ARIA-128/AES-128: 16바이트

                    derivedKey = Rfc2898DeriveBytes.Pbkdf2(
                        passwordBytes,
                        parsedParams.Salt,
                        parsedParams.IterationCount,
                        parsedParams.HashAlgorithm,
                        keyLen);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(passwordBytes);
                }

                // 4. 대칭키 알고리즘별 복호화 실행
                byte[] decryptedBytes;
                try
                {
                    if (parsedParams.AlgorithmOid == OidSeedCbc || parsedParams.AlgorithmOid == OidSeedCbcAlt)
                    {
                        decryptedBytes = KisaSeedEngine.DecryptCbc(parsedParams.Ciphertext, derivedKey, parsedParams.Iv);
                    }
                    else if (IsAriaOid(parsedParams.AlgorithmOid))
                    {
                        decryptedBytes = KisaAriaEngine.DecryptCbc(parsedParams.Ciphertext, derivedKey, parsedParams.Iv);
                    }
                    else if (parsedParams.AlgorithmOid == OidDesEde3Cbc)
                    {
                        using var des = TripleDES.Create();
                        des.Key = derivedKey;
                        des.IV = parsedParams.Iv;
                        des.Mode = CipherMode.CBC;
                        des.Padding = PaddingMode.PKCS7;
                        using var decryptor = des.CreateDecryptor();
                        decryptedBytes = decryptor.TransformFinalBlock(parsedParams.Ciphertext, 0, parsedParams.Ciphertext.Length);
                    }
                    else if (parsedParams.AlgorithmOid == OidAes128Cbc || parsedParams.AlgorithmOid == OidAes256Cbc)
                    {
                        using var aes = Aes.Create();
                        aes.Key = derivedKey;
                        aes.IV = parsedParams.Iv;
                        aes.Mode = CipherMode.CBC;
                        aes.Padding = PaddingMode.PKCS7;
                        using var decryptor = aes.CreateDecryptor();
                        decryptedBytes = decryptor.TransformFinalBlock(parsedParams.Ciphertext, 0, parsedParams.Ciphertext.Length);
                    }
                    else
                    {
                        result.IsSuccess = false;
                        result.Message = $"지원하지 않는 개인키 암호화 알고리즘입니다. (OID: {parsedParams.AlgorithmOid})";
                        return result;
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(derivedKey);
                }

                result.DecryptedPlainBytes = decryptedBytes;

                // 5. 복호화된 개인키를 RSA 객체로 로드
                var rsa = RSA.Create();
                try
                {
                    try
                    {
                        rsa.ImportPkcs8PrivateKey(decryptedBytes, out _);
                    }
                    catch
                    {
                        // PKCS#8이 실패하면 내부 PKCS#1 RSAPrivateKey 직접 로드 시도
                        rsa.ImportRSAPrivateKey(decryptedBytes, out _);
                    }
                }
                catch
                {
                    rsa.Dispose();
                    throw;
                }

                result.IsSuccess = true;
                result.RsaInstance = rsa;
                result.KeySizeBits = rsa.KeySize;
                result.Message = $"인증서 개인키 복호화 성공 ({result.AlgorithmName}, {rsa.KeySize}비트 RSA)";
                return result;
            }
            catch (CryptographicException)
            {
                result.IsSuccess = false;
                result.Message = "인증서 비밀번호가 일치하지 않거나 암호화 패딩이 손상되었습니다.";
                return result;
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.Message = $"개인키 복호화 실패: {ex.Message}";
                return result;
            }
        }

        private static bool IsAriaOid(string oid) =>
            oid == OidAria128CbcOfficial || oid == OidAria192CbcOfficial || oid == OidAria256CbcOfficial ||
            oid == OidAria128Cbc || oid == OidAria192Cbc || oid == OidAria256Cbc;

        private class ParsedKeyParameters
        {
            public string AlgorithmOid { get; set; } = string.Empty;
            public string AlgorithmName { get; set; } = "알 수 없음";
            public string KdfName { get; set; } = "PBKDF2";
            public HashAlgorithmName HashAlgorithm { get; set; } = HashAlgorithmName.SHA1;
            public int KeyLengthBytes { get; set; } = 16;
            public byte[] Salt { get; set; } = Array.Empty<byte>();
            public int IterationCount { get; set; } = 2048;
            public byte[] Iv { get; set; } = Array.Empty<byte>();
            public byte[] Ciphertext { get; set; } = Array.Empty<byte>();
            public string ErrorMessage { get; set; } = string.Empty;
        }

        private readonly struct DerElement
        {
            public byte Tag { get; init; }
            public int ContentOffset { get; init; }
            public int ContentLength { get; init; }
            public int EndOffset => ContentOffset + ContentLength;
        }

        /// <summary>
        /// PKCS#8 EncryptedPrivateKeyInfo ASN.1 DER 구조를 정확히 TLV 순회하여 KDF, 알고리즘, Salt, 반복 횟수, IV, 암호문을 추출합니다.
        /// </summary>
        private static ParsedKeyParameters? ParseEncryptedPrivateKeyInfo(byte[] keyBytes)
        {
            try
            {
                int rootOffset = 0;
                if (!TryReadElement(keyBytes, ref rootOffset, keyBytes.Length, out var root) || root.Tag != 0x30)
                    return null;

                // EncryptedPrivateKeyInfo ::= SEQUENCE { encryptionAlgorithm AlgorithmIdentifier, encryptedData OCTET STRING }
                int topCur = root.ContentOffset;
                if (!TryReadElement(keyBytes, ref topCur, root.EndOffset, out var encAlgSeq) || encAlgSeq.Tag != 0x30)
                    return null;
                if (!TryReadElement(keyBytes, ref topCur, root.EndOffset, out var encDataOctet) || encDataOctet.Tag != 0x04 || encDataOctet.ContentLength <= 0)
                    return null;

                var param = new ParsedKeyParameters
                {
                    Ciphertext = SliceBytes(keyBytes, encDataOctet.ContentOffset, encDataOctet.ContentLength)
                };

                // AlgorithmIdentifier ::= SEQUENCE { algorithm OBJECT IDENTIFIER, parameters ANY OPTIONAL }
                int algCur = encAlgSeq.ContentOffset;
                if (!TryReadElement(keyBytes, ref algCur, encAlgSeq.EndOffset, out var outerAlgOidEl) || outerAlgOidEl.Tag != 0x06)
                    return null;
                string outerAlgOid = DecodeOid(keyBytes, outerAlgOidEl.ContentOffset, outerAlgOidEl.ContentLength);

                // Case 1: PBES1 pbeWithSHA1AndSEED-CBC (1.2.410.200004.1.15)
                if (outerAlgOid == OidPbeWithSha1AndSeedCbc)
                {
                    param.AlgorithmOid = OidPbeWithSha1AndSeedCbc;
                    param.AlgorithmName = "KISA SEED-CBC (PBES1 / pbeWithSHA1AndSEED-CBC)";
                    param.KdfName = "PBKDF1 (SHA-1)";
                    param.HashAlgorithm = HashAlgorithmName.SHA1;
                    param.KeyLengthBytes = 16;

                    if (TryReadElement(keyBytes, ref algCur, encAlgSeq.EndOffset, out var pbeParamsSeq) && pbeParamsSeq.Tag == 0x30)
                    {
                        int pCur = pbeParamsSeq.ContentOffset;
                        if (TryReadElement(keyBytes, ref pCur, pbeParamsSeq.EndOffset, out var saltEl) && saltEl.Tag == 0x04)
                        {
                            param.Salt = SliceBytes(keyBytes, saltEl.ContentOffset, saltEl.ContentLength);
                        }
                        if (TryReadElement(keyBytes, ref pCur, pbeParamsSeq.EndOffset, out var iterEl) && iterEl.Tag == 0x02 &&
                            TryReadPositiveInt32(keyBytes, iterEl.ContentOffset, iterEl.ContentLength, out int pbeIter))
                        {
                            param.IterationCount = pbeIter;
                        }
                    }

                    param.ErrorMessage = "구형 PBES1 (pbeWithSHA1AndSEED-CBC, OID 1.2.410.200004.1.15) 방식의 개인키는 현재 직접 복호화를 지원하지 않습니다. 인증기관 프로그램에서 PFX 또는 PBES2 형식으로 재내보낸 뒤 이용해 주세요.";
                    return param;
                }

                // Case 2: PBES2 (1.2.840.113549.1.5.13)
                if (outerAlgOid != OidPbes2)
                {
                    param.AlgorithmOid = outerAlgOid;
                    param.AlgorithmName = $"미지원 암호화 스킴 ({outerAlgOid})";
                    param.ErrorMessage = $"지원하지 않는 PKCS#8 암호화 스킴입니다. (OID: {outerAlgOid})";
                    return param;
                }

                if (!TryReadElement(keyBytes, ref algCur, encAlgSeq.EndOffset, out var pbes2ParamsSeq) || pbes2ParamsSeq.Tag != 0x30)
                    return null;

                // PBES2-params ::= SEQUENCE { keyDerivationFunc AlgorithmIdentifier, encryptionScheme AlgorithmIdentifier }
                int p2Cur = pbes2ParamsSeq.ContentOffset;
                if (!TryReadElement(keyBytes, ref p2Cur, pbes2ParamsSeq.EndOffset, out var kdfSeq) || kdfSeq.Tag != 0x30)
                    return null;
                if (!TryReadElement(keyBytes, ref p2Cur, pbes2ParamsSeq.EndOffset, out var schemeSeq) || schemeSeq.Tag != 0x30)
                    return null;

                // 2a. Parse keyDerivationFunc
                int kdfCur = kdfSeq.ContentOffset;
                if (!TryReadElement(keyBytes, ref kdfCur, kdfSeq.EndOffset, out var kdfOidEl) || kdfOidEl.Tag != 0x06)
                    return null;
                string kdfOid = DecodeOid(keyBytes, kdfOidEl.ContentOffset, kdfOidEl.ContentLength);

                if (kdfOid == OidScrypt)
                {
                    param.KdfName = "scrypt";
                    param.ErrorMessage = "지원하지 않는 키 유도 방식(scrypt)입니다. 현재 PBKDF2 기반 개인키만 복호화할 수 있습니다.";
                    return param;
                }
                if (kdfOid != OidPbkdf2)
                {
                    param.KdfName = kdfOid;
                    param.ErrorMessage = $"지원하지 않는 키 유도 방식(KDF)입니다. (OID: {kdfOid})";
                    return param;
                }

                param.KdfName = "PBKDF2";
                param.HashAlgorithm = HashAlgorithmName.SHA1; // RFC 8018 default PRF

                int explicitKeyLen = 0;
                if (!TryReadElement(keyBytes, ref kdfCur, kdfSeq.EndOffset, out var pbkdf2ParamsSeq) || pbkdf2ParamsSeq.Tag != 0x30)
                    return null;

                // PBKDF2-params ::= SEQUENCE { salt CHOICE, iterationCount INTEGER, keyLength INTEGER OPTIONAL, prf AlgorithmIdentifier OPTIONAL }
                int pkCur = pbkdf2ParamsSeq.ContentOffset;
                if (!TryReadElement(keyBytes, ref pkCur, pbkdf2ParamsSeq.EndOffset, out var pbkdf2SaltEl) || pbkdf2SaltEl.Tag != 0x04)
                {
                    param.ErrorMessage = "PBKDF2 Salt 파라미터를 해석할 수 없습니다.";
                    return param;
                }
                param.Salt = SliceBytes(keyBytes, pbkdf2SaltEl.ContentOffset, pbkdf2SaltEl.ContentLength);

                if (!TryReadElement(keyBytes, ref pkCur, pbkdf2ParamsSeq.EndOffset, out var iterCountEl) || iterCountEl.Tag != 0x02 ||
                    !TryReadPositiveInt32(keyBytes, iterCountEl.ContentOffset, iterCountEl.ContentLength, out int iterCount) ||
                    iterCount < 1 || iterCount > 10_000_000)
                {
                    param.ErrorMessage = "PBKDF2 반복 횟수(iterationCount) 파라미터가 유효하지 않습니다.";
                    return param;
                }
                param.IterationCount = iterCount;

                while (pkCur < pbkdf2ParamsSeq.EndOffset)
                {
                    if (!TryReadElement(keyBytes, ref pkCur, pbkdf2ParamsSeq.EndOffset, out var optEl))
                        break;

                    if (optEl.Tag == 0x02)
                    {
                        if (TryReadPositiveInt32(keyBytes, optEl.ContentOffset, optEl.ContentLength, out int klen) && klen > 0)
                        {
                            explicitKeyLen = klen;
                        }
                    }
                    else if (optEl.Tag == 0x30)
                    {
                        int prfCur = optEl.ContentOffset;
                        if (TryReadElement(keyBytes, ref prfCur, optEl.EndOffset, out var prfOidEl) && prfOidEl.Tag == 0x06)
                        {
                            string prfOid = DecodeOid(keyBytes, prfOidEl.ContentOffset, prfOidEl.ContentLength);
                            param.HashAlgorithm = prfOid switch
                            {
                                OidHmacSha512 => HashAlgorithmName.SHA512,
                                OidHmacSha384 => HashAlgorithmName.SHA384,
                                OidHmacSha256 => HashAlgorithmName.SHA256,
                                OidHmacSha1 => HashAlgorithmName.SHA1,
                                _ => default
                            };
                            if (param.HashAlgorithm == default)
                            {
                                param.ErrorMessage = $"지원하지 않는 PBKDF2 해시(PRF) 알고리즘입니다. (OID: {prfOid})";
                                return param;
                            }
                        }
                    }
                }

                // 2b. Parse encryptionScheme
                int scCur = schemeSeq.ContentOffset;
                if (!TryReadElement(keyBytes, ref scCur, schemeSeq.EndOffset, out var cipherOidEl) || cipherOidEl.Tag != 0x06)
                    return null;
                string cipherOid = DecodeOid(keyBytes, cipherOidEl.ContentOffset, cipherOidEl.ContentLength);

                int requiredIvLen = 16;
                switch (cipherOid)
                {
                    case OidSeedCbc:
                        param.AlgorithmOid = OidSeedCbc;
                        param.AlgorithmName = "KISA SEED-CBC (128-bit)";
                        param.KeyLengthBytes = 16;
                        break;
                    case OidSeedCbcAlt:
                        param.AlgorithmOid = OidSeedCbcAlt;
                        param.AlgorithmName = "KISA SEED-CBC (128-bit Alt)";
                        param.KeyLengthBytes = 16;
                        break;
                    case OidAria128CbcOfficial:
                    case OidAria128Cbc:
                        param.AlgorithmOid = cipherOid;
                        param.AlgorithmName = "KISA ARIA-128-CBC";
                        param.KeyLengthBytes = 16;
                        break;
                    case OidAria192CbcOfficial:
                    case OidAria192Cbc:
                        param.AlgorithmOid = cipherOid;
                        param.AlgorithmName = "KISA ARIA-192-CBC";
                        param.KeyLengthBytes = 24;
                        break;
                    case OidAria256CbcOfficial:
                    case OidAria256Cbc:
                        param.AlgorithmOid = cipherOid;
                        param.AlgorithmName = "KISA ARIA-256-CBC";
                        param.KeyLengthBytes = 32;
                        break;
                    case OidAes128Cbc:
                        param.AlgorithmOid = OidAes128Cbc;
                        param.AlgorithmName = "AES-128-CBC";
                        param.KeyLengthBytes = 16;
                        break;
                    case OidAes256Cbc:
                        param.AlgorithmOid = OidAes256Cbc;
                        param.AlgorithmName = "AES-256-CBC";
                        param.KeyLengthBytes = 32;
                        break;
                    case OidDesEde3Cbc:
                        param.AlgorithmOid = OidDesEde3Cbc;
                        param.AlgorithmName = "Triple-DES (3DES-CBC)";
                        param.KeyLengthBytes = 24;
                        requiredIvLen = 8;
                        break;
                    default:
                        param.AlgorithmOid = string.Empty;
                        param.AlgorithmName = $"미지원 암호화 알고리즘 ({cipherOid})";
                        param.KeyLengthBytes = 0;
                        param.ErrorMessage = $"지원하지 않는 개인키 암호화 알고리즘입니다. (OID: {cipherOid} / 지원: SEED-CBC, ARIA-128/192/256-CBC, AES-128/256-CBC, 3DES-CBC)";
                        return param;
                }

                if (explicitKeyLen > 0 && explicitKeyLen != param.KeyLengthBytes)
                {
                    param.ErrorMessage = $"PBKDF2 keyLength({explicitKeyLen})가 알고리즘 키 길이({param.KeyLengthBytes})와 일치하지 않습니다.";
                    return param;
                }

                if (TryReadElement(keyBytes, ref scCur, schemeSeq.EndOffset, out var ivEl) && ivEl.Tag == 0x04)
                {
                    if (ivEl.ContentLength != requiredIvLen)
                    {
                        param.ErrorMessage = $"암호화 IV 길이({ivEl.ContentLength}바이트)가 알고리즘 요구 길이({requiredIvLen}바이트)와 일치하지 않습니다.";
                        return param;
                    }
                    param.Iv = SliceBytes(keyBytes, ivEl.ContentOffset, ivEl.ContentLength);
                }
                else
                {
                    param.ErrorMessage = "암호화 초기화 벡터(IV) 파라미터를 찾을 수 없습니다.";
                    return param;
                }

                return param;
            }
            catch
            {
                return null;
            }
        }

        private static bool TryReadElement(byte[] data, ref int offset, int limit, out DerElement element)
        {
            element = default;
            if (offset >= limit || offset < 0 || limit > data.Length) return false;

            byte tag = data[offset++];
            int length = ReadLength(data, ref offset, limit);
            if (length < 0 || offset + length > limit) return false;

            element = new DerElement
            {
                Tag = tag,
                ContentOffset = offset,
                ContentLength = length
            };
            offset += length;
            return true;
        }

        private static int ReadLength(byte[] data, ref int offset, int limit)
        {
            if (offset >= limit) return -1;
            byte lenByte = data[offset++];
            if ((lenByte & 0x80) == 0)
            {
                return lenByte;
            }

            int numOctets = lenByte & 0x7F;
            if (numOctets <= 0 || numOctets > 4 || offset + numOctets > limit)
                return -1;

            int length = 0;
            for (int i = 0; i < numOctets; i++)
            {
                length = (length << 8) | data[offset++];
            }
            return length;
        }

        private static bool TryReadPositiveInt32(byte[] data, int offset, int length, out int value)
        {
            value = 0;
            if (length <= 0 || offset + length > data.Length) return false;
            if ((data[offset] & 0x80) != 0) return false; // negative

            int start = offset;
            int remaining = length;
            while (remaining > 1 && data[start] == 0x00)
            {
                start++;
                remaining--;
            }
            if (remaining > 4) return false;

            long acc = 0;
            for (int i = 0; i < remaining; i++)
            {
                acc = (acc << 8) | data[start + i];
            }
            if (acc > int.MaxValue) return false;
            value = (int)acc;
            return true;
        }

        private static byte[] SliceBytes(byte[] data, int offset, int length)
        {
            byte[] slice = new byte[length];
            Buffer.BlockCopy(data, offset, slice, 0, length);
            return slice;
        }

        private static string DecodeOid(byte[] data, int offset, int length)
        {
            if (length <= 0 || offset + length > data.Length) return string.Empty;

            var sb = new StringBuilder();
            byte first = data[offset];
            int firstNode = Math.Min(first / 40, 2);
            int secondNode = first - (firstNode * 40);
            sb.Append(firstNode).Append('.').Append(secondNode);

            long currentValue = 0;
            for (int i = 1; i < length; i++)
            {
                byte b = data[offset + i];
                currentValue = (currentValue << 7) | (long)(b & 0x7F);
                if ((b & 0x80) == 0)
                {
                    sb.Append('.').Append(currentValue);
                    currentValue = 0;
                }
            }

            return sb.ToString();
        }
    }
}
