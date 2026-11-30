// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 40ea886c7cbf486266f0866a49dd7040a75022526f78dcf92373a5f45b5cc1e7
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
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
        {
            if (!(DataContext is IStripFeederViewModel vm) || vm.Current == null)
            {
                MessageBox.Show("Select a saved strip feeder before starting calibration.",
                    "Feeder calibration", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // One progress window per workbench. Modeless presentation allows
            // inspection/repositioning after the run without a nested modal loop.
            var existing = Application.Current.Windows.OfType<FeederCalibrationProgressWindow>()
                .FirstOrDefault(w => w.IsVisible && ReferenceEquals(w.DataContext, vm));
            if (existing != null)
            {
                if (existing.WindowState == System.Windows.WindowState.Minimized)
                    existing.WindowState = System.Windows.WindowState.Normal;
                existing.Activate();
                return;
            }
            if (vm.FeederFlowRunning)
                return;
            var dialog = new FeederCalibrationProgressWindow
            {
                DataContext = vm,
                Owner = Window.GetWindow(this)
            };
            dialog.Show();
        }
    }
}
