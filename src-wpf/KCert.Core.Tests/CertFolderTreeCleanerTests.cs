using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using KCert.Core.Diagnostics;
using KCert.Core.Parser;
using Xunit;

namespace KCert.Core.Tests
{
    public sealed class CertFolderTreeCleanerTests : IDisposable
    {
        private readonly string _sandboxRoot;

        public CertFolderTreeCleanerTests()
        {
            _sandboxRoot = Path.Combine(
                Path.GetTempPath(),
                "KCertTreeCleanTests_" + Guid.NewGuid().ToString("N"));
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

        private string CreateDir(params string[] parts)
        {
            string full = Path.Combine(new[] { _sandboxRoot }.Concat(parts).ToArray());
            Directory.CreateDirectory(full);
            return full;
        }

        private static byte[] GenerateSelfSignedDer(string commonName)
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest(
                new X500DistinguishedName($"CN={commonName}, OU=personal4IB, O=yessign, C=KR"),
                rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(365));
            return cert.RawData;
        }

        [Fact]
        public void IsProtectedPath_And_IsSafeTempArtifact_EnforceStrictBoundaries()
        {
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\"));
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\NPKI"));
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\GPKI"));
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\EPKI"));
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\Users\Admin\AppData\LocalLow\NPKI"));
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\GPKI\Certificate\CA"));
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\NPKI\yessign\ROOT"));
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(@"C:\NPKI\RepairConflictBackups"));

            string scanRoot = CreateDir("NPKI");
            Assert.True(CertFolderTreeCleaner.IsProtectedPath(scanRoot, new[] { scanRoot }));
            Assert.False(CertFolderTreeCleaner.IsProtectedPath(Path.Combine(scanRoot, "NPKI", "yessign"), new[] { scanRoot }));

            Assert.True(CertFolderTreeCleaner.IsSafeTempArtifact("signCert.der.kcert_repair.tmp"));
            Assert.True(CertFolderTreeCleaner.IsSafeTempArtifact("staging.tmp"));
            Assert.False(CertFolderTreeCleaner.IsSafeTempArtifact("signCert.der"));
            Assert.False(CertFolderTreeCleaner.IsSafeTempArtifact("signPri.key"));
            Assert.False(CertFolderTreeCleaner.IsSafeTempArtifact("backup.pfx"));
            Assert.False(CertFolderTreeCleaner.IsSafeTempArtifact("notes.txt"));
        }

        [Fact]
        public void ScanAndExecuteCleanup_RemovesEmptyAndNestedShellsAndTempFilesBottomUp_PreservingRootsCaAndUserFiles()
        {
            string root = CreateDir("NPKI");

            // 1. Nested duplicate shell containing only a .kcert_repair.tmp artifact -> safe to clean bottom-up
            string nestedLeaf = CreateDir("NPKI", "NPKI", "yessign", "USER", "cn=이동완료");
            string nestedTmp = Path.Combine(nestedLeaf, "signCert.der.kcert_repair.tmp");
            File.WriteAllText(nestedTmp, "temp-stage");

            // 2. Empty plain folder
            string emptyDir = CreateDir("NPKI", "EmptyFolder");

            // 3. Protected CA / CRL / ROOT / RepairConflictBackups folders (even if empty)
            string caDir = CreateDir("NPKI", "yessign", "CA");
            string crlDir = CreateDir("NPKI", "yessign", "CRL");
            string rootCertDir = CreateDir("NPKI", "yessign", "ROOT");
            string backupDir = CreateDir("NPKI", "RepairConflictBackups");

            // 4. Folder with real certificate file -> must stay untouched
            string validCertDir = CreateDir("NPKI", "yessign", "USER", "cn=정상유지");
            string validDer = Path.Combine(validCertDir, "signCert.der");
            File.WriteAllBytes(validDer, new byte[] { 0x30, 0x03, 0x01, 0x01, 0xFF });

            // 5. Folder with unrelated user file -> must stay untouched
            string userNotesDir = CreateDir("NPKI", "MyNotes");
            string notesFile = Path.Combine(userNotesDir, "notes.txt");
            File.WriteAllText(notesFile, "do not delete");

            var scan = CertFolderTreeCleaner.ScanFolderTree(new[] { root });
            Assert.Equal(1, scan.TempFileCount);
            Assert.True(scan.NestedShellCount >= 1);
            Assert.True(scan.EmptyFolderCount >= 1);

            var result = CertFolderTreeCleaner.ExecuteCleanup(scan);
            Assert.True(result.IsSuccess);
            Assert.Equal(1, result.DeletedTempFileCount);
            Assert.True(result.DeletedNestedShellCount >= 1);
            Assert.True(result.DeletedEmptyFolderCount >= 1);

            // Deleted items are gone
            Assert.False(File.Exists(nestedTmp));
            Assert.False(Directory.Exists(nestedLeaf));
            Assert.False(Directory.Exists(Path.Combine(root, "NPKI")));
            Assert.False(Directory.Exists(emptyDir));

            // Protected & non-empty folders are intact
            Assert.True(Directory.Exists(root));
            Assert.True(Directory.Exists(caDir));
            Assert.True(Directory.Exists(crlDir));
            Assert.True(Directory.Exists(rootCertDir));
            Assert.True(Directory.Exists(backupDir));
            Assert.True(File.Exists(validDer));
            Assert.True(File.Exists(notesFile));
        }

        [Fact]
        public void ExecuteCleanup_SkipsParentDirectoryWhenChildTempFileWasUnselected()
        {
            string root = CreateDir("GPKI");
            string shellDir = CreateDir("GPKI", "BACKUP", "cn=임시보존");
            string unselectedTmp = Path.Combine(shellDir, "leftover.tmp");
            File.WriteAllText(unselectedTmp, "keep");

            var scan = CertFolderTreeCleaner.ScanFolderTree(new[] { root });
            var selectedOnlyDirs = scan.Candidates
                .Where(c => c.Kind != FolderCleanupItemKind.TempFile)
                .Select(c => c.FullPath)
                .ToList();

            var result = CertFolderTreeCleaner.ExecuteCleanup(scan, selectedOnlyDirs);
            Assert.True(result.IsSuccess);
            Assert.Equal(0, result.DeletedTempFileCount);
            Assert.True(result.SkippedCount >= 1);
            Assert.True(File.Exists(unselectedTmp));
            Assert.True(Directory.Exists(shellDir));
        }

        [Fact]
        public void InspectDestinationConflicts_PopulatesTargetSnapshot_And_ForceOverwriteIdentical_ArchivesExistingFile()
        {
            string srcDir = CreateDir("Backup", "NPKI", "yessign", "USER", "cn=충돌테스트");
            string destRoot = CreateDir("StdDest");
            string stdDir = Path.Combine(destRoot, "NPKI", "yessign", "USER", "cn=충돌테스트");
            Directory.CreateDirectory(stdDir);

            byte[] derBytes = GenerateSelfSignedDer("충돌테스트");
            byte[] keyBytes = new byte[] { 0x30, 0x05, 0x02, 0x01, 0x01, 0x02, 0x01, 0x02 };

            File.WriteAllBytes(Path.Combine(srcDir, "signCert.der"), derBytes);
            File.WriteAllBytes(Path.Combine(srcDir, "signPri.key"), keyBytes);
            File.WriteAllBytes(Path.Combine(stdDir, "signCert.der"), derBytes);
            File.WriteAllBytes(Path.Combine(stdDir, "signPri.key"), keyBytes);

            var conflict = CertIntegrityDoctor.InspectDestinationConflicts(
                srcDir,
                stdDir,
                Path.Combine(srcDir, "signCert.der"));

            Assert.False(conflict.HasConflict);
            Assert.True(conflict.HasIdenticalFiles);
            Assert.Equal(2, conflict.IdenticalFileCount);
            Assert.NotNull(conflict.TargetSnapshot);
            Assert.True(conflict.TargetSnapshot!.HasPrivateKey);
            Assert.Equal(stdDir, conflict.TargetSnapshot.TargetDirectory);
            Assert.False(string.IsNullOrWhiteSpace(conflict.TargetSnapshot.DerSha256));

            // Default RepairToStandardHierarchy skips identical files
            var skipRes = CertIntegrityDoctor.RepairToStandardHierarchy(
                srcDir,
                destRoot,
                Path.Combine(srcDir, "signCert.der"),
                new RepairOptions { AllowMissingPrivateKey = true, ForceOverwriteIdentical = false });
            Assert.True(skipRes.IsSuccess);
            Assert.Equal(2, skipRes.IdenticalSkippedCount);
            Assert.Equal(0, skipRes.ArchivedConflictCount);

            // ForceOverwriteIdentical backs up existing files to RepairConflictBackups and replaces cleanly
            string backupRoot = CreateDir("ConflictBackups");
            var overwriteRes = CertIntegrityDoctor.RepairToStandardHierarchy(
                srcDir,
                destRoot,
                Path.Combine(srcDir, "signCert.der"),
                new RepairOptions
                {
                    AllowMissingPrivateKey = true,
                    ForceOverwriteIdentical = true,
                    ConflictBackupRoot = backupRoot
                });

            Assert.True(overwriteRes.IsSuccess);
            Assert.True(overwriteRes.Sha256Verified);
            Assert.Equal(2, overwriteRes.ArchivedConflictCount);
            Assert.Equal(2, overwriteRes.RepairedFileCount);
            Assert.False(string.IsNullOrWhiteSpace(overwriteRes.ConflictBackupDirectory));
            Assert.True(Directory.Exists(overwriteRes.ConflictBackupDirectory));
        }
    }
}
