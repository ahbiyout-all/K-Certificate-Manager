using System;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using KCert.Core.Vault;
using KCert.Crypto.Engine;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;

namespace KCertManager.Wpf.Views
{
    public partial class CertSecurityToolDialog : Window
    {
        private readonly CertificateItem? _cert;
        public bool HasRestoredFiles { get; private set; }

        public CertSecurityToolDialog(CertificateItem? cert, int initialTabIndex = 0)
        {
            InitializeComponent();
            _cert = cert;

            if (_cert != null)
            {
                TxtSelectedCertHeader.Text = $"{_cert.CommonName} · {_cert.IssuerName} ({_cert.CategoryBadgeText})";
                TxtVerifyDerPath.Text = _cert.DerFilePath ?? string.Empty;
                TxtVerifyKeyPath.Text = _cert.KeyFilePath ?? string.Empty;
            }
            else
            {
                TxtSelectedCertHeader.Text = "선택한 인증서 없음 (복원/검증 탭에서 파일로 바로 작업 가능)";
                BtnRunVerify.IsEnabled = false;
                BtnRunExport.IsEnabled = false;
                if (initialTabIndex == 0)
                {
                    initialTabIndex = 2;
                }
            }

            if (initialTabIndex >= 0 && initialTabIndex < MainTabControl.Items.Count)
            {
                MainTabControl.SelectedIndex = initialTabIndex;
            }
        }

        private void PwdVerify_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && BtnRunVerify.IsEnabled)
            {
                BtnRunVerify_Click(sender, e);
            }
        }

        private async void BtnRunVerify_Click(object sender, RoutedEventArgs e)
        {
            if (_cert == null) return;

            string derPath = _cert.DerFilePath ?? string.Empty;
            string keyPath = _cert.KeyFilePath ?? string.Empty;
            string password = PwdVerify.Password;

            if (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath))
            {
                ShowVerifyResult(false, "개인키 파일 없음", "선택한 인증서 폴더에서 signPri.key 파일을 찾을 수 없습니다.");
                return;
            }

            BtnRunVerify.IsEnabled = false;
            try
            {
                var (isOk, title, detail) = await Task.Run(() =>
                {
                    using var dec = KCertPrivateKeyDecryptor.DecryptKeyFile(keyPath, password);
                    if (!dec.IsSuccess || dec.RsaInstance == null)
                    {
                        return (false, "비밀번호 불일치 또는 복호화 실패", dec.Message);
                    }

                    bool pairMatched = false;
                    string pairMessage;
                    if (!string.IsNullOrWhiteSpace(derPath) && File.Exists(derPath))
                    {
                        using var x509 = new X509Certificate2(File.ReadAllBytes(derPath));
                        pairMatched = CertBundleSecurityEngine.VerifyRsaKeyPairMatches(x509, dec.RsaInstance);
                        pairMessage = pairMatched
                            ? "일치함 (signCert.der ↔ signPri.key 정상 키 쌍)"
                            : "불일치! 서로 다른 인증서 파일이 섞여 있습니다.";
                    }
                    else
                    {
                        pairMessage = "signCert.der 파일이 없어 공개키 비교는 건너뛰었습니다.";
                        pairMatched = true;
                    }

                    string summary =
                        $"• 암호 알고리즘: {(string.IsNullOrWhiteSpace(dec.AlgorithmName) ? "확인됨" : dec.AlgorithmName)}\n" +
                        $"• KDF / 반복: {(string.IsNullOrWhiteSpace(dec.KdfName) ? "표준" : dec.KdfName)}" +
                        (dec.IterationCount > 0 ? $" ({dec.IterationCount:N0}회)" : string.Empty) + "\n" +
                        $"• 키 길이: {dec.KeySizeBits} bit\n" +
                        $"• 공개키-개인키 정합성: {pairMessage}";

                    return (pairMatched, pairMatched ? "비밀번호 확인 완료 — 정상 사용 가능" : "주의: 키 쌍 불일치 감지", summary);
                });

                ShowVerifyResult(isOk, title, detail);
            }
            catch (Exception ex)
            {
                ShowVerifyResult(false, "검증 중 오류 발생", ex.Message);
            }
            finally
            {
                BtnRunVerify.IsEnabled = true;
            }
        }

        private void ShowVerifyResult(bool isSuccess, string title, string detail)
        {
            VerifyResultBorder.Visibility = Visibility.Visible;
            VerifyResultBorder.SetResourceReference(
                System.Windows.Controls.Border.BackgroundProperty,
                isSuccess ? "SuccessSurfaceBrush" : "WarningSurfaceBrush");
            VerifyResultBorder.SetResourceReference(
                System.Windows.Controls.Border.BorderBrushProperty,
                isSuccess ? "SuccessBorderBrush" : "WarningBorderBrush");

            TxtVerifyResultTitle.Text = (isSuccess ? "✅ " : "⚠️ ") + title;
            TxtVerifyResultTitle.SetResourceReference(
                System.Windows.Controls.TextBlock.ForegroundProperty,
                isSuccess ? "SuccessTextBrush" : "WarningTextBrush");
            TxtVerifyResultDetail.Text = detail;
        }

        private void ExportFormat_Changed(object sender, RoutedEventArgs e)
        {
            if (TxtExportCertPwdLabel == null || PfxCertPasswordPanel == null) return;
            bool isPfx = RbExportPfx.IsChecked == true;
            TxtExportCertPwdLabel.Text = isPfx ? "출력 PFX 파일 비밀번호:" : "암호화 금고 비밀번호 (최소 4자):";
            PfxCertPasswordPanel.Visibility = isPfx ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ChkSamePfxPassword_Changed(object sender, RoutedEventArgs e)
        {
            if (SeparatePfxPwdBox == null) return;
            SeparatePfxPwdBox.Visibility = ChkSamePfxPassword.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void BtnRunExport_Click(object sender, RoutedEventArgs e)
        {
            if (_cert == null) return;

            bool isPfx = RbExportPfx.IsChecked == true;
            string primaryPwd = PwdExportPrimary.Password;
            string confirmPwd = PwdExportConfirm.Password;

            if (string.IsNullOrEmpty(primaryPwd) || (!isPfx && primaryPwd.Length < 4))
            {
                ShowExportResult(false, isPfx ? "PFX 비밀번호를 입력해 주세요." : "암호화 금고 비밀번호는 최소 4자 이상 입력해 주세요.");
                return;
            }
            if (!string.Equals(primaryPwd, confirmPwd, StringComparison.Ordinal))
            {
                ShowExportResult(false, "비밀번호와 비밀번호 확인이 일치하지 않습니다.");
                return;
            }

            string existingCertPwd;
            if (isPfx && ChkSamePfxPassword.IsChecked != true)
            {
                existingCertPwd = PwdExistingCertKey.Password;
                if (string.IsNullOrEmpty(existingCertPwd))
                {
                    ShowExportResult(false, "기존 인증서(signPri.key) 비밀번호를 입력해 주세요.");
                    return;
                }
            }
            else
            {
                existingCertPwd = primaryPwd;
            }

            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(_cert.CommonName) ? "certificate" : _cert.CommonName);
            var saveDialog = new SaveFileDialog
            {
                Title = isPfx ? "PFX 파일로 내보내기" : "암호화 금고(.kcertpack) 저장",
                Filter = isPfx ? "PKCS#12 인증서 (*.pfx)|*.pfx" : "K-인증서 암호화 금고 (*.kcertpack)|*.kcertpack",
                FileName = isPfx ? $"{safeName}.pfx" : $"{safeName}.kcertpack",
                OverwritePrompt = true
            };
            if (saveDialog.ShowDialog(this) != true) return;

            string outPath = saveDialog.FileName;
            string dirPath = _cert.DirectoryPath ?? string.Empty;
            string derPath = _cert.DerFilePath ?? string.Empty;
            string keyPath = _cert.KeyFilePath ?? string.Empty;

            BtnRunExport.IsEnabled = false;
            try
            {
                if (isPfx)
                {
                    var res = await Task.Run(() =>
                        CertBundleSecurityEngine.ExportToPfx(derPath, keyPath, outPath, primaryPwd, existingCertPwd, allowPublicKeyOnly: false));
                    ShowExportResult(res.IsSuccess, res.IsSuccess ? $"{res.Message}\n저장 위치: {res.OutputPath}" : res.Message);
                }
                else
                {
                    var res = await Task.Run(() =>
                        CertVaultPacker.Pack(dirPath, primaryPwd, outPath));
                    ShowExportResult(
                        res.IsSuccess,
                        res.IsSuccess
                            ? $"암호화 금고 저장 완료 ({res.PackedFileCount}개 파일, {res.VaultSizeBytes:N0} bytes)\n저장 위치: {res.OutputVaultPath}\nSHA-256: {res.Sha256Checksum}"
                            : res.Message);
                }
            }
            catch (Exception ex)
            {
                ShowExportResult(false, $"내보내기 중 오류 발생: {ex.Message}");
            }
            finally
            {
                BtnRunExport.IsEnabled = true;
            }
        }

        private void ShowExportResult(bool isSuccess, string message)
        {
            ExportResultBorder.Visibility = Visibility.Visible;
            ExportResultBorder.SetResourceReference(
                System.Windows.Controls.Border.BackgroundProperty,
                isSuccess ? "SuccessSurfaceBrush" : "WarningSurfaceBrush");
            ExportResultBorder.SetResourceReference(
                System.Windows.Controls.Border.BorderBrushProperty,
                isSuccess ? "SuccessBorderBrush" : "WarningBorderBrush");
            TxtExportResult.Text = (isSuccess ? "✅ " : "⚠️ ") + message;
        }

        private void BtnBrowseRestoreFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "복원·검증할 .kcertpack 또는 .pfx 파일 선택",
                Filter = "암호화 금고 및 PFX (*.kcertpack;*.pfx;*.p12)|*.kcertpack;*.pfx;*.p12|모든 파일 (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                TxtRestoreFilePath.Text = dlg.FileName;
            }
        }

        private async void BtnVerifyVaultOnly_Click(object sender, RoutedEventArgs e)
        {
            string path = TxtRestoreFilePath.Text.Trim();
            string pwd = PwdRestore.Password;

            if (!File.Exists(path))
            {
                ShowRestoreResult(false, "파일을 찾을 수 없습니다.");
                return;
            }
            if (!path.EndsWith(".kcertpack", StringComparison.OrdinalIgnoreCase))
            {
                ShowRestoreResult(false, "무결성 검증만 하기는 .kcertpack 파일에서 지원합니다.");
                return;
            }

            BtnVerifyVaultOnly.IsEnabled = false;
            try
            {
                var verify = await Task.Run(() => CertVaultPacker.VerifyVaultFile(path, pwd));
                if (verify.IsValid)
                {
                    string meta = verify.Metadata != null
                        ? $"\n소유자: {verify.Metadata.CommonName}\n유형: {verify.Metadata.SystemType}"
                        : string.Empty;
                    ShowRestoreResult(true, $"무결성 검증 성공 ({verify.FileSizeBytes:N0} bytes){meta}\nSHA-256: {verify.Sha256Hash}");
                }
                else
                {
                    ShowRestoreResult(false, verify.Message);
                }
            }
            finally
            {
                BtnVerifyVaultOnly.IsEnabled = true;
            }
        }

        private async void BtnRunRestore_Click(object sender, RoutedEventArgs e)
        {
            string path = TxtRestoreFilePath.Text.Trim();
            string pwd = PwdRestore.Password;

            if (!File.Exists(path))
            {
                ShowRestoreResult(false, "복원할 파일을 먼저 선택해 주세요.");
                return;
            }

            var folderDlg = new OpenFolderDialog
            {
                Title = "복원·추출할 대상 폴더 선택"
            };
            if (folderDlg.ShowDialog(this) != true) return;
            string outDir = folderDlg.FolderName;

            BtnRunRestore.IsEnabled = false;
            try
            {
                if (path.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".p12", StringComparison.OrdinalIgnoreCase))
                {
                    var res = await Task.Run(() => CertBundleSecurityEngine.ExtractDerFromPfx(path, pwd, outDir));
                    if (res.IsSuccess)
                    {
                        HasRestoredFiles = true;
                        ShowRestoreResult(true, $"{res.Message}\n출력 파일: {res.OutputPath}\n※ 공개키 인증서(signCert.der)만 추출됩니다.");
                    }
                    else
                    {
                        ShowRestoreResult(false, res.Message);
                    }
                }
                else
                {
                    var res = await Task.Run(() => CertVaultPacker.Unpack(path, pwd, outDir));
                    if (res.IsSuccess)
                    {
                        HasRestoredFiles = true;
                        ShowRestoreResult(true, $"금고 복원 완료 ({res.RestoredFileCount}개 파일)\n복원 위치: {res.TargetDirectory}");
                    }
                    else
                    {
                        ShowRestoreResult(false, res.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                ShowRestoreResult(false, $"복원 중 오류 발생: {ex.Message}");
            }
            finally
            {
                BtnRunRestore.IsEnabled = true;
            }
        }

        private void ShowRestoreResult(bool isSuccess, string message)
        {
            RestoreResultBorder.Visibility = Visibility.Visible;
            RestoreResultBorder.SetResourceReference(
                System.Windows.Controls.Border.BackgroundProperty,
                isSuccess ? "SuccessSurfaceBrush" : "WarningSurfaceBrush");
            RestoreResultBorder.SetResourceReference(
                System.Windows.Controls.Border.BorderBrushProperty,
                isSuccess ? "SuccessBorderBrush" : "WarningBorderBrush");
            TxtRestoreResult.Text = (isSuccess ? "✅ " : "⚠️ ") + message;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }
            return name.Trim();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = HasRestoredFiles;
            Close();
        }
    }
}
