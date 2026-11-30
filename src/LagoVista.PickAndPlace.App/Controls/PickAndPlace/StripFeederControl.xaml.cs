// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 40ea886c7cbf486266f0866a49dd7040a75022526f78dcf92373a5f45b5cc1e7
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Models;
using DirectShowLib;
using LagoVista.Core.IOC;
using LagoVista.Core.Models;
using LagoVista.PickAndPlace.App.Views;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.ViewModels.Vision;
using LagoVista.XPlat;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace LagoVista.PickAndPlace.App.Controls.PickAndPlace
{
    /// <summary>
    /// Interaction logic for StripFeederControl.xaml
    /// </summary>
    public partial class StripFeederControl : VMBoundUserControl<IStripFeederViewModel>
    {
        public StripFeederControl()
        {
            InitializeComponent();
        }

        private void Workbench_Loaded(object sender, RoutedEventArgs e)
        {
            ViewModel?.BeginManualManipulation();
        }

        private void Rows_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ViewModel?.ManualSourceLocked == false)
                ViewModel.BeginManualManipulation();
        }

        private void TuneRectangle_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.FeederFlowRunning != false || ViewModel?.ManualBusy == true ||
                ViewModel?.Machine?.IsLocating == true || ViewModel?.Machine?.Busy == true) return;
            if (ViewModel.Machine?.PositionImageCaptureService is LagoVista.PickAndPlace.App.Services.ImageCaptureService capture)
                new RectangleTuningWindow(capture) { Owner = Window.GetWindow(this) }.ShowDialog();
        }

        private void VisionSettings_Click(object sender, RoutedEventArgs e)
        {
            var vm = SLWIOC.Create<IVisionProfileViewModel>();
            vm.Camera = ViewModel?.Machine?.PositionImageCaptureService?.Camera;
            if (vm.Camera == null) return;
            vm.SelectedCameraDevicePath = vm.Camera.CameraDevice?.Id ?? "-1";
            var cameras = DsDevice.GetDevicesOfCat(FilterCategory.VideoInputDevice);
            var cameraList = cameras.Select(cm => EntityHeader.Create(cm.DevicePath, cm.Name)).ToList();
            cameraList.Insert(0, EntityHeader.Create("-1", "-select camera-"));
            vm.CameraList = new System.Collections.ObjectModel.ObservableCollection<EntityHeader>(cameraList);
            var dialog = new VisionSettingsView { Owner = Window.GetWindow(this), DataContext = vm };
            dialog.Show();
        }

        private void OpenFeederCalibration_Click(object sender, RoutedEventArgs e)
            => OpenCalibration(StripFeederCalibrationScope.Full);

        private async Task<bool> SaveRowParametersAsync()
        {
            if (!(DataContext is IStripFeederViewModel vm) || vm.CurrentRow == null ||
                vm.FeederFlowRunning || vm.ManualSourceLocked) return false;
            if (!Int32.TryParse(RowPartCount.Text, out var count) ||
                !Int32.TryParse(RowCurrentPart.Text, out var index))
            {
                MessageBox.Show(Window.GetWindow(this), "Enter whole numbers for parts and current part.", "Row parameters");
                return false;
            }
            var owner = Window.GetWindow(this);
            var enabled = owner?.IsEnabled == true;
            try
            {
                if (enabled) owner.IsEnabled = false;
                var result = await vm.SaveSelectedRowParametersAsync(count, index);
                if (!result.Successful)
                {
                    MessageBox.Show(owner, result.ErrorMessage, "Row parameters");
                    return false;
                }
                return true;
            }
            finally { if (enabled) owner.IsEnabled = true; }
        }

        private async void SaveRowParameters_Click(object sender, RoutedEventArgs e)
            => await SaveRowParametersAsync();

        private async void InspectCurrentPart_Click(object sender, RoutedEventArgs e)
        {
            if (await SaveRowParametersAsync())
                OpenCalibration(StripFeederCalibrationScope.InspectCurrentPart);
        }

        private async void CalibrateRow_Click(object sender, RoutedEventArgs e)
        {
            if (await SaveRowParametersAsync())
                OpenCalibration(StripFeederCalibrationScope.InstalledTape);
        }

        private void OpenCalibration(StripFeederCalibrationScope scope)
        {
            if (!(DataContext is IStripFeederViewModel vm) || vm.Current == null ||
                (scope != StripFeederCalibrationScope.Full && vm.CurrentRow == null))
            {
                MessageBox.Show("Select a saved strip feeder and the intended row.",
                    "Feeder calibration", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var existing = Application.Current.Windows.OfType<FeederCalibrationProgressWindow>()
                .FirstOrDefault(w => w.IsVisible && ReferenceEquals(w.DataContext, vm));
            if (existing != null)
            {
                if (vm.FeederFlowRunning)
                {
                    existing.Activate();
                    return;
                }
                existing.Close();
            }
            if (vm.FeederFlowRunning || vm.ManualSourceLocked) return;
            var dialog = new FeederCalibrationProgressWindow
            {
                DataContext = vm,
                Owner = Window.GetWindow(this),
                Scope = scope,
                SelectedRow = scope == StripFeederCalibrationScope.Full ? null : vm.CurrentRow
            };
            dialog.Show();
        }
    }
}
