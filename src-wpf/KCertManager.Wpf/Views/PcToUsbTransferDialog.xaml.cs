using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KCertManager.Wpf.Models;
using KCertManager.Wpf.Services;
using KCertManager.Wpf.ViewModels;

namespace KCertManager.Wpf.Views
{
    public partial class PcToUsbTransferDialog : Window
    {
        private readonly PcToUsbTransferViewModel _viewModel;

        public PcToUsbTransferDialog() : this(null, null, null)
        {
        }

        public PcToUsbTransferDialog(MainViewModel? mainVm, IEnumerable<CertificateItem>? certs = null, IEnumerable<DriveItem>? drives = null)
        {
            InitializeComponent();
            _viewModel = new PcToUsbTransferViewModel(
                certs,
                drives ?? mainVm?.AvailableTargetDrives,
                null,
                mainVm != null ? mainVm.RecordBackupHistoryItem : null);
            _viewModel.TransferCompleted += ViewModel_TransferCompleted;
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            Loaded += (s, e) => UpdateDriveCardBorder();
            Closed += (s, e) =>
            {
                _viewModel.TransferCompleted -= ViewModel_TransferCompleted;
                _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
                _viewModel.Dispose();
            };
            DataContext = _viewModel;
        }

        private void ViewModel_TransferCompleted()
        {
            DialogResult = true;
            Close();
        }

        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PcToUsbTransferViewModel.SelectedTargetDrive))
            {
                if (Dispatcher == null || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                    return;

                if (Dispatcher.CheckAccess())
                {
                    UpdateDriveCardBorder();
                }
                else
                {
                    Dispatcher.BeginInvoke(new Action(UpdateDriveCardBorder));
                }
            }
        }

        private void UpdateDriveCardBorder()
        {
            if (DestDriveCardBorder != null && _viewModel != null)
            {
                bool isUsb = _viewModel.SelectedTargetDrive?.IsRemovable ?? true;
                WpfAnimatedBorderHelper.ApplyAnimatedGradientBorder(DestDriveCardBorder, isSelected: true, isRemovableUsb: isUsb);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void RbOverwrite_Checked(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null) _viewModel.ConflictOption = "overwrite";
        }

        private void RbRename_Checked(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null) _viewModel.ConflictOption = "rename";
        }

        private void RbSkip_Checked(object sender, RoutedEventArgs e)
        {
            if (_viewModel != null) _viewModel.ConflictOption = "skip";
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
    }
}
