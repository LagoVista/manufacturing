// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 55dad2d6dc3eb89c6dadade663161fbca431af657d3a5cf982587fda3ab4bc30
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Commanding;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Models;
using System.Collections.ObjectModel;

namespace LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace
{
    public interface IStripFeederViewModel : IFeederViewModel
    {
        InvokeResult<Point2D<double>> FindLocation(StripFeederLocationTypes moveType);

        int CurrentPartIndex { get; }
        int TotalPartsInFeederRow { get; }
        int AvailablePartsInFeederRow { get; }
        string SelectedTemplateId { get; }

        StripFeeder Current { get; set; }
        StripFeederRow CurrentRow { get; set; }
        ObservableCollection<MachineStagingPlate> StagingPlates { get; }
        ObservableCollection<StripFeederTemplateSummary> Templates { get; }

        ObservableCollection<StripFeeder> Feeders { get; }

        // Feeder-level procedure rendered by the WPF modal dialog.
        ObservableCollection<FeederCalibrationFlowStep> FeederFlowSteps { get; }
        string FeederFlowStatus { get; }
        bool FeederFlowRunning { get; }
        bool FeederFlowFinished { get; }
        System.Threading.Tasks.Task StartFeederCalibrationFlowAsync(StripFeederCalibrationScope scope = StripFeederCalibrationScope.Full);
        System.Threading.Tasks.Task<InvokeResult> SaveSelectedRowParametersAsync(int count, int index);

        ObservableCollection<FeederCalibrationStepDisplay> FeederCalibrationSteps { get; }
        string FeederCalibrationStatus { get; }
        string FeederCalibrationMeasurement { get; }
        string FeederCalibrationHistoryStatus { get; }
        string FeederCalibrationActionLabel { get; }
        string FeederCalibrationAutoRunLabel { get; }
        string FeederCalibrationAutoRunStatus { get; }
        RelayCommand FeederCalibrationNextCommand { get; }
        RelayCommand FeederCalibrationAutoRunCommand { get; }
        RelayCommand FeederCalibrationRetryCommand { get; }
        RelayCommand FeederCalibrationCancelCommand { get; }
        RelayCommand FeederCalibrationNewRunCommand { get; }
        RelayCommand FeederCalibrationRetryHistoryCommand { get; }

        RelayCommand SetFeederOriginCommand { get; }

        RelayCommand GoToFeederOriginCommand { get; }
        RelayCommand FrameFeederBarcodeCommand { get; }
        RelayCommand ScanFeederBarcodeCommand { get; }
        string FeederBarcodeScanStatus { get; }
        string FeederBarcodeScanDetails { get; }
        bool FeederBarcodeScanVerified { get; }
        RelayCommand GoToFeederReferenceHoleCommand { get; }

        RelayCommand SetFirstFeederReferenceHoleCommand { get; }
        RelayCommand SetLastFeederReferenceHoleCommand { get; }
        RelayCommand GoToFirstFeederReferenceHoleCommand { get; }
        RelayCommand GoToLastFeederReferenceHoleCommand { get; }

        RelayCommand GoToFirstPartCommand { get; }
        RelayCommand GoToLastPartCommand { get; }
        RelayCommand GoToCurrentPartCommand { get; }
        RelayCommand GoToNextPartCommand { get; }
        RelayCommand GoToPreviousPartCommand { get; }

        RelayCommand AddCommand { get; }
        RelayCommand SaveCommand { get; }
        RelayCommand SaveAndCloseCommand { get; }
        RelayCommand CancelCommand { get; }
        RelayCommand DoneRowCommand { get; }
        RelayCommand RefreshTemplatesCommand { get; }
        RelayCommand SetComponentCommand {get;}
    }
}
