// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 21917d525c01249e876a759349763d72048654ab8bc00759705095c7d0ce48bc
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Commanding;
using LagoVista.Core.Models;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace
{
    public interface IFeederViewModel : IMachineViewModelBase
    {
        bool ManualBusy { get; }
        bool ManualSourceHeld { get; }
        bool ManualSourceLocked { get; }
        bool ManualHasPocketIndex { get; }
        int ManualPocketIndex { get; set; }
        string ManualSourceDescription { get; }
        double ManualAngle { get; set; }
        string ManualStatus { get; }
        string ManualVacuum { get; }
        string ManualHead { get; }
        string ManualNozzle { get; }
        string ManualPickHeight { get; }
        bool ManualInspectionCameraActive { get; }
        void BeginManualManipulation();
        RelayCommand ManualGoCommand { get; }
        RelayCommand ManualPickCommand { get; }
        RelayCommand ManualCheckPresentCommand { get; }
        RelayCommand ManualInspectCommand { get; }
        RelayCommand ManualRotateCommand { get; }
        RelayCommand ManualReturnCommand { get; }
        RelayCommand ManualConfirmReleaseCommand { get; }
        RelayCommand ManualVisualReleaseCommand { get; }
        string SelectedCategoryKey { get; set; }
        string SelectedComponentSummaryId { get; set; }
        Point2D<double> CurrentPartLocation { get; }
        Component CurrentComponent { get; set; }
        bool UseCalculated { get; set; }

        int AvailableParts { get; }

        abstract Task<InvokeResult> NextPartAsync();
  
        Task<InvokeResult> PickCurrentPartAsync(PickAndPlaceJobPlacement placement = null);
        Task<InvokeResult> RecycleCurrentPartAsync();
        Task<InvokeResult> InspectCurrentPartAsync();

        Task<InvokeResult> CenterOnPartAsync();
        Task<InvokeResult> CenterOnPartAsync(Component component);

        Task<InvokeResult> MoveToPartInFeederAsync();
        Task<InvokeResult> SetVisionProfile();
        Task<InvokeResult> MoveToPartInFeederAsync(Component component);        
        Task<InvokeResult> PickPartAsync(Component component);
        Task<InvokeResult> InspectPartAsync(Component component);        
        Task<InvokeResult> RecyclePartAsync(Component component);


        ObservableCollection<EntityHeader> ComponentCategories { get; }
        ObservableCollection<ComponentSummary> Components { get; }
        ComponentPackage CurrentComponentPackage { get; set; }

        EntityHeader<TapeSizes> TapeSize { get; }
        EntityHeader<TapePitches> TapePitch { get; }

        RelayCommand PickCurrentPartCommand { get; }
        RelayCommand InspectCurrentPartCommand { get; }
        RelayCommand RecycleCurrentPartCommand { get; }

        RelayCommand NextPartCommand { get; }
        RelayCommand CenterOnPartCommand { get;  }
    }
}
