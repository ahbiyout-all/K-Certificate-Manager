using System;
using System.IO;
using System.IO.Compression;
using KCert.Core.Common;
using Xunit;

namespace KCert.Core.Tests
{
    public class SelfUpdateValidatorTests : IDisposable
    {
        private readonly string _tempRoot;

        public SelfUpdateValidatorTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), $"KCertUpdateTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempRoot);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempRoot))
                {
                    Directory.Delete(_tempRoot, true);
                }
            }
            catch { }
        }

        [Theory]
        [InlineData("https://github.com/AhBiYout-all/K-Certificate-Manager/releases/download/v2.7.0/kcert-manager-v2.7.0-setup.exe", true)]
        [InlineData("https://objects.githubusercontent.com/github-production-release-asset/123/setup.exe", true)]
        [InlineData("https://release-assets.githubusercontent.com/abc/setup.exe", true)]
        [InlineData("http://github.com/AhBiYout-all/K-Certificate-Manager/releases/download/v2.7.0/setup.exe", false)]
        [InlineData("https://evil.example.com/setup.exe", false)]
        [InlineData("https://github.com@evil.example.com/setup.exe", false)]
        [InlineData("", false)]
        public void IsTrustedUpdateUrl_AllowsOnlyHttpsGitHubHosts(string url, bool expected)
        {
            Assert.Equal(expected, SelfUpdateValidator.IsTrustedUpdateUrl(url));
        }

        [Theory]
        [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
        [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  kcert-manager-v2.7.0-setup.exe", "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
        [InlineData("not-a-hash", null)]
        [InlineData("", null)]
        public void ParseSha256Value_ParsesDigestAndSidecarFormats(string raw, string? expected)
        {
            Assert.Equal(expected, SelfUpdateValidator.ParseSha256Value(raw));
        }

        [Fact]
        public void VerifyFileSha256_DetectsMatchAndMismatch()
        {
            string filePath = Path.Combine(_tempRoot, "payload.bin");
            File.WriteAllBytes(filePath, new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 });

            string actual = SelfUpdateValidator.ComputeFileSha256(filePath);
            Assert.True(SelfUpdateValidator.VerifyFileSha256(filePath, $"sha256:{actual}", out var verifiedHash));
            Assert.Equal(actual, verifiedHash);

            string wrongHash = new string('0', 64);
            Assert.False(SelfUpdateValidator.VerifyFileSha256(filePath, wrongHash, out _));
        }

        [Theory]
        [InlineData("v2.7.0", "2.6.0", true)]
        [InlineData("2.6.1", "2.6.0", true)]
        [InlineData("v2.6.0", "2.6.0", false)]
        [InlineData("2.5.9", "2.6.0", false)]
        public void IsVersionNewer_ComparesSemVerCleanly(string latest, string current, bool expected)
        {
            Assert.Equal(expected, SelfUpdateValidator.IsVersionNewer(latest, current));
        }

        [Fact]
        public void ExtractZipSafely_BlocksZipSlipTraversal()
        {
            string zipPath = Path.Combine(_tempRoot, "evil.zip");
            string extractDir = Path.Combine(_tempRoot, "extracted");

            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("../../escape.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("bad");
            }

            Assert.Throws<InvalidDataException>(() => SelfUpdateValidator.ExtractZipSafely(zipPath, extractDir));
        }
    }
}
