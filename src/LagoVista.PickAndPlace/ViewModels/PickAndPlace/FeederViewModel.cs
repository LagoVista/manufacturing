// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: ef9580a253fa073f45ce168a7335e1e19169335a3cdb353ffbd659749a36f4b4
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Client.Core;
using LagoVista.Core.Commanding;
using LagoVista.Core.Models;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.ViewModels.Machine;
using LagoVista.PickAndPlace.ViewModels.Vision;
using RingCentral;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.ViewModels.PickAndPlace
{
    public abstract partial class FeederViewModel : MachineViewModelBase, IFeederViewModel, IRectangleLocatedHandler
    {

        private enum PickStates
        {
            Idle,
            Picked,
            Inspecting,
            TrialPlaced,
        }

        protected Point2D<double> _feederOffset;

        private PickStates _pickStates = PickStates.Idle;
        protected ManualResetEventSlim _waitForCenter;
        protected readonly ILocatorViewModel _locatorViewModel;
        private readonly IRestClient _restClient;
        private readonly IMachineUtilitiesViewModel _machineUtilitiesViewModel;

        protected FeederViewModel(IMachineRepo machineRepo, IRestClient resteClient, ILocatorViewModel locatorViewModel, IMachineUtilitiesViewModel machineUtilitiesViewModel, IVacuumViewModel vacuumViewModel) : base(machineRepo)
        {
            _restClient = resteClient ?? throw new ArgumentNullException(nameof(resteClient));
            _machineUtilitiesViewModel = machineUtilitiesViewModel ?? throw new ArgumentNullException(nameof(machineUtilitiesViewModel));
            _locatorViewModel = locatorViewModel ?? throw new ArgumentNullException(nameof(locatorViewModel));
            _manualVacuumViewModel = vacuumViewModel ?? throw new ArgumentNullException(nameof(vacuumViewModel));
            InitializeManualCommands();
            PickCurrentPartCommand = CreatedMachineConnectedCommand(async () => await PickCurrentPartAsync(), () => CurrentComponent != null);
            RecycleCurrentPartCommand = CreatedMachineConnectedCommand(async () => await RecycleCurrentPartAsync(), () => CurrentComponent != null);
            InspectCurrentPartCommand = CreatedMachineConnectedCommand(async () => await InspectCurrentPartAsync(), () => CurrentComponent != null);
            SaveComponentPackageCommand = CreateCommand(SaveComponentPackage, () => CurrentComponentPackage != null);
            ShowComponentDetailCommand = CreateCommand(ShowComponentDetail, () => CurrentComponent != null);
            ShowComponentPackageDetailCommand = CreateCommand(ShowComponentPackageDetail, () => CurrentComponent != null && CurrentComponent?.ComponentPackage != null);
            ShowDataSheetCommand = CreateCommand(ShowDataSheeet, () => CurrentComponent != null && !String.IsNullOrEmpty(CurrentComponent.DataSheet));
            NextPartCommand = CreatedMachineConnectedCommand(async () => await NextPartAsync());
            CenterOnPartCommand = CreatedMachineConnectedCommand(async () => await CenterOnPartAsync(CurrentComponent), () => CurrentComponent != null);
        }

        public override async Task InitAsync()
        {
            var componentCategories = await _restClient.GetListResponseAsync<EntityBase>("/api/categories/component");
            if (componentCategories.Successful)
            {
                ComponentCategories = new ObservableCollection<EntityHeader>(componentCategories.Model.Select(c => EntityHeader.Create(c.Id, c.Key, c.Name)));
                ComponentCategories.Insert(0, new EntityHeader() { Id = StringExtensions.NotSelectedId, Key = StringExtensions.NotSelectedId, Text = "-select component category-" });
                Components = new ObservableCollection<ComponentSummary>();
                Components.Insert(0, new ComponentSummary() { Id = StringExtensions.NotSelectedId, Key = StringExtensions.NotSelectedId, Name = "-select component category first-" });
                SelectedCategoryKey = StringExtensions.NotSelectedId;
                SelectedComponentSummaryId = StringExtensions.NotSelectedId;
            }
            else
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, componentCategories.ErrorMessage);
            }

            await base.InitAsync();
        }

        public void ShowComponentPackageDetail()
        {
            if (CurrentComponent == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "No current component.");
                return;
            }

            if (CurrentComponent.ComponentPackage == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "No component does not have package assigned.");
                return;
            }

            var url = $"https://www.nuviot.com/mfg/package/{CurrentComponent.ComponentPackage.Id}";
            System.Diagnostics.Process.Start(new ProcessStartInfo
            {
                FileName = url as string,
                UseShellExecute = true
            });
        }

        public void ShowDataSheeet()
        {
            if (CurrentComponent == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "No current component.");
                return;
            }

            if (String.IsNullOrEmpty(CurrentComponent.DataSheet))
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "Data sheet not available");
            }

            System.Diagnostics.Process.Start(new ProcessStartInfo
            {
                FileName = CurrentComponent.DataSheet,
                UseShellExecute = true
            });
        }

        public void ShowComponentDetail()
        {
            if (CurrentComponent != null)
            {
                var url = $"https://www.nuviot.com/mfg/component/{CurrentComponent.Id}";
                System.Diagnostics.Process.Start(new ProcessStartInfo
                {
                    FileName = url as string,
                    UseShellExecute = true
                });
            }
        }

        async void SaveComponentPackage()
        {
            var result = await _restClient.PutAsync("/api/mfg/component/package", CurrentComponentPackage);
            if (!result.Successful)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, $"Could not save component package: {result.ErrorMessage}");
            }
        }

        public Task<InvokeResult> PickCurrentPartAsync(PickAndPlaceJobPlacement placement = null)
            => ManualSourceLocked
                ? Task.FromResult(InvokeResult.FromError("Finish the supervised manual pickup first."))
                : PickCoreAsync(placement);

        private async Task<InvokeResult> PickCoreAsync(PickAndPlaceJobPlacement placement, ManualPickup source = null)
        {
            var fullSW = Stopwatch.StartNew();
            var sw = Stopwatch.StartNew();
            Machine.DebugWriteLine("---------------------------");
            Machine.DebugWriteLine("[PickCurrentPartAsync]");

            if (CurrentComponent == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "No current part selected, can not pick.");
                _pickStates = PickStates.Idle;

                Machine.DebugWriteLine("[Failed] - No Current Component");
                Machine.DebugWriteLine("---------------------------");
                return InvokeResult.FromError("No current part selected, can not pick.");
            }

            if (CurrentComponentPackage == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "Current part does not have a package, can not place.");
                _pickStates = PickStates.Idle;

                Machine.DebugWriteLine("[Failed] - No Current Component Package");
                Machine.DebugWriteLine("---------------------------");
                return InvokeResult.FromError("Current part does not have a package, can not place.");
            }

            var currentLocation = source?.Pocket ?? CurrentPartLocation;
            if (currentLocation == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "Could not identify location of current part.");
                _pickStates = PickStates.Idle;


                Machine.DebugWriteLine("[Failed] - No Current Location");
                Machine.DebugWriteLine("---------------------------");

                return InvokeResult.FromError("Could not identify location of current part.");
            }

            var toolHead = source?.Head ?? FindCompatibleHead();
            if (toolHead == null)
                return InvokeResult.FromError("No tool head with the required nozzle is available.");
            var pickHeight=source?.Height??ResolvePickHeight(toolHead);
            if(!pickHeight.HasValue)
                return InvokeResult.FromError("No pick height configured for feeder or selected tool head.");

            Machine.SendSafeMoveHeight();
            var idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.DebugWriteLine($"[PickCurrentPartAsync] - Safe Move Height {sw.Elapsed.TotalMilliseconds}");
            sw.Restart();

            await Machine.MoveToToolHeadAsync(toolHead);
            if (Machine.CurrentMachineToolHead != toolHead)
                return InvokeResult.FromError("Could not select the required tool head.");

            Machine.DebugWriteLine($"[PickCurrentPartAsync] - Set Tool Head {sw.Elapsed.TotalMilliseconds}");
            sw.Restart();

            Machine.ClearToolHeadAngle();
           
            if (placement != null)
                placement.State = EntityHeader<PnPStates>.Create(PnPStates.SetToolHead); 

            var location = source?.Target ?? (currentLocation + CurrentComponentPackage.PickOffset);
            Machine.SendCommand(location.ToGCode());
            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.DebugWriteLine($"[PickCurrentPartAsync] - Moved to Location {sw.Elapsed.TotalMilliseconds}");
            sw.Restart();

            if (source == null && null != _feederOffset && !_feederOffset.IsOrigin())
            {
                Machine.SetRelativeMode();
                Machine.SendCommand(_feederOffset.ToGCode());
                Machine.SetAbsoluteMode();

                idle = await Machine.SpinUntilIdleAsync();
                if (!idle.Successful) return idle;
                Machine.DebugWriteLine($"[PickCurrentPartAsync] - Applied Feeder Offset {sw.Elapsed.TotalMilliseconds}");
                sw.Restart();
            }

            if (placement != null)
                placement.State = EntityHeader<PnPStates>.Create(PnPStates.AtFeeder);

            Machine.SetToolHeadHeight(pickHeight.Value);
            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.DebugWriteLine($"[PickCurrentPartAsync] - Moved to Pick Height {sw.Elapsed.TotalMilliseconds}");
            sw.Restart();

            if (placement != null)
                placement.State = EntityHeader<PnPStates>.Create(PnPStates.AtPickHeight);

            // Capture the exact source before vacuum can possibly hold a part.
            if (source != null) _manualPickup = source;
            Machine.VacuumPump = true;
            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.DebugWriteLine($"[PickCurrentPartAsync] - Turned on vacuum pump {sw.Elapsed.TotalMilliseconds}");
            sw.Restart();

            await Task.Delay(100);
            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.DebugWriteLine($"[PickCurrentPartAsync] - Give a vacuum a little time {sw.Elapsed.TotalMilliseconds}");
            sw.Restart();

            Machine.SendSafeMoveHeight();

            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.DebugWriteLine($"[PickCurrentPartAsync] - Moved to safe move height {sw.Elapsed.TotalMilliseconds}");
            sw.Restart();

            if (placement != null)
                placement.State = EntityHeader<PnPStates>.Create(PnPStates.AtMoveHeight);

            _pickStates = PickStates.Picked;

            Machine.DebugWriteLine($"[PickCurrentPartAsync] - {fullSW.Elapsed.TotalMilliseconds} ms ");
            Machine.DebugWriteLine("---------------------------");


            return InvokeResult.Success;
        }

        public async Task<InvokeResult> InspectCurrentPartAsync()
        {
            if (CurrentComponent == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "No current part selected, can not inspect.");
                return InvokeResult.FromError("No current part selected, can not inspect.");
            }

            if (_pickStates == PickStates.Idle || Machine.CurrentMachineToolHead == null || !Machine.VacuumPump)
                return InvokeResult.FromError("Pick a part explicitly before inspection.");
            if (CurrentComponentPackage == null ||
                !MachineConfiguration.Cameras.Any(c => c.CameraType.Value == CameraTypes.PartInspection))
                return InvokeResult.FromError("Part inspection camera and component package are required.");

            if (_pickStates == PickStates.Picked)
            {
                Machine.SendSafeMoveHeight();
                var idle = await Machine.SpinUntilIdleAsync();
                if (!idle.Successful) return idle;
                await Machine.GoToPartInspectionCameraAsync();
                if(!CurrentComponentPackage.PickOffset.IsOrigin())
                {
                    Machine.SetRelativeMode();
                    Machine.SendCommand(CurrentComponentPackage.PickOffset.ToGCode());
                    Machine.SetAbsoluteMode();
                }
                idle = await Machine.SpinUntilIdleAsync();
                if (!idle.Successful) return idle;
                _pickStates = PickStates.Inspecting;
            }

            if (CurrentComponentPackage!.PartInspectionVisionProfile != null)
                Machine.SetVisionProfile(CameraTypes.PartInspection, VisionProfileSource.ComponentPackage, CurrentComponentPackage.Id, CurrentComponentPackage!.PartInspectionVisionProfile);
            else
                Machine.SetVisionProfile(CameraTypes.PartInspection, VisionProfile.VisionProfile_PartInspection);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> InspectPartAsync(Component component)
        {
            CurrentComponent = component;
            return await InspectCurrentPartAsync();
        }

        public async Task<InvokeResult> PickPartAsync(Component component)
        {
            CurrentComponent = component;
            return await PickCurrentPartAsync();
        }

        public async Task<InvokeResult> RecyclePartAsync(Component component)
        {
            CurrentComponent = component;
            return await RecycleCurrentPartAsync();
        }

        public Task<InvokeResult> RecycleCurrentPartAsync()
            => ManualSourceLocked
                ? Task.FromResult(InvokeResult.FromError("Use the manual panel to return its held component."))
                : RecycleCoreAsync();

        private async Task<InvokeResult> RecycleCoreAsync(ManualPickup source = null)
        {
            if (CurrentComponent == null || CurrentComponentPackage == null ||
                Machine.CurrentMachineToolHead == null || !Machine.VacuumPump)
                return InvokeResult.FromError("A selected component and a held part are required for return.");

            var point = source?.Target;
            if (point == null)
            {
                var pocket = CurrentPartLocation;
                if (pocket == null)
                    return InvokeResult.FromError("Could not resolve return pocket.");
                point = pocket + CurrentComponentPackage.PickOffset;
            }
            var height = source?.Height ?? ResolvePickHeight(Machine.CurrentMachineToolHead);
            if (!height.HasValue)
                return InvokeResult.FromError("No pick height configured for return.");

            var beforePick = await _machineUtilitiesViewModel.ReadVacuumAsync();
            Machine.SendSafeMoveHeight();
            var idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;

            // Manual pickup starts at zero; put the part back in that orientation.
            if (source != null) Machine.RotateToolHeadAngleAbsolute(0);
            Machine.SendCommand(point.ToGCode());
            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.SetToolHeadHeight(height.Value);
            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;

            Machine.VacuumPump = false;
            if (source != null) source.ReleaseCommanded = true;
            Machine.Dwell(100);
            Machine.SendSafeMoveHeight();
            await Task.Delay(250);
            idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;

            var afterPick = await _machineUtilitiesViewModel.ReadVacuumAsync();
            _pickStates = PickStates.Idle;
            StatusMessage = $"Part returned - Vacuum Before: {beforePick} Vacuum After: {afterPick}";

            // Keep the selected head available for the explicit release check.
            if (source == null)
                await Machine.MoveToCameraAsync();

            return InvokeResult.Success;
        }

        public async void LoadComponent(string componentId)
        {
            if (!componentId.HasValidId())
            {
                CurrentComponent = null;
                SelectedCategoryKey = StringExtensions.NotSelectedId;
            }
            else
            {

                var result = await _restClient.GetAsync<DetailResponse<Manufacturing.Models.Component>>($"/api/mfg/component/{componentId}?loadcomponent=true");
                if (result.Successful)
                {
                    if (result.Result.Successful)
                    {
                        CurrentComponent = result.Result.Model;

                        if (CurrentComponent.ComponentType.Key != _selectedCategoryKey)
                        {
                            _selectedCategoryKey = CurrentComponent.ComponentType.Key;
                            LoadComponentsByCategory(_selectedCategoryKey);
                            RaisePropertyChanged(nameof(SelectedCategoryKey));
                        }

                        _selectedComponentSummaryId = componentId;
                        RaisePropertyChanged(SelectedComponentSummaryId);
                    }
                }
                else
                    Machine.AddStatusMessage(StatusMessageTypes.FatalError, result.ErrorMessage);
            }
        }

        public async Task LoadComponentsByCategoryAsync(string categoryKey)
        {
            var components = await _restClient.GetListResponseAsync<ComponentSummary>($"/api/mfg/components?componentType={categoryKey}");
            Components = new ObservableCollection<ComponentSummary>(components.Model);
            Components.Insert(0, new ComponentSummary() { Id = StringExtensions.NotSelectedId, Name = "-select component-" });
            SelectedComponentSummaryId = StringExtensions.NotSelectedId;
        }

        public async void LoadComponentsByCategory(string categoryKey)
        {
            await LoadComponentsByCategoryAsync(categoryKey);
        }

        public async Task<InvokeResult> MoveToPartInFeederAsync()
        {
            if (ManualSourceLocked) return InvokeResult.FromError("Finish the supervised manual pickup first.");
            _feederOffset = new Point2D<double>();
            if (CurrentComponent == null || CurrentComponentPackage == null)
                return InvokeResult.FromError("Select a component and package before moving to the feeder.");

            var currentLocation = CurrentPartLocation;
            if (currentLocation == null)
                return InvokeResult.FromError("Could not resolve the current feeder pocket.");

            return await MoveToPocketCoreAsync(currentLocation + CurrentComponentPackage.PickOffset);
        }

        private async Task<InvokeResult> MoveToPocketCoreAsync(Point2D<double> location)
        {
            Machine.SendSafeMoveHeight();
            var idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            Machine.SendCommand(location.ToGCode());
            return await Machine.SpinUntilIdleAsync();
        }

        public Task<InvokeResult> SetVisionProfile()
        {
            if (CurrentComponent.PartInTapeVisionProfile != null)
            {
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfileSource.Component, CurrentComponent.Id, CurrentComponent.PartInTapeVisionProfile);
            }
            else if (CurrentComponentPackage?.PartInTapeVisionProfile != null)
            {
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfileSource.ComponentPackage, CurrentComponentPackage.Id, CurrentComponentPackage.PartInTapeVisionProfile);
            }
            else if (!EntityHeader.IsNullOrEmpty(CurrentComponent.TapeColor))
            {
                switch (CurrentComponent.TapeColor.Value)
                {
                    case TapeColors.Clear: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInClearTape); break;
                    case TapeColors.White: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape); break;
                    case TapeColors.Black: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInBlackTape); break;

                }
            }
            else if (CurrentComponentPackage != null)
            {
                switch (CurrentComponentPackage.TapeColor.Value)
                {
                    case TapeColors.Clear: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInClearTape); break;
                    case TapeColors.White: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape); break;
                    case TapeColors.Black: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInBlackTape); break;

                }
            }
            else
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape);

            return Task.FromResult(InvokeResult.Success);
        }

        public Task<InvokeResult> MoveToPartInFeederAsync(Component component)
        {
            if (CurrentComponent != component)
                CurrentComponent = component;

            return MoveToPartInFeederAsync();
        }
        
        public virtual Task<InvokeResult> CenterOnPartAsync(Component component)
        {
            return Task.FromResult(InvokeResult.Success);
        }

        public virtual Task<InvokeResult> CenterOnPartAsync()
        {
            return Task.FromResult(InvokeResult.Success);
        }


        ObservableCollection<EntityHeader> _componentCategories;
        public ObservableCollection<EntityHeader> ComponentCategories
        {
            get => _componentCategories;
            set => Set(ref _componentCategories, value);
        }

        string _selectedCategoryKey = StringExtensions.NotSelectedId;
        public string SelectedCategoryKey
        {
            get => _selectedCategoryKey;
            set
            {
                if (_selectedCategoryKey != value)
                {
                    _selectedCategoryKey = value;
                    if (_selectedCategoryKey.HasValidId())
                    {
                        LoadComponentsByCategory(value);
                    }
                    else
                    {
                        value = StringExtensions.NotSelectedId;
                        Components = new ObservableCollection<ComponentSummary>();
                        Components.Insert(0, new ComponentSummary() { Id = StringExtensions.NotSelectedId, Name = "-select component category first-" });
                        SelectedComponentSummaryId = StringExtensions.NotSelectedId;
                    }
                }
            }
        }

        string _selectedComponentSummaryId = StringExtensions.NotSelectedId;
        public string SelectedComponentSummaryId
        {
            get => _selectedComponentSummaryId;
            set
            {
                if (value != _selectedComponentSummaryId)
                {
                    Set(ref _selectedComponentSummaryId, value);
                    if (value.HasValidId())
                        LoadComponent(_selectedComponentSummaryId);
                }
            }
        }

        ObservableCollection<ComponentSummary> _components;
        public ObservableCollection<ComponentSummary> Components
        {
            get => _components;
            set => Set(ref _components, value);
        }


        Component _currentComponent;
        public Component CurrentComponent
        {
            get => _currentComponent;
            set
            {
                if (ManualSourceLocked) return;
                if (_currentComponent?.Id != value?.Id)
                {
                    _currentComponent = value;
                    if(value != null)
                    {
                        _selectedComponentSummaryId = value.Id;
                        RaisePropertyChanged(SelectedComponentSummaryId);
                        CurrentComponentPackage = CurrentComponent.ComponentPackage?.Value;
                        _currentComponent = value;
                    }

                    else CurrentComponentPackage = null;
                    RaisePropertyChanged(nameof(CurrentComponent));
                    RaiseCanExecuteChanged();
                }

            }
        }

        ComponentPackage _currentComponentPackage;
        public ComponentPackage CurrentComponentPackage
        {
            get => _currentComponentPackage;
            set
            {
                if (!ManualSourceLocked)
                {
                    Set(ref _currentComponentPackage, value);
                    RaisePropertyChanged(nameof(ManualHead));
                    RaisePropertyChanged(nameof(ManualNozzle));
                    RaisePropertyChanged(nameof(ManualPickHeight));
                }
            }
        }


        protected EntityHeader<TapeSizes> _tapeSize;
        public EntityHeader<TapeSizes> TapeSize
        {
            get => (CurrentComponentPackage != null) ? CurrentComponentPackage.TapeSize : EntityHeader<TapeSizes>.Create(TapeSizes.EightMM);
        }

        protected EntityHeader<TapePitches> _tapePitch;
        public EntityHeader<TapePitches> TapePitch
        {
            get
            {
                return (CurrentComponentPackage != null) ? CurrentComponentPackage.TapePitch : EntityHeader<TapePitches>.Create(TapePitches.EightMM);
            }
        }


        private bool _useCalculted;
        public bool UseCalculated
        {
            get => _useCalculted;
            set => Set(ref _useCalculted, value);
        }

        public abstract int AvailableParts { get; }

        public abstract Task<InvokeResult> NextPartAsync();

        public void RectangleLocated(MVLocatedRectangle rectangleLocated)
        {
            if (rectangleLocated.Centered)
            {
                if (rectangleLocated.Stabilized)
                {
                    _locatorViewModel.UnregisterRectangleLocatedHandler(this);
                    _waitForCenter.Set();
                }
            }
            else
            {
                if (rectangleLocated.Stabilized)
                {
                    Machine.SetRelativeMode();
                    var offset = new Point2D<double>(rectangleLocated.OffsetMM.X * 0.8, rectangleLocated.OffsetMM.Y * 0.75);
                    _feederOffset -= offset;
                    Machine.SendCommand($"G0  X{-offset.X},Y{-offset.Y}");
                    Machine.SetAbsoluteMode();
                    rectangleLocated.Reset();
                }
            }
        }

        protected virtual void SetTapeHoleProfile()
        {
            if (CurrentComponent == null)
            {
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape);
            }
            else if (!EntityHeader.IsNullOrEmpty(CurrentComponent.TapeColor))
            {
                switch (CurrentComponent.TapeColor.Value)
                {
                    case TapeColors.Clear: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_TapeHoleClearTape); break;
                    case TapeColors.White: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_TapeHoleWhiteTape); break;
                    case TapeColors.Black: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_TapeHoleBlackTape); break;

                }
            }
            else if (CurrentComponentPackage != null)
            {
                switch (CurrentComponentPackage.TapeColor.Value)
                {
                    case TapeColors.Clear: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_TapeHoleClearTape); break;
                    case TapeColors.White: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_TapeHoleWhiteTape); break;
                    case TapeColors.Black: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_TapeHoleBlackTape); break;

                }
            }
            else
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape);
        }

        protected void SetPartInTapeHoleProfile()
        {

            if (CurrentComponent == null)
            {
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape);
            }
            else if(CurrentComponent.PartInTapeVisionProfile != null)
            {
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfileSource.Component, CurrentComponent.Id, CurrentComponent.PartInTapeVisionProfile);
            }
            else if (CurrentComponentPackage?.PartInTapeVisionProfile != null) {
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfileSource.Component, CurrentComponentPackage.Id, CurrentComponentPackage.PartInTapeVisionProfile);
            }
            else if (!EntityHeader.IsNullOrEmpty(CurrentComponent.TapeColor))
            {
                switch (CurrentComponent.TapeColor.Value)
                {
                    case TapeColors.Clear: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInClearTape); break;
                    case TapeColors.White: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape); break;
                    case TapeColors.Black: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInBlackTape); break;

                }
            }
            else if (CurrentComponentPackage != null)
            {
                switch (CurrentComponentPackage.TapeColor.Value)
                {
                    case TapeColors.Clear: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInClearTape); break;
                    case TapeColors.White: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape); break;
                    case TapeColors.Black: Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInBlackTape); break;

                }
            }
            else
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape);
        }

        public void RectangleLocatorTimeout()
        {
            _locatorViewModel.UnregisterRectangleLocatedHandler(this);
        }

        public void RectangleLocatorAborted()
        {
            _locatorViewModel.UnregisterRectangleLocatedHandler(this);
        }

        public RelayCommand PickCurrentPartCommand { get; }

        public RelayCommand InspectCurrentPartCommand { get; }

        public RelayCommand RecycleCurrentPartCommand { get; }
        public RelayCommand SaveComponentPackageCommand { get; }

        public RelayCommand ShowDataSheetCommand { get; }
        public RelayCommand ShowComponentDetailCommand { get; }
        public RelayCommand ShowComponentPackageDetailCommand { get; }

        public RelayCommand NextPartCommand { get; }

        public RelayCommand CenterOnPartCommand { get; }

        public abstract Point2D<double> CurrentPartLocation { get; }

        public abstract double? PickHeight { get; }

        string _statusMessage;
        public string StatusMessage
        {
            get => _statusMessage;
            set => Set(ref _statusMessage, value);
        }
    }
}
