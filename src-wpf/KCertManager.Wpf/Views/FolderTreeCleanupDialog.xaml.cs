using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using KCert.Core.Diagnostics;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;
using Microsoft.Win32;

namespace KCertManager.Wpf.Views
{
    public class FolderCleanupCandidateVm : INotifyPropertyChanged
    {
        private bool _isChecked = true;
        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    OnPropertyChanged();
                }
            }
        }

        public FolderCleanupCandidate Candidate { get; set; } = null!;

        public string KindLabel => Candidate.Kind switch
        {
            FolderCleanupItemKind.TempFile => "[임시 파일]",
            FolderCleanupItemKind.NestedShellFolder => "[중첩 껍데기]",
            _ => "[빈 폴더]"
        };

        public System.Windows.Media.Brush KindBrush
        {
            get
            {
                string key = Candidate.Kind switch
                {
                    FolderCleanupItemKind.TempFile => "InfoTextBrush",
                    FolderCleanupItemKind.NestedShellFolder => "WarningTextBrush",
                    _ => "SuccessTextBrush"
                };
                if (Application.Current?.TryFindResource(key) is System.Windows.Media.Brush brush)
                    return brush;
                return System.Windows.Media.Brushes.SteelBlue;
            }
        }

        public string SizeDisplay => Candidate.Kind == FolderCleanupItemKind.TempFile
            ? $"{Math.Max(1, Candidate.SizeBytes / 1024)} KB"
            : "빈 폴더";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? prop = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public partial class FolderTreeCleanupDialog : Window
    {
        private readonly List<string> _customRoots = new();
        private readonly Func<Task>? _refreshCallback;
        private readonly ObservableCollection<FolderCleanupCandidateVm> _items = new();
        private FolderTreeScanResult? _lastScanResult;

        public bool HasMadeChanges { get; private set; }

        public FolderTreeCleanupDialog(IEnumerable<string>? customPaths = null, Func<Task>? refreshCallback = null)
        {
            InitializeComponent();
            _refreshCallback = refreshCallback;

            if (customPaths != null)
            {
                foreach (var path in customPaths)
                {
                    if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                    {
                        _customRoots.Add(path);
                    }
                }
            }

            ListCandidates.ItemsSource = _items;
            RunScan();
        }

        private void RunScan()
        {
            try
            {
                var roots = CertFolderTreeCleaner.GetDefaultCleanupRoots(_customRoots);
                _lastScanResult = CertFolderTreeCleaner.ScanFolderTree(roots);

                _items.Clear();
                foreach (var c in _lastScanResult.Candidates)
                {
                    _items.Add(new FolderCleanupCandidateVm
                    {
                        IsChecked = true,
                        Candidate = c
                    });
                }

                TxtScanStats.Text =
                    $"빈 폴더 {_lastScanResult.EmptyFolderCount}개 · 중첩 껍데기 {_lastScanResult.NestedShellCount}개 · 임시 파일 {_lastScanResult.TempFileCount}개 (보호 폴더 {_lastScanResult.ProtectedFolderCount}개)";
                TxtRootInfo.Text = _lastScanResult.ScannedRoots.Count > 0
                    ? $"검사 루트 ({_lastScanResult.ScannedRoots.Count}개): {string.Join(", ", _lastScanResult.ScannedRoots)}"
                    : "검사 가능한 인증서 루트 폴더가 없습니다.";

                bool hasCandidates = _items.Count > 0;
                EmptyStatePanel.Visibility = hasCandidates ? Visibility.Collapsed : Visibility.Visible;
                ScrollCandidates.Visibility = hasCandidates ? Visibility.Visible : Visibility.Collapsed;
                BtnExecuteCleanup.IsEnabled = hasCandidates;

                if (!hasCandidates && _lastScanResult.ScannedRoots.Count == 0)
                {
                    TxtEmptyDetail.Text = "표준 인증서 루트 폴더가 아직 생성되지 않았습니다. [검사 폴더 추가]로 직접 폴더를 지정할 수 있습니다.";
                }
                else
                {
                    TxtEmptyDetail.Text = "정리할 빈 폴더, 중첩 껍데기 폴더 또는 임시 파일이 발견되지 않았습니다.";
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "인증서 폴더 트리 구조 검사", this);
            }
        }

        private void BtnAddCustomFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new OpenFolderDialog
                {
                    Title = "인증서 폴더 트리 정리 대상 폴더 선택",
                    Multiselect = false
                };
                if (picker.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(picker.FolderName))
                {
                    string selected = Path.GetFullPath(picker.FolderName).TrimEnd('\\', '/');
                    string? driveRoot = Path.GetPathRoot(selected)?.TrimEnd('\\', '/');
                    if (!string.IsNullOrWhiteSpace(driveRoot) && string.Equals(selected, driveRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        MessageBox.Show(
                            this,
                            "보안을 위해 드라이브 루트(C:\\ 등) 전체는 검사 대상으로 추가할 수 없습니다.\nNPKI, GPKI 또는 백업 하위 폴더를 선택해 주세요.",
                            "폴더 선택 안내",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }

                    if (!_customRoots.Contains(selected, StringComparer.OrdinalIgnoreCase))
                    {
                        _customRoots.Add(selected);
                    }
                    RunScan();
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "검사 폴더 추가", this);
            }
        }

        private void BtnRescan_Click(object sender, RoutedEventArgs e)
        {
            BannerFeedback.Visibility = Visibility.Collapsed;
            RunScan();
        }

        private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items) item.IsChecked = true;
        }

        private void BtnDeselectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items) item.IsChecked = false;
        }

        private async void BtnExecuteCleanup_Click(object sender, RoutedEventArgs e)
        {
            if (_lastScanResult == null) return;

            var selected = _items.Where(i => i.IsChecked).Select(i => i.Candidate.FullPath).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "정리할 항목을 1개 이상 선택해 주세요.", "안내", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(
                this,
                $"선택한 {selected.Count}건의 빈 폴더·중첩 껍데기·임시 파일을 정리하시겠습니까?\n\n(유효 인증서와 일반 파일이 들어 있는 폴더는 절대 삭제되지 않습니다.)",
                "인증서 폴더 트리 정리 확인",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                var result = CertFolderTreeCleaner.ExecuteCleanup(_lastScanResult, selected);
                int totalDeleted = result.DeletedEmptyFolderCount + result.DeletedNestedShellCount + result.DeletedTempFileCount;
                if (totalDeleted > 0)
                {
                    HasMadeChanges = true;
                }

                ActivityLogService.Instance.Log(
                    LogCategory.DELETE,
                    result.ErrorCount > 0 ? LogLevel.WARN : LogLevel.SUCCESS,
                    "인증서 폴더 트리 구조 정리",
                    $"[Trace={result.TraceId}] {result.Summary}",
                    string.Join(", ", _lastScanResult.ScannedRoots.Take(3)),
                    "Cleanup",
                    totalDeleted);

                if (totalDeleted > 0 && _refreshCallback != null)
                {
                    await _refreshCallback();
                }

                RunScan();
                TxtFeedback.Text = result.ErrorCount > 0 ? $"⚠ {result.Summary}" : $"✓ {result.Summary}";
                BannerFeedback.Visibility = Visibility.Visible;

                if (result.Errors.Count > 0)
                {
                    MessageBox.Show(
                        this,
                        "일부 항목 정리 중 권한/잠금 오류가 발생했습니다:\n\n" + string.Join("\n", result.Errors.Take(8)),
                        "폴더 정리 결과 안내",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "인증서 폴더 트리 정리 실행", this);
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = HasMadeChanges;
            Close();
        }
    }
}
