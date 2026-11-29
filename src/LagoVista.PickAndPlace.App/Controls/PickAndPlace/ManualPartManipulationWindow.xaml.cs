using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using System.ComponentModel;
using System.Windows;

namespace LagoVista.PickAndPlace.App.Controls.PickAndPlace
{
    public partial class ManualPartManipulationWindow : Window
    {
        private readonly IFeederViewModel _vm;
        public ManualPartManipulationWindow(IFeederViewModel vm)
        {
            _vm = vm;
            InitializeComponent();
            DataContext = vm;
            vm.BeginManualManipulation();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
        private void EmergencyStop_Click(object sender, RoutedEventArgs e) => _vm.Machine?.EmergencyStop();

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            // Do not let another screen accidentally advance the held pocket.
            // On disconnect or loss of homing, permit existing machine recovery;
            // the frozen source remains in the VM for explicit reconciliation.
            e.Cancel = _vm.ManualBusy || (_vm.ManualSourceHeld && _vm.Machine?.Connected == true &&
                _vm.Machine.WasMachineHomed);
        }
    }
}
