// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: a7e2d29ff15447f797bec43d14565a11860f5368b996fa6d58a0355f42c4f67c
// IndexVersion: 2
// --- END CODE INDEX META ---
using DirectShowLib;
using LagoVista.Core.IOC;
using LagoVista.Core.Models;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.App.Views;
using LagoVista.PickAndPlace.ViewModels.PickAndPlace;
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
    // Runs only while an actual feeder camera indicator is visible. No camera ownership or motion.
    internal static class LivePocketPreview
    {
        internal static void Attach(FrameworkElement indicator)
        {
            var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_,__) =>
            {
                if(indicator.DataContext is AutoFeederViewModel vm) vm.RefreshLivePocketPresence();
            };
            void Update()
            {
                if(indicator.IsLoaded && indicator.IsVisible) timer.Start();
                else timer.Stop();
            }
            indicator.Loaded += (_,__) => Update();
            indicator.Unloaded += (_,__) => timer.Stop();
            indicator.IsVisibleChanged += (_,__) => Update();
            Update();
        }
    }

    public sealed class FeederDiscoveryStatusConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            if (values.Length < 5 || !(values[0] is LagoVista.Manufacturing.Models.AutoFeeder feeder) ||
                !(values[1] is IPhotonFeederViewModel vm) || !(values[4] is bool connected) || !connected)
                return "Not scanned";
            var atSlot = vm.DiscoveredFeeders.FirstOrDefault(f => f.Slot == feeder.Slot);
            if (atSlot != null) return string.Equals(atSlot.Address, feeder.FeederId, StringComparison.OrdinalIgnoreCase)
                ? "Discovered" : "ID mismatch";
            if (vm.DiscoveredFeeders.Any(f => string.Equals(f.Address, feeder.FeederId, StringComparison.OrdinalIgnoreCase)))
                return "Discovered in another slot";
            if (feeder.Slot < 1 || feeder.Slot > 254) return "Invalid slot";
            var status = vm.GetDiscoveryStatus((byte)feeder.Slot);
            if (status.StartsWith("Missing", StringComparison.OrdinalIgnoreCase)) return "No response";
            if (status.Contains("communication error")) return "Communication error";
            return "Not scanned";
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Interaction logic for AutoFeederControl.xaml
    /// </summary>
    public partial class AutoFeederControl : VMBoundUserControl<IAutoFeederViewModel>
    {
        public AutoFeederControl()
        {
            InitializeComponent();
            LivePocketPreview.Attach(LivePocketIndicator);
        }

        private void TuneRectangle_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel?.PlacementBusy != false) return;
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

        private void OpenManualManipulation_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataContext is IAutoFeederViewModel vm) || vm.Current == null || vm.PlacementBusy || vm.PhotonFeederViewModel.IsBusBusy) return;
            new ManualPartManipulationWindow(vm) { Owner = Window.GetWindow(this) }.ShowDialog();
        }

        private void OpenPlacementCalibration_Click(object sender, RoutedEventArgs e)
        {
            if (!(DataContext is IAutoFeederViewModel vm) || vm.PlacementBusy) return;
            var dialog = new AutoFeederCalibrationWindow(vm) { Owner = Window.GetWindow(this) };
            dialog.ShowDialog();
        }
    }
}
