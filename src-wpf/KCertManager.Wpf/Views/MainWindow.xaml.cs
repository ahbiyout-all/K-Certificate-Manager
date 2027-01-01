using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;
using KCertManager.Wpf.ViewModels;

namespace KCertManager.Wpf.Views
{
    public partial class MainWindow : Window
    {
        private const int WM_DEVICECHANGE = 0x0219;
        private const int DBT_DEVICEARRIVAL = 0x8000;
        private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
        private const int DBT_DEVNODES_CHANGED = 0x0007;
        private const int DBT_DEVTYP_VOLUME = 0x00000002;

        [StructLayout(LayoutKind.Sequential)]
        private struct DEV_BROADCAST_HDR
        {
            public int dbch_size;
            public int dbch_devicetype;
            public int dbch_reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DEV_BROADCAST_VOLUME
        {
            public int dbcv_size;
            public int dbcv_devicetype;
            public int dbcv_reserved;
            public int dbcv_unitmask;
            public short dbcv_flags;
        }

        public MainWindow()
        {
            MainViewModel.ApplyTheme(SettingsService.Instance.Settings.Theme ?? "dark");
            InitializeComponent();
            SafeLoadAssets();
            Loaded += MainWindow_Loaded;
        }

        private void SafeLoadAssets()
        {
            // 1. Load brand logo image for the top-left title bar
            string[] logoResourceNames = {
                "Assets/app-logo.png",
                "Assets/app-logo.jpg",
                "Assets/app-icon.png",
                "Assets/app-icon.jpg",
                "Assets/favicon.jpg"
            };

            foreach (var relPath in logoResourceNames)
            {
                try
                {
                    var uri = new Uri($"pack://application:,,,/{relPath}", UriKind.Absolute);
                    var streamInfo = Application.GetResourceStream(uri);
                    if (streamInfo == null || streamInfo.Stream == null)
                    {
                        uri = new Uri($"pack://application:,,,/KCertManager.Wpf;component/{relPath}", UriKind.Absolute);
                        streamInfo = Application.GetResourceStream(uri);
                    }
                    if (streamInfo != null && streamInfo.Stream != null)
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.StreamSource = streamInfo.Stream;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        if (AppLogoImage != null)
                        {
                            AppLogoImage.Source = bmp;
                        }
                        break;
                    }
                }
                catch { }

                try
                {
                    var baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    var localPath = Path.Combine(baseDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(localPath))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(localPath, UriKind.Absolute);
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        if (AppLogoImage != null)
                        {
                            AppLogoImage.Source = bmp;
                        }
                        break;
                    }
                }
                catch { }
            }

            // 2. Load window application icon (.ico)
            try
            {
                var iconUri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
                var iconStream = Application.GetResourceStream(iconUri);
                if (iconStream == null || iconStream.Stream == null)
                {
                    iconUri = new Uri("pack://application:,,,/KCertManager.Wpf;component/Assets/app.ico", UriKind.Absolute);
                    iconStream = Application.GetResourceStream(iconUri);
                }
                if (iconStream != null && iconStream.Stream != null)
                {
                    Icon = BitmapFrame.Create(iconStream.Stream);
                }
            }
            catch { }
        }

        private HwndSource? _hwndSource;
        private System.ComponentModel.PropertyChangedEventHandler? _vmPropertyChangedHandler;
        private Action<System.Collections.Generic.IList<CertificateItem>>? _openTargetPickerHandler;

        private void DispatchUi(Action action)
        {
            if (Dispatcher == null || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            {
                return;
            }
            if (Dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                Dispatcher.BeginInvoke(action);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);

            try
            {
                _hwndSource?.RemoveHook(HwndMessageHook);
                _hwndSource = null;
            }
            catch { }

            try
            {
                if (ViewModel != null)
                {
                    if (_vmPropertyChangedHandler != null)
                    {
                        ViewModel.PropertyChanged -= _vmPropertyChangedHandler;
                        _vmPropertyChangedHandler = null;
                    }
                    if (_openTargetPickerHandler != null)
                    {
                        ViewModel.RequestOpenTargetDrivePicker -= _openTargetPickerHandler;
                        _openTargetPickerHandler = null;
                    }
                }
            }
            catch { }

            try
            {
                (DataContext as IDisposable)?.Dispose();
            }
            catch { }

            try
            {
                Application.Current?.Shutdown(0);
            }
            catch { }
        }

        public MainViewModel? ViewModel => DataContext as MainViewModel;
        private GridLength _savedSidebarWidth = new GridLength(410);

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var helper = new WindowInteropHelper(this);
                var source = HwndSource.FromHwnd(helper.Handle);
                if (source != null)
                {
                    _hwndSource = source;
                    source.AddHook(HwndMessageHook);
                }

                if (ViewModel != null)
                {
                    _vmPropertyChangedHandler = (s, args) =>
                    {
                        if (args.PropertyName == nameof(MainViewModel.IsCertificateDetailSidebarVisible))
                        {
                            DispatchUi(() =>
                            {
                                if (ViewModel != null)
                                    UpdateDetailSidebarColumn(ViewModel.IsCertificateDetailSidebarVisible);
                            });
                        }
                        else if (args.PropertyName == nameof(MainViewModel.SelectedTargetDrive) ||
                                 args.PropertyName == nameof(MainViewModel.CurrentTheme))
                        {
                            DispatchUi(UpdateSidebarTargetDriveBorder);
                        }
                    };
                    ViewModel.PropertyChanged += _vmPropertyChangedHandler;

                    // Initial state sync
                    UpdateDetailSidebarColumn(ViewModel.IsCertificateDetailSidebarVisible);
                    UpdateSidebarTargetDriveBorder();

                    _openTargetPickerHandler = (targets) =>
                    {
                        DispatchUi(() => _ = OpenTargetDrivePickerForCertificatesAsync(targets));
                    };
                    ViewModel.RequestOpenTargetDrivePicker += _openTargetPickerHandler;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[HwndSource Hook Error] {ex.Message}");
            }
        }

        private void UpdateSidebarTargetDriveBorder()
        {
            if (SidebarTargetDriveBorder != null && ViewModel != null)
            {
                bool isUsb = ViewModel.SelectedTargetDrive?.IsRemovable ?? true;
                WpfAnimatedBorderHelper.ApplyAnimatedGradientBorder(SidebarTargetDriveBorder, isSelected: true, isRemovableUsb: isUsb);
            }
        }

        private void UpdateDetailSidebarColumn(bool isVisible)
        {
            if (ColDetailSidebar == null || ColSplitter == null) return;

            if (!isVisible)
            {
                // Save current width before collapsing if valid
                if (ColDetailSidebar.Width.Value > 50)
                {
                    _savedSidebarWidth = ColDetailSidebar.Width;
                }
                ColDetailSidebar.MinWidth = 0;
                ColDetailSidebar.MaxWidth = 0;
                ColDetailSidebar.Width = new GridLength(0);
                ColSplitter.Width = new GridLength(0);
            }
            else
            {
                ColDetailSidebar.MinWidth = 300;
                ColDetailSidebar.MaxWidth = 680;
                ColDetailSidebar.Width = _savedSidebarWidth.Value >= 300 ? _savedSidebarWidth : new GridLength(410);
                ColSplitter.Width = GridLength.Auto;
            }
        }

        private void CertDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CertDataGrid.SelectedItem is CertificateItem cert && ViewModel != null)
            {
                ViewModel.SelectedCertificate = cert;
            }
        }

        private void CopyField_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag != null)
            {
                var text = btn.Tag.ToString();
                if (!string.IsNullOrEmpty(text))
                {
                    try
                    {
                        Clipboard.SetText(text);
                        ViewModel?.ShowToast($"📋 클립보드에 복사되었습니다");
                    }
                    catch { }
                }
            }
        }

        private IntPtr HwndMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DEVICECHANGE)
            {
                int wp = wParam.ToInt32();
                if (wp == DBT_DEVICEARRIVAL || wp == DBT_DEVICEREMOVECOMPLETE || wp == DBT_DEVNODES_CHANGED)
                {
                    string hintDrive = string.Empty;
                    if (lParam != IntPtr.Zero)
                    {
                        try
                        {
                            var hdr = (DEV_BROADCAST_HDR)Marshal.PtrToStructure(lParam, typeof(DEV_BROADCAST_HDR))!;
                            if (hdr.dbch_devicetype == DBT_DEVTYP_VOLUME)
                            {
                                var vol = (DEV_BROADCAST_VOLUME)Marshal.PtrToStructure(lParam, typeof(DEV_BROADCAST_VOLUME))!;
                                for (int i = 0; i < 26; i++)
                                {
                                    if ((vol.dbcv_unitmask & (1 << i)) != 0)
                                    {
                                        hintDrive = $"{(char)('A' + i)}:\\";
                                        break;
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    ViewModel?.HandleDeviceChanged(hintDrive);
                }
            }
            return IntPtr.Zero;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Ignore clicks originating from interactive controls inside the header
            if (e.OriginalSource is DependencyObject sourceObj)
            {
                var current = sourceObj;
                while (current != null && current != this)
                {
                    if (current is System.Windows.Controls.Primitives.ButtonBase ||
                        current is System.Windows.Controls.Primitives.ScrollBar ||
                        current is System.Windows.Controls.Primitives.Thumb ||
                        current is System.Windows.Controls.Primitives.RangeBase ||
                        current is System.Windows.Controls.ComboBox ||
                        current is System.Windows.Controls.ComboBoxItem ||
                        current is System.Windows.Controls.Primitives.TextBoxBase ||
                        current is System.Windows.Controls.PasswordBox)
                    {
                        return;
                    }
                    current = System.Windows.Media.VisualTreeHelper.GetParent(current);
                }
            }

            if (e.ClickCount == 2)
            {
                MaximizeRestoreWindow_Click(sender, e);
                return;
            }

            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch { }
            }
        }

        /// <summary>
        /// Translates vertical mouse wheel scroll over the header toolbar into smooth horizontal scrolling.
        /// </summary>
        private void HeaderScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (HeaderScrollViewer != null)
            {
                // Smooth horizontal delta scroll (48px per notch)
                if (e.Delta < 0)
                {
                    HeaderScrollViewer.ScrollToHorizontalOffset(HeaderScrollViewer.HorizontalOffset + 48);
                }
                else
                {
                    HeaderScrollViewer.ScrollToHorizontalOffset(HeaderScrollViewer.HorizontalOffset - 48);
                }
                e.Handled = true;
            }
        }

        private void MinimizeWindow_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void MaximizeRestoreWindow_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void CloseWindow_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (RootWindowBorder != null)
            {
                RootWindowBorder.Padding = WindowState == WindowState.Maximized
                    ? new Thickness(7)
                    : new Thickness(0);
            }

            if (TxtMaxRestoreIcon != null)
            {
                TxtMaxRestoreIcon.Text = WindowState == WindowState.Maximized ? "❐" : "□";
            }
        }

        private void ThemeDark_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.CurrentTheme = "dark";
        }

        private void ThemeGray_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.CurrentTheme = "gray";
        }

        private void ThemeWhite_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.CurrentTheme = "white";
        }

        private void ThemeBeige_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null) ViewModel.CurrentTheme = "beige";
        }

        private void ThemeBlack_Click(object sender, RoutedEventArgs e)
        {
            ThemeDark_Click(sender, e);
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string tag && ViewModel != null)
            {
                ViewModel.SelectedFilter = tag;
            }
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            ViewModel?.SelectAllCommand.Execute(true);
        }

        private void DeselectAll_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null)
            {
                ViewModel.SelectAllCommand.Execute(false);
                ViewModel.SelectedCertificate = null;
                CertDataGrid.SelectedItem = null;
            }
        }

        private async void OpenUsbTransfer_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var usbDrives = ViewModel?.RemovableDrives != null && ViewModel.RemovableDrives.Any(d => d.IsRemovable && !d.IsCdRom && d.IsReady)
                    ? ViewModel.RemovableDrives.Where(d => d.IsRemovable && !d.IsCdRom && d.IsReady).ToList()
                    : await Task.Run(() => UsbDriveWatcher.GetAvailableDrives().Where(d => d.IsRemovable && !d.IsCdRom && d.IsReady).ToList());
                if (usbDrives.Count == 0)
                {
                    var result = MessageBox.Show(
                        this,
                        "현재 컴퓨터에 연결된 USB 이동식 드라이브가 없습니다.\n\n" +
                        "• 인증서가 저장된 USB 메모리를 PC에 꽂은 후 다시 'USB ➔ PC 넣기'를 눌러주세요.\n" +
                        "• 방금 USB를 꽂으셨다면 Windows 인식(2~3초) 후 다시 시도해주세요.\n\n" +
                        "USB 가져오기 창을 먼저 열어두시겠습니까?",
                        "USB 드라이브 미감지 안내",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (result == MessageBoxResult.No)
                    {
                        return;
                    }
                }

                bool hasTransferred = false;
                var dialog = new UsbTransferDialog(null, ViewModel != null ? ViewModel.RecordBackupHistoryItem : null)
                {
                    Owner = this
                };
                var usbVm = dialog.DataContext as UsbTransferViewModel;
                Action? onTransferCompleted = null;
                if (usbVm != null)
                {
                    onTransferCompleted = () => hasTransferred = true;
                    usbVm.TransferCompleted += onTransferCompleted;
                }
                try
                {
                    dialog.ShowDialog();
                }
                finally
                {
                    if (usbVm != null && onTransferCompleted != null)
                    {
                        usbVm.TransferCompleted -= onTransferCompleted;
                    }
                }
                if (hasTransferred && ViewModel != null)
                {
                    _ = ViewModel.RefreshDrivesAsync();
                    _ = ViewModel.RefreshCertificatesAsync();
                }
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"USB 가져오기 창을 실행하는 중 안내:\n\n{ex.Message}\n\nUSB 연결 상태를 확인 후 다시 시도해 주세요.",
                    "안내",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void OpenRenewalGuidance_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new RenewalGuidanceDialog(ViewModel?.FilteredCertificates)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void OpenExpiryRenewalGuidance_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            var urgentCerts = ViewModel.AllCertificates
                .Where(c => c.Status == ExpiryStatus.Expired || c.Status == ExpiryStatus.ExpiringSoon)
                .OrderBy(c => c.RemainingDays)
                .ToList();

            var dialog = new RenewalGuidanceDialog(urgentCerts.Any() ? urgentCerts : ViewModel.AllCertificates)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void OpenDiagnostics_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            try
            {
                var dialog = new DiagnosticsRepairDialog(
                    ViewModel.AllCertificates,
                    ViewModel.BackupService,
                    () => ViewModel.RefreshAllCertificatesCompleteAsync())
                {
                    Owner = this
                };
                if (dialog.ShowDialog() == true || dialog.HasMadeChanges)
                {
                    ViewModel.RefreshTrash();
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "중복 인증서 정리 및 폴더 자동 복구 창 열기");
            }
        }

        private void OpenMisplacedRepair_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            try
            {
                var dialog = new DiagnosticsRepairDialog(
                    ViewModel.AllCertificates,
                    ViewModel.BackupService,
                    () => ViewModel.RefreshAllCertificatesCompleteAsync(),
                    initialTabIndex: 1)
                {
                    Owner = this
                };
                if (dialog.ShowDialog() == true || dialog.HasMadeChanges)
                {
                    ViewModel.RefreshTrash();
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "잘못된 위치 인증서 복구·제거 창 열기");
            }
        }

        private void OpenFolderTreeCleanup_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            try
            {
                var dialog = new FolderTreeCleanupDialog(
                    ViewModel.CustomSearchPaths,
                    () => ViewModel.RefreshAllCertificatesCompleteAsync())
                {
                    Owner = this
                };
                if (dialog.ShowDialog() == true || dialog.HasMadeChanges)
                {
                    ViewModel.RefreshTrash();
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "인증서 폴더 트리 구조 정리 창 열기");
            }
        }

        private void OpenSearchLocations_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SearchLocationsDialog(ViewModel?.CustomSearchPathEntries)
            {
                Owner = this
            };
            if (dialog.ShowDialog() == true)
            {
                ViewModel?.UpdateCustomSearchPathEntries(dialog.CustomPathEntries);
                _ = ViewModel?.RefreshCertificatesAsync();
            }
        }

        private void OpenBackupHistory_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            var dialog = new BackupHistoryDialog(ViewModel.BackupHistory)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void BtnMaintenanceMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.ContextMenu != null)
            {
                btn.ContextMenu.DataContext = DataContext;
                btn.ContextMenu.PlacementTarget = btn;
                btn.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                btn.ContextMenu.IsOpen = true;
            }
        }

        private void OpenTrash_Click(object sender, RoutedEventArgs e)
        {
            OpenTrashDialogCore(openConflictBackupsOnly: false);
        }

        private void OpenTrashConflictBackups_Click(object sender, RoutedEventArgs e)
        {
            OpenTrashDialogCore(openConflictBackupsOnly: true);
        }

        public void OpenDiagnosticsFromExternal()
        {
            OpenDiagnostics_Click(this, new RoutedEventArgs());
        }

        public void OpenFolderTreeCleanupFromExternal()
        {
            OpenFolderTreeCleanup_Click(this, new RoutedEventArgs());
        }

        public void OpenTrashConflictBackupsFromExternal()
        {
            OpenTrashDialogCore(openConflictBackupsOnly: true);
        }

        private void OpenTrashDialogCore(bool openConflictBackupsOnly)
        {
            try
            {
                var dialog = new TrashDialog(openConflictBackupsOnly)
                {
                    Owner = this
                };
                if (dialog.ShowDialog() == true || dialog.AnyItemRestored)
                {
                    _ = ViewModel?.RefreshCertificatesAsync();
                }
                ViewModel?.RefreshTrash();
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "휴지통 대화상자 열기");
            }
        }

        private void OpenActivityLog_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ActivityLogDialog
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void OpenSecurityGuide_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SecurityGuideDialog
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void OpenCertSecurityTool_Click(object sender, RoutedEventArgs e)
        {
            var targetCert = ViewModel?.SelectedCertificate ?? CertDataGrid.SelectedItem as CertificateItem;
            var dialog = new CertSecurityToolDialog(targetCert, targetCert != null ? 0 : 2)
            {
                Owner = this
            };
            if ((dialog.ShowDialog() == true || dialog.HasRestoredFiles) && ViewModel != null)
            {
                _ = ViewModel.RefreshCertificatesAsync();
            }
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SettingsDialog(ViewModel)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void OpenAbout_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new AboutDialog
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void CertDataGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            var column = e.Column;
            var sortMemberPath = column.SortMemberPath;
            if (string.IsNullOrEmpty(sortMemberPath)) return;

            e.Handled = true; // Prevent default sorting as we handle it ourselves

            var direction = (column.SortDirection != System.ComponentModel.ListSortDirection.Ascending)
                ? System.ComponentModel.ListSortDirection.Ascending
                : System.ComponentModel.ListSortDirection.Descending;
            column.SortDirection = direction;

            if (ViewModel != null)
            {
                ViewModel.SortFilteredCertificates(sortMemberPath, direction == System.ComponentModel.ListSortDirection.Ascending);
            }
        }

        private void CertDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            DependencyObject? dep = e.OriginalSource as DependencyObject;
            if (IsInteractiveRowElement(dep)) return;

            var row = FindParentDataGridRow(dep);
            if (row?.Item is CertificateItem item)
            {
                ShowDetailDialog(item);
            }
        }

        private CertificateItem? _pressedRowItem;

        private static bool IsInteractiveRowElement(DependencyObject? dep)
        {
            while (dep != null)
            {
                if (dep is CheckBox ||
                    dep is System.Windows.Controls.Primitives.ButtonBase ||
                    dep is System.Windows.Controls.Primitives.ScrollBar ||
                    dep is System.Windows.Controls.Primitives.Thumb ||
                    dep is System.Windows.Controls.Primitives.DataGridColumnHeader ||
                    dep is ContextMenu ||
                    dep is System.Windows.Controls.Primitives.TextBoxBase)
                {
                    return true;
                }

                if (dep is DataGridRow)
                {
                    return false;
                }

                dep = (dep is Visual || dep is System.Windows.Media.Media3D.Visual3D)
                    ? VisualTreeHelper.GetParent(dep)
                    : LogicalTreeHelper.GetParent(dep);
            }
            return false;
        }

        private static DataGridRow? FindParentDataGridRow(DependencyObject? dep)
        {
            while (dep != null)
            {
                if (dep is DataGridRow row)
                {
                    return row;
                }

                dep = (dep is Visual || dep is System.Windows.Media.Media3D.Visual3D)
                    ? VisualTreeHelper.GetParent(dep)
                    : LogicalTreeHelper.GetParent(dep);
            }
            return null;
        }

        private void CertDataGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _pressedRowItem = null;
            try
            {
                if (e.ClickCount >= 2)
                {
                    return;
                }

                DependencyObject? dep = e.OriginalSource as DependencyObject;
                if (IsInteractiveRowElement(dep))
                {
                    return;
                }

                var row = FindParentDataGridRow(dep);
                if (row?.Item is CertificateItem item)
                {
                    _pressedRowItem = item;
                }
            }
            catch { }
        }

        private void CertDataGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var pressed = _pressedRowItem;
            _pressedRowItem = null;

            if (pressed == null) return;

            try
            {
                DependencyObject? dep = e.OriginalSource as DependencyObject;
                if (IsInteractiveRowElement(dep))
                {
                    return;
                }

                var row = FindParentDataGridRow(dep);
                if (row?.Item is CertificateItem item && ReferenceEquals(item, pressed))
                {
                    item.IsSelected = !item.IsSelected;
                }
            }
            catch { }
        }

        private void CertDataGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.OriginalSource is DependencyObject dep)
                {
                    while (dep != null && !(dep is DataGridRow))
                    {
                        dep = (dep is Visual || dep is System.Windows.Media.Media3D.Visual3D)
                            ? VisualTreeHelper.GetParent(dep)
                            : LogicalTreeHelper.GetParent(dep);
                    }
                    if (dep is DataGridRow row && row.Item is CertificateItem item)
                    {
                        CertDataGrid.SelectedItem = item;
                    }
                }
            }
            catch { }
        }

        private void CertListHorizontalScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                ScrollViewer? sv = sender as ScrollViewer;
                if (sv == null && sender is DependencyObject dep)
                {
                    sv = FindVisualChild<ScrollViewer>(dep);
                }

                if (sv != null)
                {
                    if (e.Delta < 0)
                    {
                        sv.LineRight();
                    }
                    else
                    {
                        sv.LineLeft();
                    }
                    e.Handled = true;
                }
            }
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            int childCount = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childCount; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild)
                {
                    return typedChild;
                }
                T? childOfChild = FindVisualChild<T>(child);
                if (childOfChild != null)
                {
                    return childOfChild;
                }
            }
            return null;
        }

        private void BtnRowDetail_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is CertificateItem item)
            {
                ShowDetailDialog(item);
            }
        }

        private void ShowDetailDialog(CertificateItem item)
        {
            var dialog = new CertificateDetailDialog(item)
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        public async Task OpenTargetDrivePickerForCertificatesAsync(System.Collections.Generic.IList<CertificateItem> targets)
        {
            if (ViewModel == null || targets == null || !targets.Any()) return;

            try
            {
                await ViewModel.RefreshDrivesAsync();
                var dialog = new TargetDrivePickerDialog(targets, ViewModel.AvailableTargetDrives)
                {
                    Owner = this
                };

                if (dialog.ShowDialog() == true && dialog.SelectedDrive != null)
                {
                    ViewModel.SelectedTargetDrive = dialog.SelectedDrive;
                    await ViewModel.ExecuteBackupWithConflictOptionAsync(targets.ToList(), dialog.SelectedDrive, dialog.ConflictOption);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"복사 대상 디스크 선택 창을 여는 중 문제가 발생했습니다.\n\n{ex.Message}",
                    "오류",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnRowCopy_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is CertificateItem item)
            {
                _ = OpenTargetDrivePickerForCertificatesAsync(new System.Collections.Generic.List<CertificateItem> { item });
            }
        }

        private async void BtnRowRepairToStandard_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ViewModel != null && sender is Button btn && btn.DataContext is CertificateItem item)
                {
                    await ViewModel.MoveCertToStandardAsync(item);
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "표준 폴더로 인증서 이동", this);
            }
        }

        private void BtnRowDeleteMisplaced_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null && sender is Button btn && btn.DataContext is CertificateItem item)
            {
                ViewModel.DeleteCertificateWithConfirm(item);
            }
        }

        private void ContextMenuCopy_Click(object sender, RoutedEventArgs e)
        {
            if (CertDataGrid.SelectedItem is CertificateItem item)
            {
                _ = OpenTargetDrivePickerForCertificatesAsync(new List<CertificateItem> { item });
            }
            else if (ViewModel?.SelectedCertificate != null)
            {
                _ = OpenTargetDrivePickerForCertificatesAsync(new List<CertificateItem> { ViewModel.SelectedCertificate });
            }
            else
            {
                BackupSelected_Click(sender, e);
            }
        }

        private async void ContextMenuRepairToStandard_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var item = CertDataGrid.SelectedItem as CertificateItem ?? ViewModel?.SelectedCertificate;
                if (ViewModel != null && item != null)
                {
                    await ViewModel.MoveCertToStandardAsync(item);
                }
            }
            catch (Exception ex)
            {
                UserFriendlyMessageHelper.ShowError(ex, "표준 폴더로 인증서 이동", this);
            }
        }

        private void ContextMenuDeleteMisplaced_Click(object sender, RoutedEventArgs e)
        {
            var item = CertDataGrid.SelectedItem as CertificateItem ?? ViewModel?.SelectedCertificate;
            if (ViewModel != null && item != null)
            {
                ViewModel.DeleteCertificateWithConfirm(item);
            }
        }

        private void ContextMenuCopyPath_Click(object sender, RoutedEventArgs e)
        {
            var item = CertDataGrid.SelectedItem as CertificateItem ?? ViewModel?.SelectedCertificate;
            if (item != null && !string.IsNullOrEmpty(item.DirectoryPath))
            {
                try
                {
                    Clipboard.SetText(item.DirectoryPath);
                    MessageBox.Show(
                        this,
                        $"인증서 경로가 클립보드에 복사되었습니다:\n\n{item.DirectoryPath}",
                        "경로 복사 완료",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                catch { }
            }
        }

        private void ContextMenuDetail_Click(object sender, RoutedEventArgs e)
        {
            var item = CertDataGrid.SelectedItem as CertificateItem ?? ViewModel?.SelectedCertificate;
            if (item != null)
            {
                ShowDetailDialog(item);
            }
        }

        private void ContextMenuSecurityTool_Click(object sender, RoutedEventArgs e)
        {
            var targetCert = CertDataGrid.SelectedItem as CertificateItem ?? ViewModel?.SelectedCertificate;
            var dialog = new CertSecurityToolDialog(targetCert, targetCert != null ? 0 : 2)
            {
                Owner = this
            };
            if ((dialog.ShowDialog() == true || dialog.HasRestoredFiles) && ViewModel != null)
            {
                _ = ViewModel.RefreshCertificatesAsync();
            }
        }

        private void ContextMenuDelete_Click(object sender, RoutedEventArgs e)
        {
            var item = CertDataGrid.SelectedItem as CertificateItem ?? ViewModel?.SelectedCertificate;
            if (ViewModel != null && item != null)
            {
                ViewModel.DeleteCertificateWithConfirm(item);
            }
        }

        private void BackupSelected_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;

            var selected = ViewModel.FilteredCertificates.Where(x => x != null && x.IsSelected).ToList();

            if (!selected.Any())
            {
                MessageBox.Show(
                    this,
                    ViewModel.FilteredCertificates.Count > 0
                        ? "복사 또는 백업할 인증서 행을 클릭하거나 체크박스를 1개 이상 선택해 주세요.\n\n전체 인증서를 복사하려면 오른쪽 [전체 일괄 복사 / 백업] 버튼을 사용해 주세요."
                        : "복사 또는 백업할 인증서가 목록에 없습니다.",
                    "선택된 인증서 없음",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            _ = OpenTargetDrivePickerForCertificatesAsync(selected);
        }

        private void BackupAll_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;

            var all = ViewModel.FilteredCertificates.Where(x => x != null).ToList();

            if (!all.Any())
            {
                MessageBox.Show(this, "현재 표시된 목록에 복사할 인증서가 없습니다.", "알림", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _ = OpenTargetDrivePickerForCertificatesAsync(all);
        }

        private void Hyperlink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            try
            {
                if (e.Uri != null && e.Uri.IsAbsoluteUri &&
                    (e.Uri.Scheme == Uri.UriSchemeHttps || e.Uri.Scheme == Uri.UriSchemeHttp))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = e.Uri.AbsoluteUri,
                        UseShellExecute = true
                    });
                }
                e.Handled = true;
            }
            catch { }
        }
    }
}
