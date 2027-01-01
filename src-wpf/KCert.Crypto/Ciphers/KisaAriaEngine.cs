using System;
using System.Security.Cryptography;

namespace KCert.Crypto.Ciphers
{
    /// <summary>
    /// 대한민국 국가 표준 128비트 블록 암호 알고리즘 ARIA (KS X 1213 / RFC 5794)
    /// 외부 의존성 없는 순수 C# 구현체
    /// 대한민국 전자서명 개인키(signPri.key) ARIA-128/192/256-CBC 복호화 핵심 엔진
    /// </summary>
    public static class KisaAriaEngine
    {
        public const int BlockSizeBytes = 16;

        // RFC 5794 공식 S-box S1 (AES S-box 동일)
        private static readonly byte[] S1 = new byte[256]
        {
            0x63, 0x7C, 0x77, 0x7B, 0xF2, 0x6B, 0x6F, 0xC5, 0x30, 0x01, 0x67, 0x2B, 0xFE, 0xD7, 0xAB, 0x76,
            0xCA, 0x82, 0xC9, 0x7D, 0xFA, 0x59, 0x47, 0xF0, 0xAD, 0xD4, 0xA2, 0xAF, 0x9C, 0xA4, 0x72, 0xC0,
            0xB7, 0xFD, 0x93, 0x26, 0x36, 0x3F, 0xF7, 0xCC, 0x34, 0xA5, 0xE5, 0xF1, 0x71, 0xD8, 0x31, 0x15,
            0x04, 0xC7, 0x23, 0xC3, 0x18, 0x96, 0x05, 0x9A, 0x07, 0x12, 0x80, 0xE2, 0xEB, 0x27, 0xB2, 0x75,
            0x09, 0x83, 0x2C, 0x1A, 0x1B, 0x6E, 0x5A, 0xA0, 0x52, 0x3B, 0xD6, 0xB3, 0x29, 0xE3, 0x2F, 0x84,
            0x53, 0xD1, 0x00, 0xED, 0x20, 0xFC, 0xB1, 0x5B, 0x6A, 0xCB, 0xBE, 0x39, 0x4A, 0x4C, 0x58, 0xCF,
            0xD0, 0xEF, 0xAA, 0xFB, 0x43, 0x4D, 0x33, 0x85, 0x45, 0xF9, 0x02, 0x7F, 0x50, 0x3C, 0x9F, 0xA8,
            0x51, 0xA3, 0x40, 0x8F, 0x92, 0x9D, 0x38, 0xF5, 0xBC, 0xB6, 0xDA, 0x21, 0x10, 0xFF, 0xF3, 0xD2,
            0xCD, 0x0C, 0x13, 0xEC, 0x5F, 0x97, 0x44, 0x17, 0xC4, 0xA7, 0x7E, 0x3D, 0x64, 0x5D, 0x19, 0x73,
            0x60, 0x81, 0x4F, 0xDC, 0x22, 0x2A, 0x90, 0x88, 0x46, 0xEE, 0xB8, 0x14, 0xDE, 0x5E, 0x0B, 0xDB,
            0xE0, 0x32, 0x3A, 0x0A, 0x49, 0x06, 0x24, 0x5C, 0xC2, 0xD3, 0xAC, 0x62, 0x91, 0x95, 0xE4, 0x79,
            0xE7, 0xC8, 0x37, 0x6D, 0x8D, 0xD5, 0x4E, 0xA9, 0x6C, 0x56, 0xF4, 0xEA, 0x65, 0x7A, 0xAE, 0x08,
            0xBA, 0x78, 0x25, 0x2E, 0x1C, 0xA6, 0xB4, 0xC6, 0xE8, 0xDD, 0x74, 0x1F, 0x4B, 0xBD, 0x8B, 0x8A,
            0x70, 0x3E, 0xB5, 0x66, 0x48, 0x03, 0xF6, 0x0E, 0x61, 0x35, 0x57, 0xB9, 0x86, 0xC1, 0x1D, 0x9E,
            0xE1, 0xF8, 0x98, 0x11, 0x69, 0xD9, 0x8E, 0x94, 0x9B, 0x1E, 0x87, 0xE9, 0xCE, 0x55, 0x28, 0xDF,
            0x8C, 0xA1, 0x89, 0x0D, 0xBF, 0xE6, 0x42, 0x68, 0x41, 0x99, 0x2D, 0x0F, 0xB0, 0x54, 0xBB, 0x16
        };

        // RFC 5794 공식 S-box S2
        private static readonly byte[] S2 = new byte[256]
        {
            0xE2, 0x4E, 0x54, 0xFC, 0x94, 0xC2, 0x4A, 0xCC, 0x62, 0x0D, 0x6A, 0x46, 0x3C, 0x4D, 0x8B, 0xD1,
            0x5E, 0xFA, 0x64, 0xCB, 0xB4, 0x97, 0xBE, 0x2B, 0xBC, 0x77, 0x2E, 0x03, 0xD3, 0x19, 0x59, 0xC1,
            0x1D, 0x06, 0x41, 0x6B, 0x55, 0xF0, 0x99, 0x69, 0xEA, 0x9C, 0x18, 0xAE, 0x63, 0xDF, 0xE7, 0xBB,
            0x00, 0x73, 0x66, 0xFB, 0x96, 0x4C, 0x85, 0xE4, 0x3A, 0x09, 0x45, 0xAA, 0x0F, 0xEE, 0x10, 0xEB,
            0x2D, 0x7F, 0xF4, 0x29, 0xAC, 0xCF, 0xAD, 0x91, 0x8D, 0x78, 0xC8, 0x95, 0xF9, 0x2F, 0xCE, 0xCD,
            0x08, 0x7A, 0x88, 0x38, 0x5C, 0x83, 0x2A, 0x28, 0x47, 0xDB, 0xB8, 0xC7, 0x93, 0xA4, 0x12, 0x53,
            0xFF, 0x87, 0x0E, 0x31, 0x36, 0x21, 0x58, 0x48, 0x01, 0x8E, 0x37, 0x74, 0x32, 0xCA, 0xE9, 0xB1,
            0xB7, 0xAB, 0x0C, 0xD7, 0xC4, 0x56, 0x42, 0x26, 0x07, 0x98, 0x60, 0xD9, 0xB6, 0xB9, 0x11, 0x40,
            0xEC, 0x20, 0x8C, 0xBD, 0xA0, 0xC9, 0x84, 0x04, 0x49, 0x23, 0xF1, 0x4F, 0x50, 0x1F, 0x13, 0xDC,
            0xD8, 0xC0, 0x9E, 0x57, 0xE3, 0xC3, 0x7B, 0x65, 0x3B, 0x02, 0x8F, 0x3E, 0xE8, 0x25, 0x92, 0xE5,
            0x15, 0xDD, 0xFD, 0x17, 0xA9, 0xBF, 0xD4, 0x9A, 0x7E, 0xC5, 0x39, 0x67, 0xFE, 0x76, 0x9D, 0x43,
            0xA7, 0xE1, 0xD0, 0xF5, 0x68, 0xF2, 0x1B, 0x34, 0x70, 0x05, 0xA3, 0x8A, 0xD5, 0x79, 0x86, 0xA8,
            0x30, 0xC6, 0x51, 0x4B, 0x1E, 0xA6, 0x27, 0xF6, 0x35, 0xD2, 0x6E, 0x24, 0x16, 0x82, 0x5F, 0xDA,
            0xE6, 0x75, 0xA2, 0xEF, 0x2C, 0xB2, 0x1C, 0x9F, 0x5D, 0x6F, 0x80, 0x0A, 0x72, 0x44, 0x9B, 0x6C,
            0x90, 0x0B, 0x5B, 0x33, 0x7D, 0x5A, 0x52, 0xF3, 0x61, 0xA1, 0xF7, 0xB0, 0xD6, 0x3F, 0x7C, 0x6D,
            0xED, 0x14, 0xE0, 0xA5, 0x3D, 0x22, 0xB3, 0xF8, 0x89, 0xDE, 0x71, 0x1A, 0xAF, 0xBA, 0xB5, 0x81
        };

        // RFC 5794 공식 키 스케줄 상수 (1/pi 소수부)
        private static readonly byte[] C1 = new byte[16]
        {
            0x51, 0x7C, 0xC1, 0xB7, 0x27, 0x22, 0x0A, 0x94,
            0xFE, 0x13, 0xAB, 0xE8, 0xFA, 0x9A, 0x6E, 0xE0
        };

        private static readonly byte[] C2 = new byte[16]
        {
            0x6D, 0xB1, 0x4A, 0xCC, 0x9E, 0x21, 0xC8, 0x20,
            0xFF, 0x28, 0xB1, 0xD5, 0xEF, 0x5D, 0xE2, 0xB0
        };

        private static readonly byte[] C3 = new byte[16]
        {
            0xDB, 0x92, 0x37, 0x1D, 0x21, 0x26, 0xE9, 0x70,
            0x03, 0x24, 0x97, 0x75, 0x04, 0xE8, 0xC9, 0x0E
        };

        private static readonly byte[] InvS1 = new byte[256];
        private static readonly byte[] InvS2 = new byte[256];

        static KisaAriaEngine()
        {
            for (int i = 0; i < 256; i++)
            {
                InvS1[S1[i]] = (byte)i;
                InvS2[S2[i]] = (byte)i;
            }
        }

        /// <summary>
        /// ARIA 확산 계층 (Diffusion Layer, RFC 5794 Section 2.3)
        /// </summary>
        private static void Diffuse(byte[] x, byte[] o)
        {
            o[0]  = (byte)(x[3] ^ x[4] ^ x[6] ^ x[8] ^ x[9] ^ x[13] ^ x[14]);
            o[1]  = (byte)(x[2] ^ x[5] ^ x[7] ^ x[8] ^ x[9] ^ x[12] ^ x[15]);
            o[2]  = (byte)(x[1] ^ x[4] ^ x[6] ^ x[10] ^ x[11] ^ x[12] ^ x[15]);
            o[3]  = (byte)(x[0] ^ x[5] ^ x[7] ^ x[10] ^ x[11] ^ x[13] ^ x[14]);
            o[4]  = (byte)(x[0] ^ x[2] ^ x[5] ^ x[8] ^ x[11] ^ x[14] ^ x[15]);
            o[5]  = (byte)(x[1] ^ x[3] ^ x[4] ^ x[9] ^ x[10] ^ x[14] ^ x[15]);
            o[6]  = (byte)(x[0] ^ x[2] ^ x[7] ^ x[9] ^ x[10] ^ x[12] ^ x[13]);
            o[7]  = (byte)(x[1] ^ x[3] ^ x[6] ^ x[8] ^ x[11] ^ x[12] ^ x[13]);
            o[8]  = (byte)(x[0] ^ x[1] ^ x[4] ^ x[7] ^ x[10] ^ x[13] ^ x[15]);
            o[9]  = (byte)(x[0] ^ x[1] ^ x[5] ^ x[6] ^ x[11] ^ x[12] ^ x[14]);
            o[10] = (byte)(x[2] ^ x[3] ^ x[5] ^ x[6] ^ x[8] ^ x[13] ^ x[15]);
            o[11] = (byte)(x[2] ^ x[3] ^ x[4] ^ x[7] ^ x[9] ^ x[12] ^ x[14]);
            o[12] = (byte)(x[1] ^ x[2] ^ x[6] ^ x[7] ^ x[9] ^ x[11] ^ x[12]);
            o[13] = (byte)(x[0] ^ x[3] ^ x[6] ^ x[7] ^ x[8] ^ x[10] ^ x[13]);
            o[14] = (byte)(x[0] ^ x[3] ^ x[4] ^ x[5] ^ x[9] ^ x[11] ^ x[14]);
            o[15] = (byte)(x[1] ^ x[2] ^ x[4] ^ x[5] ^ x[8] ^ x[10] ^ x[15]);
        }

        private static void SubstituteOdd(byte[] buf)
        {
            for (int i = 0; i < 16; i += 4)
            {
                buf[i]     = S1[buf[i]];
                buf[i + 1] = S2[buf[i + 1]];
                buf[i + 2] = InvS1[buf[i + 2]];
                buf[i + 3] = InvS2[buf[i + 3]];
            }
        }

        private static void SubstituteEven(byte[] buf)
        {
            for (int i = 0; i < 16; i += 4)
            {
                buf[i]     = InvS1[buf[i]];
                buf[i + 1] = InvS2[buf[i + 1]];
                buf[i + 2] = S1[buf[i + 2]];
                buf[i + 3] = S2[buf[i + 3]];
            }
        }

        private static byte[] XorBlock(byte[] a, byte[] b)
        {
            var r = new byte[16];
            for (int i = 0; i < 16; i++) r[i] = (byte)(a[i] ^ b[i]);
            return r;
        }

        private static byte[] RotateRight(byte[] src, int bits)
        {
            var dst = new byte[16];
            int byteShift = (bits % 128) / 8;
            int bitShift = (bits % 128) % 8;
            for (int i = 0; i < 16; i++)
            {
                int s1 = (i - byteShift + 16) % 16;
                int s2 = (s1 - 1 + 16) % 16;
                dst[i] = bitShift == 0
                    ? src[s1]
                    : (byte)((src[s1] >> bitShift) | (src[s2] << (8 - bitShift)));
            }
            return dst;
        }

        private static byte[] RotateLeft(byte[] src, int bits) => RotateRight(src, 128 - (bits % 128));

        private static byte[] RoundOdd(byte[] x, byte[] rk)
        {
            byte[] t = XorBlock(x, rk);
            SubstituteOdd(t);
            var o = new byte[16];
            Diffuse(t, o);
            return o;
        }

        private static byte[] RoundEven(byte[] x, byte[] rk)
        {
            byte[] t = XorBlock(x, rk);
            SubstituteEven(t);
            var o = new byte[16];
            Diffuse(t, o);
            return o;
        }

        /// <summary>
        /// KISA ARIA-CBC 모드로 암호문을 복호화하고 PKCS#7 패딩을 제거합니다.
        /// </summary>
        public static byte[] DecryptCbc(byte[] ciphertext, byte[] key, byte[] iv)
        {
            if (ciphertext == null || ciphertext.Length == 0 || ciphertext.Length % BlockSizeBytes != 0)
                throw new ArgumentException("ARIA 암호문 길이는 16바이트의 배수여야 합니다.");

            if (key == null || (key.Length != 16 && key.Length != 24 && key.Length != 32))
                throw new ArgumentException("ARIA 키 길이는 128비트(16B), 192비트(24B), 256비트(32B) 중 하나여야 합니다.");

            if (iv == null || iv.Length != BlockSizeBytes)
                throw new ArgumentException("IV는 16바이트여야 합니다.");

            int rounds = key.Length == 16 ? 12 : (key.Length == 24 ? 14 : 16);
            byte[][] roundKeys = GenerateRoundKeys(key, rounds, forDecrypt: true);

            byte[] plaintext = new byte[ciphertext.Length];
            byte[] prevBlock = new byte[BlockSizeBytes];
            Buffer.BlockCopy(iv, 0, prevBlock, 0, BlockSizeBytes);
            byte[] cipherBlock = new byte[BlockSizeBytes];
            byte[] tempBlock = new byte[BlockSizeBytes];

            try
            {
                for (int offset = 0; offset < ciphertext.Length; offset += BlockSizeBytes)
                {
                    Buffer.BlockCopy(ciphertext, offset, cipherBlock, 0, BlockSizeBytes);
                    CryptBlock(cipherBlock, tempBlock, roundKeys, rounds);

                    for (int j = 0; j < BlockSizeBytes; j++)
                    {
                        plaintext[offset + j] = (byte)(tempBlock[j] ^ prevBlock[j]);
                    }

                    Buffer.BlockCopy(cipherBlock, 0, prevBlock, 0, BlockSizeBytes);
                }

                return UnpadPkcs7(plaintext);
            }
            finally
            {
                foreach (var rk in roundKeys) CryptographicOperations.ZeroMemory(rk);
                CryptographicOperations.ZeroMemory(plaintext);
                CryptographicOperations.ZeroMemory(prevBlock);
                CryptographicOperations.ZeroMemory(cipherBlock);
                CryptographicOperations.ZeroMemory(tempBlock);
            }
        }

        private static void CryptBlock(byte[] inBuf, byte[] outBuf, byte[][] rk, int rounds)
        {
            byte[] state = new byte[16];
            Buffer.BlockCopy(inBuf, 0, state, 0, 16);

            for (int r = 0; r < rounds - 1; r++)
            {
                state = (r % 2 == 0) ? RoundOdd(state, rk[r]) : RoundEven(state, rk[r]);
            }

            // 마지막 라운드는 확산(Diffusion) 없이 S2 계층(Even) + 최종 키 XOR
            byte[] last = XorBlock(state, rk[rounds - 1]);
            SubstituteEven(last);
            for (int i = 0; i < 16; i++)
            {
                outBuf[i] = (byte)(last[i] ^ rk[rounds][i]);
            }
        }

        private static byte[][] GenerateRoundKeys(byte[] key, int rounds, bool forDecrypt)
        {
            var kl = new byte[16];
            var kr = new byte[16];
            Buffer.BlockCopy(key, 0, kl, 0, 16);
            if (key.Length > 16)
            {
                Buffer.BlockCopy(key, 16, kr, 0, key.Length - 16);
            }

            byte[] ck1, ck2, ck3;
            if (key.Length == 16)
            {
                ck1 = C1; ck2 = C2; ck3 = C3;
            }
            else if (key.Length == 24)
            {
                ck1 = C2; ck2 = C3; ck3 = C1;
            }
            else
            {
                ck1 = C3; ck2 = C1; ck3 = C2;
            }

            byte[] w0 = kl;
            byte[] w1 = XorBlock(RoundOdd(w0, ck1), kr);
            byte[] w2 = XorBlock(RoundEven(w1, ck2), w0);
            byte[] w3 = XorBlock(RoundOdd(w2, ck3), w1);

            byte[][] fullEk = new byte[17][]
            {
                XorBlock(w0, RotateRight(w1, 19)),
                XorBlock(w1, RotateRight(w2, 19)),
                XorBlock(w2, RotateRight(w3, 19)),
                XorBlock(w3, RotateRight(w0, 19)),
                XorBlock(w0, RotateRight(w1, 31)),
                XorBlock(w1, RotateRight(w2, 31)),
                XorBlock(w2, RotateRight(w3, 31)),
                XorBlock(w3, RotateRight(w0, 31)),
                XorBlock(w0, RotateLeft(w1, 61)),
                XorBlock(w1, RotateLeft(w2, 61)),
                XorBlock(w2, RotateLeft(w3, 61)),
                XorBlock(w3, RotateLeft(w0, 61)),
                XorBlock(w0, RotateLeft(w1, 31)),
                XorBlock(w1, RotateLeft(w2, 31)),
                XorBlock(w2, RotateLeft(w3, 31)),
                XorBlock(w3, RotateLeft(w0, 31)),
                XorBlock(w0, RotateLeft(w1, 19))
            };

            byte[][] ek = new byte[rounds + 1][];
            for (int i = 0; i <= rounds; i++)
            {
                ek[i] = fullEk[i];
            }

            // 민감 키 버퍼 정리
            CryptographicOperations.ZeroMemory(w0);
            CryptographicOperations.ZeroMemory(w1);
            CryptographicOperations.ZeroMemory(w2);
            CryptographicOperations.ZeroMemory(w3);
            CryptographicOperations.ZeroMemory(kr);
            for (int i = rounds + 1; i < fullEk.Length; i++)
            {
                CryptographicOperations.ZeroMemory(fullEk[i]);
            }

            if (!forDecrypt)
            {
                return ek;
            }

            byte[][] dk = new byte[rounds + 1][];
            dk[0] = ek[rounds];
            for (int i = 1; i < rounds; i++)
            {
                var diffused = new byte[16];
                Diffuse(ek[rounds - i], diffused);
                dk[i] = diffused;
                CryptographicOperations.ZeroMemory(ek[rounds - i]);
            }
            dk[rounds] = ek[0];
            return dk;
        }

        private static byte[] UnpadPkcs7(byte[] data)
        {
            if (data == null || data.Length == 0) return Array.Empty<byte>();

            byte padLen = data[data.Length - 1];
            if (padLen <= 0 || padLen > BlockSizeBytes || padLen > data.Length)
                throw new CryptographicException("잘못된 PKCS#7 패딩입니다. 비밀번호가 올바르지 않습니다.");

            for (int i = data.Length - padLen; i < data.Length; i++)
            {
                if (data[i] != padLen)
                    throw new CryptographicException("PKCS#7 패딩 오류. 복호화 키 또는 비밀번호가 불일치합니다.");
            }

            byte[] unpadded = new byte[data.Length - padLen];
            Buffer.BlockCopy(data, 0, unpadded, 0, unpadded.Length);
            return unpadded;
        }
    }
}
