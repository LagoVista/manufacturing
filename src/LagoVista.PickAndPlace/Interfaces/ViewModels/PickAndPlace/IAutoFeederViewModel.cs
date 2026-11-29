// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: dc645e14e05dba9ee05e14296d50dba8584c993f6866f2b4960d5f6eb7124eda
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Commanding;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using System.Collections;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace
{
    public interface IAutoFeederViewModel : IFeederViewModel
    {
        ObservableCollection<MachineFeederRail> FeederRails { get; }
        ObservableCollection<AutoFeeder> Feeders { get; }

        string SelectedTemplateId { get; set; }
        ObservableCollection<AutoFeederTemplateSummary> Templates { get;  }

        AutoFeeder Current { get; set; }
        IPhotonFeederViewModel PhotonFeederViewModel { get; }

        Task<InvokeResult> InitializeFeederAsync();
        Task<InvokeResult> AdvanceFeedAsync();
        Task<InvokeResult> RetractFeedAsync();

        RelayCommand CreateAutoFeederFromTemplateCommand { get; }
        RelayCommand SetPartPickLocationCommand { get; }
        RelayCommand SetFeederFiducialLocationCommand { get; }
        RelayCommand SavePlacementCommand { get; }
        RelayCommand SaveRailReferenceCommand { get; }
        bool PlacementBusy { get; }
        bool HasPlacementCandidate { get; }
        bool ConfiguredTestArmed { get; set; }
        string PlacementStatus { get; }
        ObservableCollection<string> PlacementMessages { get; }
        void ResetPlacementDialog();

        InvokeResult<Point2D<double>> FindFeederFiducial();
        InvokeResult<Point2D<double>> FindPickLocation();

        InvokeResult<Point2D<double>> FindFeederFiducial(string autoFeederId);
        InvokeResult<Point2D<double>> FindPickLocation(string autoFeederId);


        RelayCommand AddCommand { get; }
        RelayCommand SaveCommand { get; }
        RelayCommand CancelCommand { get; }
        RelayCommand RefreshTemplatesCommand { get; }

        RelayCommand InitializeFeederCommand { get; }
        RelayCommand AdvanceFeedCommand { get; }
        RelayCommand RetractFeedCommand { get; }
        RelayCommand GoToPickLocationCommand { get; }
        RelayCommand GoToFiducialCommand { get; }
        RelayCommand GoToRailReferenceCommand { get; }
        RelayCommand GoToSlotOriginCommand { get; }
        RelayCommand GoToCalculatedFiducialCommand { get; }
        RelayCommand GoToCalculatedPickupCommand { get; }
        RelayCommand RefreshGeometryCommand { get; }
        RelayCommand PreviewGeometryCommand { get; }
        RelayCommand InspectTapeHoleCommand { get; }
        RelayCommand GoToTapeHoleCommand { get; }
        RelayCommand TurnOffPreviewLightCommand { get; }
    }
}
