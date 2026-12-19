using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace KCert.Core.Common
{
    /// <summary>
    /// 앱 셀프 업데이트 시 신뢰된 HTTPS 배포 경로, SHA-256 무결성 해시,
    /// 버전 비교, ZIP 경로 순회(Zip Slip) 차단 및 PowerShell 인자 이스케이프를 검증하는 순수 유틸리티
    /// </summary>
    public static class SelfUpdateValidator
    {
        private static readonly string[] TrustedHosts =
        {
            "github.com",
            "api.github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com"
        };

        private static readonly Regex Sha256HexRegex = new(@"(?<![0-9a-fA-F])([0-9a-fA-F]{64})(?![0-9a-fA-F])", RegexOptions.Compiled);

        public static bool IsTrustedUpdateUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

            string host = uri.Host;
            foreach (var trusted in TrustedHosts)
            {
                if (string.Equals(host, trusted, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static string? ParseSha256Value(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string trimmed = raw.Trim();
            if (trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(7).Trim();
            }

            var match = Sha256HexRegex.Match(trimmed);
            return match.Success ? match.Groups[1].Value.ToUpperInvariant() : null;
        }

        public static string ComputeFileSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToUpperInvariant();
        }

        public static bool VerifyFileSha256(string filePath, string? expectedSha256, out string actualSha256)
        {
            actualSha256 = ComputeFileSha256(filePath);
            string? normalizedExpected = ParseSha256Value(expectedSha256);
            if (string.IsNullOrEmpty(normalizedExpected)) return false;
            return string.Equals(actualSha256, normalizedExpected, StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeVersion(string? version)
        {
            if (string.IsNullOrWhiteSpace(version)) return string.Empty;
            var clean = version.Trim().TrimStart('v', 'V').Trim();
            var match = Regex.Match(clean, @"\d+(\.\d+)*");
            return match.Success ? match.Value : clean;
        }

        public static bool IsVersionNewer(string? latest, string? current)
        {
            string v1 = NormalizeVersion(latest);
            string v2 = NormalizeVersion(current);
            if (string.IsNullOrWhiteSpace(v1)) return false;
            if (string.IsNullOrWhiteSpace(v2)) return true;

            var parts1 = v1.Split('.');
            var parts2 = v2.Split('.');
            int maxLen = Math.Max(parts1.Length, Math.Max(parts2.Length, 3));

            for (int i = 0; i < maxLen; i++)
            {
                int p1 = i < parts1.Length && int.TryParse(parts1[i], out var n1) ? n1 : 0;
                int p2 = i < parts2.Length && int.TryParse(parts2[i], out var n2) ? n2 : 0;
                if (p1 > p2) return true;
                if (p1 < p2) return false;
            }
            return false;
        }

        public static string EscapePowerShellSingleQuoted(string value)
        {
            return (value ?? string.Empty).Replace("'", "''");
        }

        public static void ExtractZipSafely(string zipFilePath, string destinationDirectory)
        {
            string destFull = Path.GetFullPath(destinationDirectory);
            if (!destFull.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                destFull += Path.DirectorySeparatorChar;
            }
            Directory.CreateDirectory(destFull);

            using var archive = ZipFile.OpenRead(zipFilePath);
            foreach (var entry in archive.Entries)
            {
                string combined = Path.GetFullPath(Path.Combine(destFull, entry.FullName));
                if (!combined.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"압축 파일 내 허용되지 않은 경로가 포함되어 있습니다: {entry.FullName}");
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(combined);
                    continue;
                }

                string? parent = Path.GetDirectoryName(combined);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                entry.ExtractToFile(combined, overwrite: true);
            }
        }
    }
}
