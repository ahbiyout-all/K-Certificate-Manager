using System;
using System.IO;
using System.Text.Json;
using KCert.Core.Vault;
using Xunit;

namespace KCert.Core.Tests
{
    public class ConflictBackupCatalogTests : IDisposable
    {
        private readonly string _tempRoot;

        public ConflictBackupCatalogTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), $"KCertConflictTests_{Guid.NewGuid():N}");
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
        [InlineData("충돌 덮어쓰기 전 기존 인증서 백업", true)]
        [InlineData("기존 표준 인증서 백업 후 덮어쓰기", true)]
        [InlineData("RepairConflictBackups archive", true)]
        [InlineData("사용자 선택 삭제", false)]
        [InlineData("만료 인증서 안전 정리", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsConflictBackupReason_ClassifiesExpectedReasons(string? reason, bool expected)
        {
            Assert.Equal(expected, ConflictBackupCatalog.IsConflictBackupReason(reason));
        }

        [Fact]
        public void ListAndRestoreBackup_PreservesCurrentDifferentFile_AndRestoresOriginalBytes()
        {
            string backupRoot = Path.Combine(_tempRoot, "RepairConflictBackups");
            string backupDir = Path.Combine(backupRoot, "20261218_120000_abcd1234");
            string targetDir = Path.Combine(_tempRoot, "NPKI", "yessign", "USER", "cn=홍길동,ou=test");
            Directory.CreateDirectory(backupDir);
            Directory.CreateDirectory(targetDir);

            string backupDer = Path.Combine(backupDir, "signCert.der");
            string targetDer = Path.Combine(targetDir, "signCert.der");
            byte[] oldBytes = new byte[] { 1, 2, 3, 4, 5 };
            byte[] newBytes = new byte[] { 9, 8, 7, 6, 5 };
            File.WriteAllBytes(backupDer, oldBytes);
            File.WriteAllBytes(targetDer, newBytes);

            var manifest = new
            {
                TraceId = "tr-test01",
                CreatedAtUtc = DateTime.UtcNow,
                SourceFolder = Path.Combine(_tempRoot, "NonStandard"),
                TargetFolder = targetDir,
                ArchivedFiles = new[]
                {
                    new
                    {
                        OriginalTargetPath = targetDer,
                        BackupFilePath = backupDer
                    }
                }
            };
            File.WriteAllText(
                Path.Combine(backupDir, "conflict_manifest.json"),
                JsonSerializer.Serialize(manifest));

            var backups = ConflictBackupCatalog.ListBackups(backupRoot);
            Assert.Single(backups);
            Assert.Equal("홍길동", backups[0].CertCommonName);
            Assert.Equal("NPKI", backups[0].Category);

            var restoreRes = ConflictBackupCatalog.RestoreBackup(backupDir, backupRoot);
            Assert.True(restoreRes.IsSuccess);
            Assert.True(restoreRes.HadConflictArchive);
            Assert.Equal(oldBytes, File.ReadAllBytes(targetDer));
            Assert.False(Directory.Exists(backupDir));
            Assert.True(Directory.Exists(restoreRes.ArchivedConflictDirectory));

            // The replaced current file must be preserved as a new conflict backup entry
            var remaining = ConflictBackupCatalog.ListBackups(backupRoot);
            Assert.Single(remaining);
            string archivedDer = Path.Combine(restoreRes.ArchivedConflictDirectory, "signCert.der");
            Assert.Equal(newBytes, File.ReadAllBytes(archivedDer));
        }

        [Fact]
        public void DeleteBackup_RemovesFolderCleanly()
        {
            string backupRoot = Path.Combine(_tempRoot, "RepairConflictBackups");
            string backupDir = Path.Combine(backupRoot, "20261218_120001_deadbeef");
            Directory.CreateDirectory(backupDir);
            string f = Path.Combine(backupDir, "signCert.der");
            File.WriteAllBytes(f, new byte[] { 1, 2, 3 });

            bool deleted = ConflictBackupCatalog.DeleteBackup(backupDir, out string err);
            Assert.True(deleted, err);
            Assert.False(Directory.Exists(backupDir));
        }
    }
}
