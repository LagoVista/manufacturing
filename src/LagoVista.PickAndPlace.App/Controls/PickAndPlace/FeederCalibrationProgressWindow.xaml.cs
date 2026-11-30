using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Models;
using LagoVista.Manufacturing.Models;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;

namespace LagoVista.PickAndPlace.App.Controls.PickAndPlace
{
    /// <summary>
    /// Only presentation and lifecycle. All machine movement, evidence and
    /// persistence stay in StripFeederViewModel's typed procedure.
    /// </summary>
    public partial class FeederCalibrationProgressWindow : Window
    {
        private bool _started;
        public StripFeederCalibrationScope Scope { get; set; } = StripFeederCalibrationScope.Full;
        public StripFeederRow SelectedRow { get; set; }

        public FeederCalibrationProgressWindow()
        {
            InitializeComponent();
        }

        private IStripFeederViewModel Procedure => DataContext as IStripFeederViewModel;

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_started) return;
            _started = true;
            await RunCalibrationAsync();
        }

        private async void RunAgain_Click(object sender, RoutedEventArgs e)
        {
            await RunCalibrationAsync();
        }

        private async Task RunCalibrationAsync()
        {
            if (Procedure == null || Procedure.FeederFlowRunning) return;
            // The progress window itself is modeless. Preserve the previous
            // modal exclusion of manual controls while this sequence owns
            // the machine; release it immediately when the sequence stops.
            var owner = Owner;
            var wasEnabled = owner?.IsEnabled == true;
            try
            {
                if (wasEnabled)
                    owner.IsEnabled = false;
                if (Scope != StripFeederCalibrationScope.Full && !ReferenceEquals(Procedure.CurrentRow, SelectedRow))
                {
                    MessageBox.Show(this, "The selected row changed. Open calibration from the desired row.", "Row calibration");
                    return;
                }
                await Procedure.StartFeederCalibrationFlowAsync(Scope);
            }
            finally
            {
                if (wasEnabled)
                    owner.IsEnabled = true;
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (Procedure?.FeederFlowRunning != true)
                Close();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            // Closing the progress window is never an emergency stop or cancellation of
            // already queued physical motion. Keep the view until stopped.
            if (Procedure?.FeederFlowRunning == true)
                e.Cancel = true;
        }
    }
}
