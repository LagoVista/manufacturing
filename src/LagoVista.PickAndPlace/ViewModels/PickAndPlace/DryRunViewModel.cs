// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: ec7f24d5c6a56267f51fe51b7158d8ed63b852a5ae99d9505423446beb1590fd
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Client.Core;
using LagoVista.Core;
using LagoVista.Core.Commanding;
using LagoVista.Core.Validation;
using System.Threading.Tasks;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Models;
using Newtonsoft.Json;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;

namespace LagoVista.PickAndPlace.ViewModels.PickAndPlace
{
    public class DryRunViewModel : JobExecutionBaseViewModel, IDryRunViewModel
    {

        public DryRunViewModel(IRestClient restClient, ICircuitBoardViewModel pcbVM, IPartInspectionViewModel partInspectionVM, IVacuumViewModel vacuumViewModel,
                               IJobManagementViewModel jobVM, IStripFeederViewModel stripFeederViewModel, IAutoFeederViewModel autoFeederViewModel, IMachineRepo machineRepo) : 
                                base(restClient, pcbVM, partInspectionVM, vacuumViewModel, jobVM, stripFeederViewModel, autoFeederViewModel, machineRepo)
        {
            
            PickPartCommand = CreatedMachineConnectedCommand(async () => await PickPart(), () => JobVM.CurrentComponent != null);
            InspectPartCommand = CreatedMachineConnectedCommand(async () => await InspectPart(), () => JobVM.CurrentComponent != null);
            CenterInspectedPartCommand = CreatedMachineConnectedCommand(CenterInspectedPart, () => JobVM.CurrentComponent != null);
            RecyclePartCommand = CreatedMachineConnectedCommand(async () => await RecyclePart(), () => JobVM.CurrentComponent != null);

            PlacePartCommand = CreatedMachineConnectedCommand(() => PcbVM.PlacePartOnboardAsync(JobVM.CurrentComponent, JobVM.Placement), () => JobVM.Placement != null);

            InspectPartOnBoardCommand = CreatedMachineConnectedCommand(() => PcbVM.InspectPartOnboardAsync(JobVM.CurrentComponent, JobVM.Placement), () => JobVM.Placement != null);
            
            PickPartFromBoardCommand = CreatedMachineConnectedCommand(async () =>
            {
                var result = await PcbVM.PickPartFromBoardAsync(JobVM.CurrentComponent, JobVM.Placement);
                if (!result.Successful) { SetActionResult(result); return; }
                result = await CheckPartPresent();
                if (result.Successful) await InspectPart();
            }, () => JobVM.Placement != null);

            RotatePartCommand = CreatedMachineConnectedCommand(() => JobVM.RotateCurrentPartAsync(JobVM.PartGroup, JobVM.Placement, ActiveFeederViewModel != null, false), () => JobVM.Placement != null);
            RotateBackPartCommand = CreatedMachineConnectedCommand(() => JobVM.RotateCurrentPartAsync(JobVM.PartGroup, JobVM.Placement, ActiveFeederViewModel != null, true), () => JobVM.Placement != null);

            ClonePartInspectionVisionProfileCommand = CreateCommand(ClonePartInspectionVisionProfile, () => JobVM.CurrentComponentPackage != null);
            ClonePartInTapeVisionProfileCommand = CreateCommand(ClonePartInTapeVisionProfile, () => JobVM.CurrentComponentPackage != null);
            ClonePartOnBoardVisionProfileCommand = CreateCommand(ClonePartOnBoardisionProfile, () => JobVM.CurrentComponentPackage != null);

            CheckPartPresentCommand = CreateCommand(async () => await CheckPartPresent(), () => JobVM.CurrentComponent != null);
            CheckNoPartPresentCommand = CreateCommand(async () => await CheckNoPartPresent(), () => JobVM.CurrentComponent != null);

            NextPartCommand = CreateCommand(NextPart, () => ActiveFeederViewModel != null);
        }

        public void ClonePartInspectionVisionProfile()
        {
            var partInspectionCampera = MachineConfiguration.Cameras.SingleOrDefault(cam => cam.CameraType.Value == Manufacturing.Models.CameraTypes.PartInspection);
            if(partInspectionCampera == null)
            {
                Machine.AddStatusMessage(Manufacturing.Models.StatusMessageTypes.FatalError, "Could not find part inspection camera.");
                return;
            }
            var newName = $"{MachineConfiguration.Cameras.First().CurrentVisionProfile.Name} ({JobVM.CurrentComponentPackage.Name})";
            var newProfile = JsonConvert.DeserializeObject<VisionProfile>(JsonConvert.SerializeObject(MachineConfiguration.Cameras.First().CurrentVisionProfile));
            newProfile.Name = newName;
            newProfile.Id = Guid.NewGuid().ToId();
            JobVM.CurrentComponentPackage.PartInspectionVisionProfile = newProfile;
            Machine.SetVisionProfile(Manufacturing.Models.CameraTypes.PartInspection, VisionProfileSource.ComponentPackage, JobVM.CurrentComponentPackage.Id, newProfile);
            JobVM.SaveComponentPackageCommand.Execute(null);
        }

        public async void NextPart()
        {
            var result = await ActiveFeederViewModel.NextPartAsync();
            if (!result.Successful) { SetActionResult(result); return; }
            var idx = JobVM.PartGroup.Placements.IndexOf(JobVM.Placement);
            if(idx == -1)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "Could not find current placement.");
                return;
            }
            idx++;
            if(JobVM.PartGroup.Placements.Count > idx)
            {
                JobVM.Placement = JobVM.PartGroup.Placements[idx];
                await MoveToPartInFeeder();
            }
            else
            {
                JobVM.Placement = null;
            }
        }

        public void ClonePartOnBoardisionProfile()
        {
            var positionCamera = MachineConfiguration.Cameras.SingleOrDefault(cam => cam.CameraType.Value == Manufacturing.Models.CameraTypes.Position);
            if (positionCamera == null)
            {
                Machine.AddStatusMessage(Manufacturing.Models.StatusMessageTypes.FatalError, "Could not find part position camera.");
                return;
            }
            var newName = $"{MachineConfiguration.Cameras.First().CurrentVisionProfile.Name} ({JobVM.CurrentComponentPackage.Name})";
            var newProfile = JsonConvert.DeserializeObject<VisionProfile>(JsonConvert.SerializeObject(MachineConfiguration.Cameras.First().CurrentVisionProfile));
            newProfile.Name = newName;
            newProfile.Id = Guid.NewGuid().ToId();
            JobVM.CurrentComponentPackage.PartOnBoardVisionProfile = newProfile;
            Machine.SetVisionProfile(Manufacturing.Models.CameraTypes.Position, VisionProfileSource.ComponentPackage, JobVM.CurrentComponentPackage.Id, newProfile);
            JobVM.SaveComponentPackageCommand.Execute(null);
        }

        public void ClonePartInTapeVisionProfile()
        {
            var positionCamera = MachineConfiguration.Cameras.SingleOrDefault(cam => cam.CameraType.Value == Manufacturing.Models.CameraTypes.Position);
            if (positionCamera == null)
            {
                Machine.AddStatusMessage(Manufacturing.Models.StatusMessageTypes.FatalError, "Could not find part position camera.");
                return;
            }
            var newName = $"{MachineConfiguration.Cameras.First().CurrentVisionProfile.Name} ({JobVM.CurrentComponentPackage.Name})";
            var newProfile = JsonConvert.DeserializeObject<VisionProfile>(JsonConvert.SerializeObject(MachineConfiguration.Cameras.First().CurrentVisionProfile));
            newProfile.Name = newName;
            newProfile.Id = Guid.NewGuid().ToId();
            JobVM.CurrentComponentPackage.PartInTapeVisionProfile = newProfile;
            Machine.SetVisionProfile(Manufacturing.Models.CameraTypes.Position, VisionProfileSource.ComponentPackage, JobVM.CurrentComponentPackage.Id, newProfile);
            JobVM.SaveComponentPackageCommand.Execute(null);
        }

        private void SetActionResult(InvokeResult result)
        {
            LastActionSuccess = result.Successful;
            LastStatus = result.Successful ? "Success" : result.ErrorMessage;
        }

        private async Task<InvokeResult> RunDryRunActionAsync(Func<Task<InvokeResult>> action)
        {
            var previousMode = Machine.Mode;
            Machine.SetMode(OperatingMode.PlacingParts);
            try
            {
                var result = await action();
                SetActionResult(result);
                return result;
            }
            catch (Exception ex)
            {
                var result = InvokeResult.FromError(ex.Message);
                SetActionResult(result);
                return result;
            }
            finally { Machine.SetMode(previousMode); }
        }

        public Task<InvokeResult> CheckPartPresent() => RunDryRunActionAsync(
            () => VacuumViewModel.CheckPartPresent(JobVM.CurrentComponent, 1000, JobVM.CurrentComponentPackage.PresenseVacuumOverride));

        public Task<InvokeResult> CheckNoPartPresent() => RunDryRunActionAsync(
            () => VacuumViewModel.CheckNoPartPresent(JobVM.CurrentComponent, 1000));

        public string _lastStatus;
        public string LastStatus
        {
            get => _lastStatus;
            set => Set(ref _lastStatus, value);
        }

        bool _lastActionSuccess;
        public bool LastActionSuccess
        {
            get => _lastActionSuccess;
            set => Set(ref _lastActionSuccess, value);
        }
        
        public Task<InvokeResult> PickPart() => RunDryRunActionAsync(async () =>
        {
            var result = ResolveFeeder();
            return result.Successful ? await ActiveFeederViewModel.PickPartAsync(JobVM.CurrentComponent) : result;
        });

        public async void CenterInspectedPart()
        {
            var result = await PartInspectionVM.CenterPartAsync(JobVM.CurrentComponent, JobVM.Placement);
            if(result.Successful)
            {
                Machine.AddStatusMessage(StatusMessageTypes.Info, $"Found center for {JobVM.Placement.Name} ");
                MessageText = "Centered Part!!";
            }
        }

        public Task<InvokeResult> InspectPart() => RunDryRunActionAsync(
            () => PartInspectionVM.InspectAsync(JobVM.CurrentComponent));

        public Task<InvokeResult> RecyclePart() => RunDryRunActionAsync(async () =>
        {
            var result = ResolveFeeder();
            return result.Successful ? await ActiveFeederViewModel.RecyclePartAsync(JobVM.CurrentComponent) : result;
        });

        public RelayCommand PickPartCommand { get; }
        public RelayCommand InspectPartCommand { get; }
        public RelayCommand RecyclePartCommand { get; }
        public RelayCommand InspectPartOnBoardCommand { get; }
        public RelayCommand CenterInspectedPartCommand { get; }
        public RelayCommand PickPartFromBoardCommand { get; }
        public RelayCommand PlacePartCommand { get; }
        public RelayCommand RotatePartCommand { get; }
        public RelayCommand RotateBackPartCommand { get; }

        public RelayCommand CheckPartPresentCommand { get; }
        public RelayCommand CheckNoPartPresentCommand { get; }

        public RelayCommand NextPartCommand { get; }

        public RelayCommand ClonePartInTapeVisionProfileCommand { get; }
        public RelayCommand ClonePartOnBoardVisionProfileCommand { get; }
        public RelayCommand ClonePartInspectionVisionProfileCommand { get;  }
    }
}
