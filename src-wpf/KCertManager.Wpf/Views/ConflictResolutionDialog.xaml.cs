using System;
using System.Windows;
using System.Windows.Media;
using KCert.Core.Diagnostics;

namespace KCertManager.Wpf.Views
{
    public partial class ConflictResolutionDialog : Window
    {
        public ExistingCertConflictDecision Decision { get; private set; } = ExistingCertConflictDecision.Cancel;
        public bool ApplyToRemaining => ChkApplyToRemaining.IsChecked == true;

        public ConflictResolutionDialog(
            string sourceCommonName,
            string sourceIssuerName,
            DateTime? sourceValidTo,
            bool sourceHasPrivateKey,
            bool sourceHasKmPair,
            string sourceDirectory,
            string sourceDerSha256,
            DestinationCertSnapshot? targetSnapshot,
            bool isIdentical,
            int remainingConflictCount = 0)
        {
            InitializeComponent();

            if (isIdentical)
            {
                TxtHeaderTitle.Text = "🔄 표준 위치에 동일한 인증서가 이미 존재합니다";
                TxtHeaderSubtitle.Text = "표준 경로에 SHA-256 지문이 같은 인증서가 이미 보관되어 있습니다. 아래 비교를 확인한 뒤 진행 방식을 선택해 주세요.";
                BannerMatchStatus.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#064E3B")!);
                BannerMatchStatus.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#10B981")!);
                TxtMatchStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A7F3D0")!);
                TxtMatchStatus.Text = "✓ SHA-256 해시가 동일한 인증서입니다. 일반적으로 '기존 인증서 유지 후 비표준본 제거'를 권장하며, 필요 시 기존본을 백업한 뒤 덮어쓸 수도 있습니다.";
            }
            else
            {
                TxtHeaderTitle.Text = "⚠️ 표준 위치에 기존 인증서가 이미 존재합니다";
                TxtHeaderSubtitle.Text = "표준 경로에 내용은 다르지만 같은 이름의 인증서가 이미 있습니다. 기존 인증서와 비표준본을 비교해 처리 방법을 선택해 주세요.";
                TxtMatchStatus.Text = "⚠ 대상 표준 위치의 인증서 파일과 SHA-256 해시가 다릅니다. 만료일·발급기관을 확인한 뒤 유지하거나 백업 후 덮어쓰기를 선택해 주세요.";
            }

            // Existing canonical target metadata
            string targetDir = targetSnapshot?.TargetDirectory ?? "-";
            TxtExistingCn.Text = !string.IsNullOrWhiteSpace(targetSnapshot?.CommonName)
                ? targetSnapshot.CommonName
                : "(기존 인증서)";
            TxtExistingIssuer.Text = $"발급기관: {(string.IsNullOrWhiteSpace(targetSnapshot?.IssuerName) ? "-" : targetSnapshot.IssuerName)}";
            TxtExistingValidTo.Text = $"만료일: {(targetSnapshot?.ValidTo.HasValue == true ? targetSnapshot.ValidTo.Value.ToString("yyyy-MM-dd") : "-")}";
            TxtExistingKeys.Text = $"키 구성: {(targetSnapshot?.HasPrivateKey == true ? "개인키 포함" : "개인키 없음")}{(targetSnapshot?.HasKmPair == true ? " + 암호화키(KM)" : string.Empty)}";
            TxtExistingHash.Text = $"SHA-256: {ShortHash(targetSnapshot?.DerSha256)}";
            TxtExistingPath.Text = targetDir;

            // Incoming source metadata
            TxtSourceCn.Text = string.IsNullOrWhiteSpace(sourceCommonName) ? "(비표준 인증서)" : sourceCommonName;
            TxtSourceIssuer.Text = $"발급기관: {(string.IsNullOrWhiteSpace(sourceIssuerName) ? "-" : sourceIssuerName)}";
            TxtSourceValidTo.Text = $"만료일: {(sourceValidTo.HasValue ? sourceValidTo.Value.ToString("yyyy-MM-dd") : "-")}";
            TxtSourceKeys.Text = $"키 구성: {(sourceHasPrivateKey ? "개인키 포함" : "개인키 없음")}{(sourceHasKmPair ? " + 암호화키(KM)" : string.Empty)}";
            TxtSourceHash.Text = $"SHA-256: {ShortHash(sourceDerSha256)}";
            TxtSourcePath.Text = string.IsNullOrWhiteSpace(sourceDirectory) ? "-" : sourceDirectory;

            if (remainingConflictCount > 1)
            {
                PanelApplyAll.Visibility = Visibility.Visible;
                TxtApplyToRemaining.Text = $"나머지 충돌 항목({remainingConflictCount - 1}건)에도 동일한 선택 적용";
            }
        }

        private static string ShortHash(string? hash)
        {
            if (string.IsNullOrWhiteSpace(hash)) return "-";
            return hash.Length > 20 ? hash.Substring(0, 20) + "..." : hash;
        }

        private void BtnKeepExisting_Click(object sender, RoutedEventArgs e)
        {
            Decision = ExistingCertConflictDecision.KeepExistingAndTrashSource;
            DialogResult = true;
            Close();
        }

        private void BtnBackupOverwrite_Click(object sender, RoutedEventArgs e)
        {
            Decision = ExistingCertConflictDecision.BackupExistingAndOverwrite;
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            Decision = ExistingCertConflictDecision.Cancel;
            DialogResult = false;
            Close();
        }
    }
}
