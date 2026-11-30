// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 0db35afca4dfeee31ff2f116484fa37322d007b66151e1e1999b79a7589c4323
// IndexVersion: 2
// --- END CODE INDEX META ---
using Emgu.CV.DepthAI;
using Emgu.CV.Stitching;
using Emgu.CV.XImgproc;
using LagoVista.Client.Core;
using LagoVista.Core.Commanding;
using LagoVista.Core.Models;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.ViewModels.Vision;
using RingCentral;
using SixLabors.ImageSharp.Formats.Bmp;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static QRCoder.PayloadGenerator;

namespace LagoVista.PickAndPlace.ViewModels.PickAndPlace
{
    public class AutoFeederViewModel : FeederViewModel, IAutoFeederViewModel
    {

        private bool _isEding = false;
        private readonly IRestClient _restClient;
        ObservableCollection<AutoFeeder> _autoFeeders;

        public AutoFeederViewModel(IMachineRepo machineRepo, IPhotonFeederViewModel photonFeederViewModel, ILocatorViewModel locatorViewModel, IRestClient restClient, IMachineUtilitiesViewModel machineUtilitiesViewModel, IVacuumViewModel vacuumViewModel) : base(machineRepo, restClient, locatorViewModel, machineUtilitiesViewModel, vacuumViewModel)
        {
            _restClient = restClient ?? throw new ArgumentNullException(nameof(restClient));
            PhotonFeederViewModel = photonFeederViewModel ?? throw new ArgumentNullException(nameof(photonFeederViewModel));
            PhotonFeederViewModel.PropertyChanged += PhotonFeederViewModel_PropertyChanged;
            PropertyChanged += (_, e) =>
            {
                if(e.PropertyName==nameof(CurrentComponent) || e.PropertyName==nameof(CurrentComponentPackage))
                    ClearPresenceDisplay(clearReferences:true);
                else if(e.PropertyName==nameof(ManualSourceLocked) && ManualSourceLocked)
                    ClearPresenceDisplay();
            };

            CreateAutoFeederFromTemplateCommand = CreateCommand(CreateAutoFeederFromTemplateAsync, () => !string.IsNullOrEmpty(SelectedTemplateId));
            SetFeederFiducialLocationCommand = CreatedMachineConnectedSettingsCommand(async () => await CalibrateFeederPlacementAsync(), CanCalibratePlacement);
            SetPartPickLocationCommand = CreatedMachineConnectedSettingsCommand(SetPickLocationCommand, () => Current != null && !_placementRunning && !_saving);

            GoToFiducialCommand = CreatedMachineConnectedCommand(GoToFeederFiducial, () => ValidCurrent && !_placementRunning && !_saving);
            GoToRailReferenceCommand = CreateCommand(async () => await NavigateGeometryAsync(GeometryTarget.RailReference), CanNavigateGeometry);
            GoToSlotOriginCommand = CreateCommand(async () => await NavigateGeometryAsync(GeometryTarget.SlotOrigin), CanNavigateGeometry);
            GoToCalculatedFiducialCommand = CreateCommand(async () => await NavigateGeometryAsync(GeometryTarget.Fiducial), CanNavigateGeometry);
            GoToCalculatedPickupCommand = CreateCommand(async () => await NavigateGeometryAsync(GeometryTarget.Pickup), CanNavigateGeometry);
            RefreshGeometryCommand = CreateCommand(async () => await LoadNominalGeometryAsync(Current, true), () => !PlacementBusy);
            PreviewGeometryCommand = CreateCommand(async () => await PreviewGeometryAsync(), CanNavigateGeometry);
            InspectTapeHoleCommand = CreateCommand(async () => await InspectTapeHoleAsync(), CanNavigateGeometry);
            GoToTapeHoleCommand = CreateCommand(async () => await NavigateGeometryAsync(GeometryTarget.TapeHole), CanNavigateGeometry);
            CenterTapeHoleCommand = CreateCommand(async () => await MeasureTapeHoleAsync(true), CanNavigateGeometry);
            CalculatePickupCommand = CreateCommand(async () => await MeasureTapeHoleAsync(false), CanNavigateGeometry);
            GoToProposedPickupCommand = CreateCommand(async () => await NavigateGeometryAsync(GeometryTarget.ProposedPickup), () => CanNavigateGeometry() && ProposedPickupValid());
            CenterPocketCommand = CreateCommand(async () => await CenterPocketAsync(), () => CanNavigateGeometry() && ProposedPickupValid());
            CalibratePickupCommand = CreateCommand(async () => { await CalibratePickupAsync(); }, () => CanNavigateGeometry() && !UseCalculatedGeometry && !HasPlacementCandidate);
            CalibrateFeederCommand = CreateCommand(async () =>
            {
                if(SessionOnlyCalibration) await CalibratePickupAsync(sessionOnly:true);
                else await CalibrateFeederV1Async();
            }, () => !UseCalculatedGeometry && !HasPlacementCandidate &&
                (SessionOnlyCalibration ? CanNavigateGeometry() : CanCalibratePlacement()));
            ValidateFeederCommand = CreateCommand(async () => await ValidateFeederV1Async(sessionOnly:SessionOnlyCalibration), () => CanNavigateGeometry() && !UseCalculatedGeometry && !HasPlacementCandidate);
            TeachOccupiedCommand = CreateCommand(async () => await ValidateFeederV1Async(true,SessionOnlyCalibration), () => (SessionOnlyCalibration ? CanNavigateGeometry() : CanCalibratePlacement()) && !UseCalculatedGeometry && !HasPlacementCandidate);
            TeachEmptyCommand = CreateCommand(async () => await ValidateFeederV1Async(false,SessionOnlyCalibration), () => (SessionOnlyCalibration ? CanNavigateGeometry() : CanCalibratePlacement()) && !UseCalculatedGeometry && !HasPlacementCandidate);
            TurnOffPreviewLightCommand = CreatedMachineConnectedCommand(() => Machine.TopLightOn = false, () => !PlacementBusy);
            GoToPickLocationCommand = CreatedMachineConnectedCommand(GoToPickLocation, () => Current != null && !_placementRunning && !_saving);

            InitializeFeederCommand = CreatedMachineConnectedCommand(async () => await TestConfiguredAsync(null), () => CanTestConfigured() && !ConfiguredFeedUncertain);
            RecoverFeedCommand = CreatedMachineConnectedCommand(async () => await RecoverConfiguredFeedAsync(), () => CanTestConfigured() && ConfiguredFeedUncertain);
            AdvanceFeedCommand = CreatedMachineConnectedCommand(async () => await TestConfiguredAsync(true), CanMoveConfigured);
            RetractFeedCommand = CreatedMachineConnectedCommand(async () => await TestConfiguredAsync(false), CanMoveConfigured);
            ForwardPocketCommand = CreatedMachineConnectedCommand(async () => await TestConfiguredAsync(true, onePocket:true), CanMovePocket);
            BackPocketCommand = CreatedMachineConnectedCommand(async () => await TestConfiguredAsync(false, onePocket:true), CanMovePocket);

            AddCommand = CreateCommand(Add, () => MachineRepo.HasValidMachine && SelectedTemplateId.HasValidId() && CurrentPhotonFeeder != null);
            SaveCommand = CreateCommand(Save, () => Current != null && !_placementRunning && !_saving);
            SavePlacementCommand = CreateCommand(async () => await SaveCoreAsync(true), () => HasPlacementCandidate && !PlacementBusy);
            SaveRailReferenceCommand = CreateCommand(async () => await SaveRailReferenceAsync(), () => HasRailReferenceCandidate && !PlacementBusy);
            CancelCommand = CreateCommand(Cancel, () => Current != null && !_placementRunning && !_saving);
            ReloadFeederCommand = CreateCommand(ReloadFeeder, () => Current != null && !_placementRunning && !_saving);
        }

        protected async override void OnMachineConnected()
        {
            base.OnMachineConnected();

            if (_autoFeeders == null) return;
            foreach(var feeder in _autoFeeders.ToArray())
            {
                if (Machine == null || !Machine.Connected) break;
                if (feeder.Slot < 1 || feeder.Slot > 254) continue;
                var result = await PhotonFeederViewModel.InitializeFeederAsync((byte)feeder.Slot, feeder.FeederId);
                if (result.Successful)
                    Machine.AddStatusMessage(StatusMessageTypes.Info, $"Initialized feeder {feeder.Name}");
            }
        }

        private void PhotonFeederViewModel_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if(e.PropertyName==nameof(IPhotonFeederViewModel.IsBusBusy) && PhotonFeederViewModel.IsBusBusy)
            {
                _validatedManualGeometry=null;
                ClearPresenceDisplay();
            }
            RaisePropertyChanged(nameof(ConfiguredFeedUncertain));
            RaisePropertyChanged(nameof(ConfiguredFeederStatus));
            RaiseCanExecuteChanged();
            if(e.PropertyName == nameof(IPhotonFeederViewModel.SelectedPhotonFeeder))
            {
                CurrentPhotonFeeder = PhotonFeederViewModel.SelectedPhotonFeeder;
                RaiseCanExecuteChanged();
            }
        }       

        private async void Add()
        {
            if(PhotonFeederViewModel.SelectedPhotonFeeder == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, $"Please select a feeder before attempting to add it.");
                return;
            }

            var feederId = PhotonFeederViewModel.SelectedPhotonFeeder.Address;
            var slot = PhotonFeederViewModel.SelectedPhotonFeeder.Slot;

            var existingFeeder = _autoFeeders.FirstOrDefault(fdr => fdr.FeederId == feederId);
            if(existingFeeder != null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, $"A feeder with that ID alread exists {existingFeeder.Name}.");
                return;
            }

            var rail = MachineConfiguration.FeederRails.FirstOrDefault(fdr => slot >= fdr.SlotStartIndex && slot < (fdr.SlotStartIndex + fdr.NumberSlots));

            if (rail == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, $"Invalid slot index {slot}");
                return;
            }

            var result = await _restClient.GetAsync<DetailResponse<AutoFeeder>>($"/api/mfg/autofeeder/template/{SelectedTemplateId}/factory");
           
            if (result.Successful)
            {
                Current = result.Result.Model;
                Current.FeederId = feederId;
                Current.Rotation = rail.Rotation;
                Current.Slot = slot;
                Current.Key = $"addr{feederId.ToLower()}";
                Current.Machine = MachineConfiguration.ToEntityHeader();
                _isEding = false;
            }
            else
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, result.ErrorMessage);
            }
        }

        public override async Task<InvokeResult> CenterOnPartAsync()
        {
            if (CurrentComponent == null)
            {
                return InvokeResult.FromError("Could not center on part.");
            }

            lock (this)
            {
                if (_waitForCenter != null)
                {
                    return InvokeResult.FromError("Already attempting to center part.");
                }

                _waitForCenter = new ManualResetEventSlim(false);
            }

            _feederOffset = new Point2D<double>();
            
            var toolHead = Machine.CurrentMachineToolHead;
            await Machine.MoveToCameraAsync();

            if (CurrentComponent.ComponentPackage.Value.PartInspectionVisionProfile != null)
                Machine.SetVisionProfile(CameraTypes.PartInspection, VisionProfileSource.ComponentPackage, CurrentComponent.ComponentPackage.Id,
                    CurrentComponent.ComponentPackage.Value.PartInspectionVisionProfile);
            else
                Machine.SetVisionProfile(CameraTypes.PartInspection, VisionProfile.VisionProfile_PartInClearTape);

            _locatorViewModel.RegisterRectangleLocatedHandler(this);

            var success = false;

            await Task.Run(() =>
            {
                var attemptCount = 0;
                while (!_waitForCenter.IsSet && ++attemptCount < 200)
                    _waitForCenter.Wait(25);
                
                success = _waitForCenter.IsSet;
                _waitForCenter.Dispose();
                _waitForCenter = null;
            });

            _locatorViewModel.UnregisterRectangleLocatedHandler(this);

            if (toolHead != null)
                await Machine.MoveToToolHeadAsync(toolHead);

            if (success)
            {
                Machine.AddStatusMessage(StatusMessageTypes.Info, $"Centered on part in feeder for {CurrentComponent.Name}.");
                return InvokeResult.Success;
            }
            else
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, $"Could not center on part in feeder for {CurrentComponent.Name}.");
                return InvokeResult.FromError($"Could not center on part in feeder for {CurrentComponent.Name}.");
            }
        }

        public override Task<InvokeResult> CenterOnPartAsync(Component component)
        {
            CurrentComponent = component;
            return CenterOnPartAsync();
        }


        private async void ReloadFeeder()
        {
            if (Current == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "Can not reload feeder, no feeder selected.");
            }
            else
            {
                var selected = Current;
                var result = await _restClient.GetAsync<DetailResponse<AutoFeeder>>($"/api/mfg/autofeeder/{selected.Id}");
                if (result.Successful)
                {
                    if (!ReferenceEquals(Current, selected)) return;
                    var index = _autoFeeders.IndexOf(selected);
                    Current = result.Result.Model;
                    if (index >= 0) _autoFeeders[index] = result.Result.Model;
                }
            }
        }

        public override async Task InitAsync()
        {
            await LoadTemplates();
            await base.InitAsync();
        }

        private async Task LoadTemplates()
        {
            var result = await _restClient.GetListResponseAsync<AutoFeederTemplateSummary>("/api/mfg/autofeeder/templates");
            if (result.Successful)
            {
                var feeders = result.Model.ToList();
                feeders.Insert(0, new AutoFeederTemplateSummary() { Id = StringExtensions.NotSelectedId, Name = "-select feeder template-" });
                Templates = new ObservableCollection<AutoFeederTemplateSummary>(feeders);
            }

            SelectedTemplateId = StringExtensions.NotSelectedId;
        }

        protected override void OnMachineDisconnected()
        {
            ClearPlacementCandidate();
            base.OnMachineDisconnected();
        }

        protected async override void MachineChanged(IMachine machine)
        {
            ClearPlacementCandidate();
            if (MachineRepo.HasValidMachine)
            {
                await LoadFeeders();
            }
            NotifyGeometryChanged();
            base.MachineChanged(machine);
        }


        private MachineFeederRail GetRail()
        {
            if (Current == null || MachineConfiguration?.FeederRails == null) return null;
            var rails = MachineConfiguration.FeederRails.Where(rl =>
                rl != null && AutoFeederPlacementMath.ContainsSlot(rl.SlotStartIndex, rl.NumberSlots, Current.Slot)).ToArray();
            return rails.Length == 1 ? rails[0] : null;
        }

        public InvokeResult<Point2D<double>> GetCurrentFeederOrigin()
        {
            if (Current == null) return InvokeResult<Point2D<double>>.FromError("No current auto feeder");

            var rail = GetRail();
            if (rail == null) return InvokeResult<Point2D<double>>.FromError($"Could not find feeder rail for slot ${Current.Slot}.");

            if (rail.Rotation == null || !AutoFeederPlacementMath.TryOrigin(rail.FirstFeederOrigin,
                rail.SlotStartIndex, rail.NumberSlots, Current.Slot, rail.SlotWidth, rail.Rotation.Value, out var origin))
                return InvokeResult<Point2D<double>>.FromError("Invalid rail geometry or unsupported rail rotation.");
            return InvokeResult<Point2D<double>>.Create(origin);
        }

        public InvokeResult<Point2D<double>> FindFeederFiducial()
        {
            var origin = GetCurrentFeederOrigin();
            if (origin.Successful)
            {
                if (!BoardRigidTransform.Valid(Current.FiducialOffset))
                    return InvokeResult<Point2D<double>>.FromError("No valid feeder fiducial offset.");
                var fiducialLocation = origin.Result + Current.FiducialOffset;
                return InvokeResult<Point2D<double>>.Create(fiducialLocation);
            }
            else
                return origin;
        }

        // Geometry diagnostics deliberately use the same production origin and
        // offset functions as calibration/pickup. No motion on selection.
        private enum GeometryTarget { RailReference, SlotOrigin, Fiducial, Pickup, TapeHole, ProposedPickup }

        private static string FormatGeometry(Point2D<double> point) =>
            BoardRigidTransform.Valid(point) ? $"X {point.X:F3}   Y {point.Y:F3}" : "Unavailable";

        private static string FormatGeometry(InvokeResult<Point2D<double>> result) =>
            result.Successful ? FormatGeometry(result.Result) : "Unavailable";

        public string ActiveVisionProfileSummary
        {
            get
            {
                var camera = Machine?.PositionImageCaptureService?.Camera;
                var profile = camera?.CurrentVisionProfile;
                return camera == null || profile == null ? "Position camera/profile unavailable." :
                    $"Active: {profile.Name} ({profile.Key}) | {camera.EffectivePixelsPerMM:F1} px/mm | " +
                    $"Find circles: {profile.FindCircles} | Rectangles: {profile.FindRectangles} | Shape detection: {profile.PerformShapeDetection} | " +
                    $"Threshold: {(profile.AutoThreshold ? "Otsu" : profile.PrimaryThreshold.ToString("F0"))} | " +
                    $"Invert: {profile.Invert} | Search radius: {profile.TargetImageRadius:F2} mm";
            }
        }

        public string GeometryRailSummary
        {
            get
            {
                var rail = GetRail();
                return rail == null ? "No unique configured rail" :
                    $"{rail.Name}  |  {rail.Rotation?.Value.ToString() ?? "Unknown orientation"}  |  {rail.SlotWidth:F3} mm pitch  |  First slot {rail.SlotStartIndex}";
            }
        }
        public string GeometryRailReference => FormatGeometry(GetRail()?.FirstFeederOrigin);
        public string GeometrySlotOrigin => FormatGeometry(GetCurrentFeederOrigin());
        private bool _useCalculatedGeometry;
        private AutoFeederTemplate _nominalTemplate;
        private readonly System.Collections.Generic.Dictionary<string, AutoFeederTemplate> _geometryTemplates =
            new System.Collections.Generic.Dictionary<string, AutoFeederTemplate>();
        private int _templateRequest;
        private string _nominalGeometryStatus = "Select a feeder to load its original template.";
        public string NominalGeometryStatus
        {
            get => _nominalGeometryStatus;
            private set => Set(ref _nominalGeometryStatus, value);
        }
        public bool UseCalculatedGeometry
        {
            get => _useCalculatedGeometry;
            set
            {
                if (PlacementBusy) return;
                Set(ref _useCalculatedGeometry, value);
                ClearPresenceDisplay();
                NotifyGeometryChanged();
            }
        }
        public string GeometryLandmarkLabel => UseCalculatedGeometry ? "Calculated landmark" : "Calibrated landmark";
        public string GeometryPickupLabel => UseCalculatedGeometry ? "Calculated pickup" : "Calibrated pickup";
        public string GeometryFiducial => FormatGeometry(GeometryPoint(GeometryTarget.Fiducial));
        public string GeometryPickup => FormatGeometry(GeometryPoint(GeometryTarget.Pickup));
        public string GeometryTapeHole => FormatGeometry(GeometryPoint(GeometryTarget.TapeHole));
        private bool TryNominalLandmark(out Point2D<double> offset)
        {
            offset = null;
            var rail = GetRail();
            return _nominalTemplate != null && _nominalTemplate.Id == Current?.OriginalTemplate?.Id &&
                Current?.Size != null && rail?.Rotation != null &&
                BoardRigidTransform.Valid(_nominalTemplate.FiducialOffset) &&
                AutoFeederPlacementMath.TryNominalLandmark(Current.Size.Height,
                    _nominalTemplate.FiducialOffset.Y, rail.Rotation.Value, out offset);
        }
        public string NominalFiducialOffset => TryNominalLandmark(out var p) ? FormatGeometry(p) : "Unavailable";
        public string LandmarkCalibrationCorrection => TryNominalLandmark(out var p) &&
            BoardRigidTransform.Valid(Current?.FiducialOffset) ? FormatGeometry(Current.FiducialOffset - p) : "Unavailable";
        public string NominalPickOffset => FormatGeometry(_nominalTemplate?.PickOffset);

        private async Task LoadNominalGeometryAsync(AutoFeeder feeder, bool refresh = false)
        {
            var request = ++_templateRequest;
            _nominalTemplate = null;
            var id = feeder?.OriginalTemplate?.Id;
            NominalGeometryStatus = string.IsNullOrWhiteSpace(id) ? "Original template not assigned." : "Loading nominal template geometry...";
            NotifyGeometryChanged();
            if (!string.IsNullOrWhiteSpace(id))
            {
                try
                {
                    if (refresh || !_geometryTemplates.TryGetValue(id, out var template))
                    {
                        var result = await _restClient.GetAsync<DetailResponse<AutoFeederTemplate>>($"/api/mfg/autofeeder/template/{id}");
                        if (!result.Successful || result.Result?.Model == null)
                            throw new InvalidOperationException("Could not load original feeder template.");
                        template = result.Result.Model;
                        if (template.Id != id) throw new InvalidOperationException("Template identity mismatch.");
                        _geometryTemplates[id] = template;
                    }
                    if (request != _templateRequest || !ReferenceEquals(Current, feeder)) return;
                    _nominalTemplate = template;
                    NominalGeometryStatus = $"Nominal geometry: {template.Name}";
                }
                catch (Exception ex)
                {
                    if (request != _templateRequest || !ReferenceEquals(Current, feeder)) return;
                    NominalGeometryStatus = "Nominal geometry unavailable: " + ex.Message;
                }
            }
            if (request != _templateRequest || !ReferenceEquals(Current, feeder)) return;
            NotifyGeometryChanged();
            RaiseCanExecuteChanged();
        }

        private InvokeResult<Point2D<double>> FindNominalGeometry(bool pickup)
        {
            var origin = GetCurrentFeederOrigin();
            if (!origin.Successful) return origin;
            if (!TryNominalLandmark(out var nominal) ||
                (pickup && !BoardRigidTransform.Valid(_nominalTemplate.PickOffset)))
                return InvokeResult<Point2D<double>>.FromError("Original template geometry unavailable.");
            var point = origin.Result + nominal;
            if (pickup) point = (point + _nominalTemplate.PickOffset).Round(2);
            return InvokeResult<Point2D<double>>.Create(point);
        }
        public string GeometryFiducialOffset => FormatGeometry(Current?.FiducialOffset);
        public string GeometryPickOffset => FormatGeometry(Current?.PickOffset);
        public string GeometryPreflight
        {
            get
            {
                if (Current == null) return "Select a configured feeder.";
                if (Machine == null || !Machine.Connected) return "Connect the machine.";
                if (!Machine.WasMachineHomed) return "Home the machine.";
                if (!Machine.WasMachinOriginCalibrated) return "Calibrate machine origin.";
                if (Machine.Mode != OperatingMode.Manual) return "Switch the machine to Manual.";
                if (Machine.LeftVacuumPump || Machine.RightVacuumPump) return "Switch vacuum off.";
                if (PlacementBusy || PhotonFeederViewModel.IsBusBusy || Machine.IsLocating) return "Operation in progress.";
                if (!SessionOnlyCalibration && Machine.AreSettingsLocked) return "Unlock settings for full calibration and saving; validation remains available.";
                return SessionOnlyCalibration ? "Session test: pickup calibration only; uses saved landmark. No cloud saves." : "Full calibration starts at the calculated landmark, then tape hole and pickup. Manual feed requires a discovered, initialized feeder.";
            }
        }

        private void NotifyGeometryChanged()
        {
            RaisePropertyChanged(nameof(ActiveVisionProfileSummary));
            RaisePropertyChanged(nameof(GeometryRailSummary));
            RaisePropertyChanged(nameof(GeometryRailReference));
            RaisePropertyChanged(nameof(GeometrySlotOrigin));
            RaisePropertyChanged(nameof(GeometryLandmarkLabel));
            RaisePropertyChanged(nameof(GeometryPickupLabel));
            RaisePropertyChanged(nameof(NominalFiducialOffset));
            RaisePropertyChanged(nameof(LandmarkCalibrationCorrection));
            RaisePropertyChanged(nameof(NominalPickOffset));
            RaisePropertyChanged(nameof(RailReferenceCandidateText));
            RaisePropertyChanged(nameof(HasRailReferenceCandidate));
            RaisePropertyChanged(nameof(GeometryFiducial));
            RaisePropertyChanged(nameof(GeometryPickup));
            RaisePropertyChanged(nameof(GeometryTapeHole));
            RaisePropertyChanged(nameof(GeometryFiducialOffset));
            RaisePropertyChanged(nameof(GeometryPickOffset));
            RaisePropertyChanged(nameof(GeometryPreflight));
        }

        private bool CanNavigateGeometry() => !PlacementBusy && ValidCurrent && Machine != null && Machine.Connected &&
            !PhotonFeederViewModel.IsBusBusy;

        private InvokeResult<Point2D<double>> GeometryPoint(GeometryTarget target)
        {
            switch (target)
            {
                case GeometryTarget.RailReference:
                    var rail = GetRail();
                    return rail != null && BoardRigidTransform.Valid(rail.FirstFeederOrigin)
                        ? InvokeResult<Point2D<double>>.Create(rail.FirstFeederOrigin)
                        : InvokeResult<Point2D<double>>.FromError("Rail reference unavailable.");
                case GeometryTarget.SlotOrigin: return GetCurrentFeederOrigin();
                case GeometryTarget.Fiducial: return UseCalculatedGeometry ? FindNominalGeometry(false) : FindFeederFiducial();
                case GeometryTarget.ProposedPickup:
                    return ProposedPickupValid() ? InvokeResult<Point2D<double>>.Create(_proposedPickup) :
                        InvokeResult<Point2D<double>>.FromError("No current tape-hole pickup proposal. Calculate pickup again.");
                case GeometryTarget.TapeHole:
                    var pickup = GeometryPoint(GeometryTarget.Pickup);
                    var rotation = GetRail()?.Rotation?.Value;
                    return pickup.Successful && rotation.HasValue &&
                        AutoFeederPlacementMath.TryTapeHoleApproach(pickup.Result, rotation.Value, CurrentComponentPackage, out var hole)
                        ? InvokeResult<Point2D<double>>.Create(hole)
                        : InvokeResult<Point2D<double>>.FromError("Tape-hole approach unavailable for this rail or pickup.");
                default: return UseCalculatedGeometry ? FindNominalGeometry(true) : FindPickLocation();
            }
        }

        private void RequireGeometryContext(IMachine machine, AutoFeeder feeder)
        {
            RequirePlacementMachine(machine, feeder);
            if (!_isEding || Feeders == null || !Feeders.Contains(feeder))
                throw new InvalidOperationException("Select a saved feeder before navigation.");
        }

        // Periodic transport traffic is normal. Wait for a usable idle window
        // rather than rejecting an operator request on a single busy sample.
        // This is not a motion retry and never bypasses the machine/context checks.
        private async Task WaitGeometryIdleAsync(IMachine machine, AutoFeeder feeder)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                RequireGeometryContext(machine, feeder);
                if (!machine.Busy && machine.ToSendQueueCount == 0 && machine.UnacknowledgedBytesSent == 0)
                    return;
                if (clock.ElapsedMilliseconds >= 5000)
                    throw new InvalidOperationException($"Machine did not become idle (busy={machine.Busy}, queued={machine.ToSendQueueCount}, unacknowledged bytes={machine.UnacknowledgedBytesSent}).");
                await Task.Delay(50);
            }
        }

        // Use the tape-color profiles for supervised commissioning. Do not
        // change the working landmark profile or start the legacy auto-jog handler.
        private TapeColors PickupTapeColor()
        {
            var color = CurrentComponentPackage?.TapeColor?.Value ?? TapeColors.White;
            if (!EntityHeader.IsNullOrEmpty(CurrentComponent?.TapeColor))
                color = CurrentComponent.TapeColor.Value;
            return color;
        }

        private void ActivatePickupVision(IMachine machine)
        {
            var color = PickupTapeColor();
            var key = color == TapeColors.Black ? VisionProfile.VisionProfile_PartInBlackTape :
                color == TapeColors.Clear ? VisionProfile.VisionProfile_PartInClearTape :
                VisionProfile.VisionProfile_PartInWhiteTape;
            machine.SetVisionProfile(CameraTypes.Position, key);
            var capture = machine.PositionImageCaptureService;
            var profile = capture?.Camera?.CurrentVisionProfile;
            if (profile?.Key != key)
                throw new InvalidOperationException("Part-in-tape profile unavailable: " + key);
            if (CurrentComponentPackage == null || CurrentComponent?.Id != Current?.Component?.Id)
                throw new InvalidOperationException("Load the assigned component package before inspecting pickup.");
            var package = CurrentComponentPackage;
            var expectation = ComponentRectangleExpectation.ForPocket(package.PackageId, package.Length, package.Width,
                package.TapePocketLength, package.TapePocketWidth);
            profile.FindRectangles = true;
            profile.PerformShapeDetection = true;
            capture.SetComponentRectangleExpectation(expectation);
            RaisePropertyChanged(nameof(ActiveVisionProfileSummary));
        }

        // Reuse the existing landmark measurement and identity-verified save.
        // No rail reference changes and no tape movement.
        private async Task<bool> CalibrateFeederV1Async(bool tapePrepared=false)
        {
            if(!CanCalibratePlacement() || UseCalculatedGeometry || HasPlacementCandidate) return false;
            var machine=Machine;
            var feeder=Current;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            await CalibrateFeederPlacementAsync(useNominalApproach:true, previewAfterMeasurement:false);
            if(!ReferenceEquals(machine,Machine) || !ReferenceEquals(feeder,Current) || !HasPlacementCandidate) return false;
            await SaveCoreAsync(true);
            if(!ReferenceEquals(machine,Machine) || !ReferenceEquals(feeder,Current) ||
                HasPlacementCandidate || LandmarkState!="Feeder offset saved") return false;
            var completed=await CalibratePickupAsync(saveVerified:true,tapePrepared:tapePrepared);
            PlacementStatus += $" | Full calibration {clock.Elapsed.TotalSeconds:F1}s";
            return completed;
        }

        private bool HasSavedTapeGeometry(AutoFeeder feeder)
            => feeder!=null && BoardRigidTransform.Valid(feeder.TapeHoleOffset) &&
                BoardRigidTransform.Valid(feeder.PickOffset) &&
                feeder.TapeCalibrationComponentId==feeder.Component?.Id &&
                !String.IsNullOrWhiteSpace(feeder.TapeCalibrationComponentId) &&
                feeder.TapeCalibrationFeederId==feeder.FeederId &&
                feeder.TapeCalibrationSlot==feeder.Slot &&
                BoardRigidTransform.Valid(feeder.TapeCalibrationFiducialOffset) &&
                BoardRigidTransform.Valid(feeder.FiducialOffset) &&
                BoardRigidTransform.Distance(feeder.TapeCalibrationFiducialOffset,feeder.FiducialOffset)<0.000001 &&
                feeder.TapeCalibrationRailRotation==GetRail()?.Rotation?.Value &&
                SavedPickupPhaseMatches(feeder);

        private bool SavedPickupPhaseMatches(AutoFeeder feeder)
        {
            var rotation=GetRail()?.Rotation?.Value;
            var origin=GetCurrentFeederOrigin();
            if(!rotation.HasValue || !origin.Successful || CurrentComponent?.Id!=feeder.Component?.Id) return false;
            var landmark=origin.Result+feeder.FiducialOffset;
            return AutoFeederPlacementMath.MatchesPickupPhase(landmark+feeder.TapeHoleOffset,
                landmark+feeder.PickOffset,rotation.Value,CurrentComponentPackage,Machine.Settings.WorkAreaSize);
        }

        // Cloud models are deployed; full landmark-first calibration is the normal path.
        private bool _sessionOnlyCalibration=false;
        public bool SessionOnlyCalibration
        {
            get=>_sessionOnlyCalibration;
            set
            {
                if(PlacementBusy || value==_sessionOnlyCalibration) return;
                Set(ref _sessionOnlyCalibration,value);
                ClearPresenceDisplay(clearReferences:true);
                _sessionTapeCalibration=null;
                _validatedManualGeometry=null;
                RaiseCanExecuteChanged();
            }
        }

        // Never mutate the server-backed AutoFeeder in session-only mode.
        // One selected feeder, one machine, one loaded component and unchanged
        // baseline geometry. Deliberately not used by FindPickLocation/job execution.
        private sealed class SessionTapeCalibration
        {
            public IMachine Machine;
            public AutoFeeder Feeder;
            public string ComponentId,FeederId,PackageId;
            public int Slot,Generation;
            public FeederRotations? Rotation;
            public Point2D<double> Landmark,BaselinePickup,Hole,Pickup;
            public string PresenceContext;
            public PocketPresenceDecision Presence;
            public double[] Occupied,Empty;
        }
        private SessionTapeCalibration _sessionTapeCalibration;
        // Fresh optical validation of the current pocket, for supervised pickup.
        // Never overwrite the persisted calibration or use this in job execution.
        private SessionTapeCalibration _validatedManualGeometry;
        private bool SessionCalibrationValid(IMachine machine,AutoFeeder feeder,SessionTapeCalibration session)
        {
            if(session==null || feeder==null || !ReferenceEquals(session.Machine,machine) ||
                !ReferenceEquals(session.Feeder,feeder) || session.Generation!=Volatile.Read(ref _placementGeneration) ||
                session.ComponentId!=feeder.Component?.Id || session.ComponentId!=CurrentComponent?.Id ||
                session.PackageId!=CurrentComponentPackage?.PackageId ||
                session.FeederId!=feeder.FeederId || session.Slot!=feeder.Slot ||
                session.Rotation!=GetRail()?.Rotation?.Value) return false;
            var landmark=FindFeederFiducial();
            var pickup=FindPickLocation();
            return landmark.Successful && pickup.Successful &&
                BoardRigidTransform.Distance(landmark.Result,session.Landmark)<0.000001 &&
                BoardRigidTransform.Distance(pickup.Result,session.BaselinePickup)<0.000001 &&
                BoardRigidTransform.InWorkArea(session.Hole,machine.Settings.WorkAreaSize) &&
                BoardRigidTransform.InWorkArea(session.Pickup,machine.Settings.WorkAreaSize);
        }

        private void StoreSessionGeometry(IMachine machine,AutoFeeder feeder)
        {
            if(!ProposedPickupValid() || !_proposalRotation.HasValue ||
                !AutoFeederPlacementMath.TryVerifiedPickupOffsets(_proposalLandmark,_measuredTapeHole,_verifiedPocket,
                    _proposalRotation.Value,CurrentComponentPackage,machine.Settings.WorkAreaSize,out _,out _))
                throw new InvalidOperationException("No verified session pickup geometry.");
            var prior=SessionCalibrationValid(machine,feeder,_sessionTapeCalibration)?_sessionTapeCalibration:null;
            _sessionTapeCalibration=new SessionTapeCalibration
            {
                Machine=machine,Feeder=feeder,ComponentId=feeder.Component?.Id,FeederId=feeder.FeederId,
                PackageId=CurrentComponentPackage?.PackageId,Slot=feeder.Slot,
                Generation=Volatile.Read(ref _placementGeneration),Rotation=_proposalRotation,
                Landmark=_proposalLandmark,BaselinePickup=_proposalNominal,Hole=_measuredTapeHole,Pickup=_verifiedPocket,
                PresenceContext=prior?.PresenceContext,Occupied=prior?.Occupied,Empty=prior?.Empty
            };
            PlacementStatus="SESSION ONLY: tape and pickup geometry retained in memory; "+PresenceSummary(_verifiedPresence)+".";
        }

        private void StoreSessionPresence(IMachine machine,AutoFeeder feeder,SessionTapeCalibration session,bool occupied)
        {
            if(!SessionCalibrationValid(machine,feeder,session) || !TapePocketPresence.Valid(_verifiedAppearance) ||
                _verifiedPresenceContext!=PresenceContext(machine,feeder))
                throw new InvalidOperationException("No stable session appearance or context changed.");
            if(session.PresenceContext!=_verifiedPresenceContext)
            {
                session.Occupied=null; session.Empty=null;
            }
            session.PresenceContext=_verifiedPresenceContext;
            if(occupied) session.Occupied=(double[])_verifiedAppearance.Clone();
            else session.Empty=(double[])_verifiedAppearance.Clone();
            var effective=PocketAppearanceReference.Resolve(CurrentComponent?.PocketAppearanceReferences,
                CurrentComponentPackage?.PocketAppearanceReferences,_verifiedPresenceContext,out var source);
            ShowPresenceReferences(session.Occupied??effective.Occupied,session.Empty??effective.Empty,"session / "+source);
            PlacementStatus="SESSION ONLY: "+(occupied?"occupied":"empty")+" reference retained. "+
                (!TapePocketPresence.Valid(session.Occupied)||!TapePocketPresence.Valid(session.Empty)
                    ? "Teach the other state." : TapePocketPresence.Distance(session.Occupied,session.Empty)<TapePocketPresence.MinimumSeparation
                    ? "References overlap; presence remains unknown." : "Both references available; validate fresh examples.");
        }

        private async Task ValidateFeederV1Async(bool? teachOccupied=null,bool sessionOnly=false,
            int advances=0,bool allowFullCalibration=true)
        {
            if(!CanNavigateGeometry() || UseCalculatedGeometry || HasPlacementCandidate) return;
            ClearPresenceDisplay();
            var machine=Machine;
            var feeder=Current;
            var session=sessionOnly?_sessionTapeCalibration:null;
            if(ManualSourceLocked || ConfiguredFeedUncertain)
            {
                PlacementStatus="Return the held part or resolve the feed error before validation.";
                return;
            }

            // One full calibration fallback for the entire request, including
            // missing initial geometry. Keep the same three-pocket advance budget.
            async Task CalibrateAndValidateAsync()
            {
                if(teachOccupied.HasValue || !allowFullCalibration ||
                    !ReferenceEquals(machine,Machine) || !ReferenceEquals(feeder,Current) ||
                    ManualSourceLocked || ConfiguredFeedUncertain ||
                    !(sessionOnly ? CanNavigateGeometry() : CanCalibratePlacement()))
                {
                    PlacementStatus+=" Full calibration required; unlock settings if needed.";
                    return;
                }
                var calibrated=sessionOnly ? await CalibratePickupAsync(sessionOnly:true) :
                    await CalibrateFeederV1Async();
                if(calibrated && ReferenceEquals(machine,Machine) && ReferenceEquals(feeder,Current))
                    await ValidateFeederV1Async(sessionOnly:sessionOnly,advances:advances,allowFullCalibration:false);
            }

            if(sessionOnly ? !SessionCalibrationValid(machine,feeder,session) : !HasSavedTapeGeometry(feeder))
            {
                PlacementStatus=sessionOnly?"No applicable session calibration.":"No applicable saved tape calibration.";
                await CalibrateAndValidateAsync();
                return;
            }
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var generation=Volatile.Read(ref _placementGeneration);
            var package=CurrentComponentPackage;
            var landmark=FindFeederFiducial();
            var pickup=FindPickLocation();
            if(!landmark.Successful || !pickup.Successful || package==null) return;
            var expectedHole=sessionOnly?session.Hole:landmark.Result+feeder.TapeHoleOffset;
            var expectedPickup=sessionOnly?session.Pickup:pickup.Result;
            var target=expectedPickup;
            var measuredHole=expectedHole;
            var recalibrate=false;
            var completed=false;
            var keepPreview=false;
            var recoveredHole=false;
            var navigate=true;
            SessionTapeCalibration validated=null;
            _validatedManualGeometry=null;
            _placementRunning=true;
            RaiseCanExecuteChanged();
            try
            {
                void Check()
                {
                    RequireGeometryContext(machine,feeder);
                    var current=FindFeederFiducial();
                    var currentPickup=FindPickLocation();
                    if(ManualSourceLocked || ConfiguredFeedUncertain ||
                        generation!=Volatile.Read(ref _placementGeneration) ||
                        !ReferenceEquals(package,CurrentComponentPackage) || CurrentComponent?.Id!=feeder.Component?.Id ||
                        !current.Successful || !currentPickup.Successful ||
                        (sessionOnly ? !ReferenceEquals(session,_sessionTapeCalibration) || !SessionCalibrationValid(machine,feeder,session) :
                            !HasSavedTapeGeometry(feeder) ||
                            BoardRigidTransform.Distance(current.Result+feeder.TapeHoleOffset,expectedHole)>0.000001 ||
                            BoardRigidTransform.Distance(currentPickup.Result,expectedPickup)>0.000001))
                        throw new InvalidOperationException("Feeder geometry, motion state or feed completion changed during validation.");
                }

                while(true)
                {
                    Check();
                    if(navigate)
                        await NavigateGeometryAsync(GeometryTarget.Pickup,true,Check,target);
                    Check();
                    keepPreview=true;
                    try
                    {
                        await CenterPocketAsync(true,Check,validateOnly:true,session:session,validationTarget:target);
                        Check();
                    }
                    catch(PocketNotObservedException)
                    {
                        if(recoveredHole)
                        {
                            recalibrate=true;
                            PlacementStatus="No pocket after tape-hole correction.";
                            break;
                        }
                        // No outline is not an empty pocket. Recover the phase
                        // using the existing saved-hole observation, then retry.
                        recoveredHole=true;
                        try
                        {
                            await NavigateGeometryAsync(GeometryTarget.TapeHole,true,Check,expectedHole);
                            await MeasureTapeHoleAsync(false,true,Check,validationHole:expectedHole);
                            Check();
                            if(!AutoFeederPlacementMath.TryTranslatePickup(expectedHole,_measuredTapeHole,expectedPickup,
                                machine.Settings.WorkAreaSize,out var correctedPickup))
                            {
                                recalibrate=true;
                                PlacementStatus="Tape shift outside the saved hole phase.";
                                break;
                            }
                            measuredHole=_measuredTapeHole;
                            target=correctedPickup;
                            navigate=true;
                            continue;
                        }
                        catch(TapeHoleNotObservedException ex)
                        {
                            recalibrate=true;
                            PlacementStatus=ex.Message;
                            break;
                        }
                    }
                    catch(PocketGeometryMismatchException ex)
                    {
                        // A bounded centering attempt already failed. Do not
                        // advance a part or loop indefinitely on uncertain geometry.
                        PlacementStatus=ex.Message;
                        break;
                    }

                    if(!teachOccupied.HasValue && _verifiedPresence==PocketPresenceDecision.Ambiguous)
                    {
                        Check();
                        var context = _verifiedPresenceContext;
                        var pocket = _verifiedPocket;
                        await WaitGeometryIdleAsync(machine,feeder);
                        var before = await machine.GetCurrentLocationAsync(5000);
                        await WaitGeometryIdleAsync(machine,feeder);
                        Check();
                        if(pocket==null || !before.Successful ||
                            BoardRigidTransform.Distance(before.Result,pocket)>0.1 ||
                            context!=PresenceContext(machine,feeder))
                            throw new InvalidOperationException("Pocket context changed before operator confirmation.");
                        PlacementStatus="Part detection uncertain. Waiting for operator confirmation.";
                        var answer = await TapePocketPresence.ConfirmUnknownAtPocketAsync(true,
                            _verifiedPresence, $"Auto feeder {feeder.Name}", CancellationToken.None);
                        if(answer==PocketPresenceDecision.OperatorAborted)
                            throw new InvalidOperationException("Operator aborted pocket inspection. No further feed or pick.");
                        await WaitGeometryIdleAsync(machine,feeder);
                        var after = await machine.GetCurrentLocationAsync(5000);
                        await WaitGeometryIdleAsync(machine,feeder);
                        Check();
                        if(!after.Successful || BoardRigidTransform.Distance(before.Result,after.Result)>0.02 ||
                            context!=PresenceContext(machine,feeder))
                            throw new InvalidOperationException("Pocket moved or vision context changed during operator confirmation.");
                        if(answer!=PocketPresenceDecision.Present && answer!=PocketPresenceDecision.Empty)
                            throw new InvalidOperationException("Operator confirmation unavailable. Validation stopped.");
                        _verifiedPresence=answer;
                        _presenceReferenceSource+=" / operator confirmed";
                    }

                    if(teachOccupied.HasValue)
                    {
                        if(sessionOnly) StoreSessionPresence(machine,feeder,session,teachOccupied.Value);
                        else await SavePresenceReferenceAsync(machine,feeder,Check,teachOccupied.Value);
                    }
                    else if(_verifiedPresence==PocketPresenceDecision.Empty && advances<3)
                    {
                        target=_verifiedPocket;
                        if(!TryPocketPitch(out var pitch))
                            throw new InvalidOperationException("Assigned component pitch unavailable.");
                        machine.SendSafeMoveHeight();
                        await PlacementIdleAsync(machine,feeder);
                        Check();
                        if(!PhotonFeederViewModel.IsInitialized((byte)feeder.Slot,feeder.FeederId))
                        {
                            var initialized=await PhotonFeederViewModel.InitializeFeederAsync((byte)feeder.Slot,feeder.FeederId);
                            if(!initialized.Successful) throw new InvalidOperationException(initialized.ErrorMessage);
                        }
                        await WaitGeometryIdleAsync(machine,feeder);
                        Check();
                        PlacementStatus=$"Empty pocket: advancing {pitch:F2} mm ({advances+1}/3).";
                        var advanced=await PhotonFeederViewModel.AdvanceFeed((byte)feeder.Slot,pitch,feeder.FeederId);
                        if(!advanced.Successful) throw new InvalidOperationException(advanced.ErrorMessage);
                        advances++;
                        await WaitGeometryIdleAsync(machine,feeder);
                        Check();
                        // Same station, a different pocket. Verify fresh geometry
                        // and appearance before deciding whether to advance again.
                        recoveredHole=false;
                        navigate=false;
                        continue;
                    }
                    else
                    {
                        var result=_verifiedPresence==PocketPresenceDecision.Present ? "READY TO PICK — occupied" :
                            _verifiedPresence==PocketPresenceDecision.Empty ? "POCKET EMPTY — three advances exhausted" :
                            "READY TO PICK — presence unknown; verify pickup with vacuum";
                        PlacementStatus=$"{(sessionOnly?"SESSION ONLY | ":"")}{result} | Pocket correction {FormatGeometry(_verifiedPocket-expectedPickup)} mm (not saved) | Advances: {advances}/3 | References: {_presenceReferenceSource} | {clock.Elapsed.TotalSeconds:F1}s";
                    }
                    validated=new SessionTapeCalibration
                    {
                        Machine=machine,Feeder=feeder,ComponentId=feeder.Component?.Id,PackageId=package.PackageId,
                        FeederId=feeder.FeederId,Slot=feeder.Slot,Generation=generation,Rotation=GetRail()?.Rotation?.Value,
                        Landmark=landmark.Result,BaselinePickup=pickup.Result,Hole=measuredHole,Pickup=_verifiedPocket,
                        Presence=_verifiedPresence
                    };
                    completed=true;
                    break;
                }
            }
            catch(Exception ex)
            {
                keepPreview=false;
                PlacementStatus="Validation stopped: "+ex.Message;
                machine?.AddStatusMessage(StatusMessageTypes.Warning,PlacementStatus);
            }
            finally
            {
                ClearPickupProposal();
                if(completed)
                {
                    if(!teachOccupied.HasValue)
                    {
                        _validatedManualGeometry=validated;
                        ShowVerifiedPresence();
                    }
                }
                if(machine?.Connected==true && ReferenceEquals(machine,Machine) && ReferenceEquals(feeder,Current))
                    try { if(completed) machine.TopLightOn=true; else if(!keepPreview) machine.TopLightOn=false; } catch(Exception ex) { machine.AddStatusMessage(StatusMessageTypes.Warning,ex.Message); }
                _placementRunning=false;
                RaiseCanExecuteChanged();
            }
            if(recalibrate && !teachOccupied.HasValue &&
                generation==Volatile.Read(ref _placementGeneration))
                await CalibrateAndValidateAsync();
        }

        private async Task PrepareTapeForObservationAsync(IMachine machine,AutoFeeder feeder,Action Check)
        {
            var slot=feeder.Slot;
            var id=feeder.FeederId;
            // Finish tape positioning in the normal feed direction before
            // measuring either tape geometry or the pocket. This is a
            // commissioning take-up distance, not a measured backlash.
            const double takeUpMm=3.0;
            if(ManualSourceLocked)
                throw new InvalidOperationException("Return the manual test part before positioning tape.");
            machine.SendSafeMoveHeight();
            await PlacementIdleAsync(machine,feeder);
            Check();
            if(!PhotonFeederViewModel.IsInitialized((byte)slot,id))
            {
                PlacementStatus=$"Initializing slot {slot} for tape take-up.";
                var initialized=await PhotonFeederViewModel.InitializeFeederAsync((byte)slot,id);
                if(!initialized.Successful) throw new InvalidOperationException(initialized.ErrorMessage);
            }
            await WaitGeometryIdleAsync(machine,feeder);
            Check();
            PlacementStatus=$"Slot {slot}: retracting {takeUpMm:F1} mm to take up feed slack.";
            var retracted=await PhotonFeederViewModel.RetractFeed((byte)slot,takeUpMm,id);
            if(!retracted.Successful) throw new InvalidOperationException("Tape retract failed: "+retracted.ErrorMessage);
            await WaitGeometryIdleAsync(machine,feeder);
            Check();
            PlacementStatus=$"Slot {slot}: advancing {takeUpMm:F1} mm to establish forward tension.";
            var advanced=await PhotonFeederViewModel.AdvanceFeed((byte)slot,takeUpMm,id);
            if(!advanced.Successful) throw new InvalidOperationException("Tape advance failed after retract: "+advanced.ErrorMessage);
            await WaitGeometryIdleAsync(machine,feeder);
            Check();
        }

        private async Task<bool> CalibratePickupAsync(bool saveVerified=false,bool sessionOnly=false,bool tapePrepared=false)
        {
            if (!CanNavigateGeometry() || UseCalculatedGeometry || HasPlacementCandidate) return false;
            var machine=Machine;
            var feeder=Current;
            var generation=Volatile.Read(ref _placementGeneration);
            var package=CurrentComponentPackage;
            var componentId=CurrentComponent?.Id;
            var slot=feeder.Slot;
            var id=feeder.FeederId;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var completed=false;
            var opticalFailure=false;
            _placementRunning=true;
            ClearPickupProposal();
            RaiseCanExecuteChanged();
            try
            {
                void Check()
                {
                    RequireGeometryContext(machine,feeder);
                    if (generation!=Volatile.Read(ref _placementGeneration) || feeder.Slot!=slot ||
                        feeder.FeederId!=id || UseCalculatedGeometry || HasPlacementCandidate ||
                        package==null || !ReferenceEquals(package,CurrentComponentPackage) ||
                        componentId!=CurrentComponent?.Id || componentId!=feeder.Component?.Id)
                        throw new InvalidOperationException("Feeder or assigned package changed during pickup calibration.");
                }
                Check();
                await WaitGeometryIdleAsync(machine,feeder);
                await PlacementIdleAsync(machine,feeder);
                Check();
                _sessionTapeCalibration=null;
                if(!tapePrepared) await PrepareTapeForObservationAsync(machine,feeder,Check);

                // Each optical stage owns one acquisition. Its completed lease
                // leaves the existing five-minute idle preview active.
                await NavigateGeometryAsync(GeometryTarget.TapeHole,true,Check);
                Check();
                await MeasureTapeHoleAsync(true,true,Check,calculateAfterCenter:true);
                Check();
                if (!ProposedPickupValid()) throw new InvalidOperationException("No verified tape-hole pickup proposal.");
                await ResolvePickupPhaseAsync(machine,Check);
                Check();
                await NavigateGeometryAsync(GeometryTarget.ProposedPickup,true,Check);
                Check();
                await CenterPocketAsync(true,Check,session:sessionOnly?_sessionTapeCalibration:null,sessionOnly:sessionOnly);
                Check();
                if(sessionOnly) StoreSessionGeometry(machine,feeder);
                else if(saveVerified) await SaveVerifiedPickupAsync(machine,feeder,Check);
                PlacementStatus += $" | Total {clock.Elapsed.TotalSeconds:F1}s";
                ShowVerifiedPresence();
                completed=true;
            }
            catch(Exception ex)
            {
                opticalFailure=IsOpticalPreviewFailure(ex);
                ClearPickupProposal();
                PlacementStatus="Pickup calibration stopped: "+ex.Message;
                machine?.AddStatusMessage(StatusMessageTypes.Warning,PlacementStatus);
            }
            finally
            {
                // A routine optical mismatch leaves the acquisition's idle preview alone.
                if(machine?.Connected==true && !opticalFailure)
                    try { machine.TopLightOn=completed; } catch(Exception ex) { machine.AddStatusMessage(StatusMessageTypes.Warning,ex.Message); }
                _placementRunning=false;
                NotifyGeometryChanged();
                RaiseCanExecuteChanged();
            }
            return completed;
        }

        private async Task NavigateGeometryAsync(GeometryTarget target,
            bool inSequence=false, Action sequenceCheck=null, Point2D<double> explicitTarget=null)
        {
            if (!inSequence && !CanNavigateGeometry()) return;
            sequenceCheck?.Invoke();
            var machine = Machine;
            var feeder = Current;
            var slot = feeder.Slot;
            var id = feeder.FeederId;
            var generation = Volatile.Read(ref _placementGeneration);
            _placementRunning = true;
            RaiseCanExecuteChanged();
            try
            {
                PlacementStatus = $"Waiting for idle before moving to {target}.";
                await WaitGeometryIdleAsync(machine, feeder);
                var result = explicitTarget!=null ? InvokeResult<Point2D<double>>.Create(explicitTarget) : GeometryPoint(target);
                if (!result.Successful || !BoardRigidTransform.InWorkArea(result.Result, machine.Settings.WorkAreaSize))
                    throw new InvalidOperationException("Calculated target is missing or outside the work area.");
                var point = new Point2D<double>(result.Result.X, result.Result.Y);
                async Task CheckAsync()
                {
                    await WaitGeometryIdleAsync(machine, feeder);
                    sequenceCheck?.Invoke();
                    var actual = explicitTarget!=null ? InvokeResult<Point2D<double>>.Create(explicitTarget) : GeometryPoint(target);
                    if (generation != Volatile.Read(ref _placementGeneration) || feeder.Slot != slot || feeder.FeederId != id ||
                        !actual.Successful || !BoardRigidTransform.InWorkArea(actual.Result, machine.Settings.WorkAreaSize) ||
                        BoardRigidTransform.Distance(actual.Result, point) > 0.000001)
                        throw new InvalidOperationException("Feeder or calculated target changed. Request navigation again.");
                }

                // Geometry inspection is independent of the feeder electronics.
                // Retain configured slot/ID context and machine idle checks, but
                // do not interrogate the feeder for camera-only navigation.
                PlacementStatus = $"Preparing camera navigation to slot {slot} {target}.";
                await CheckAsync();
                var capture = machine.PositionImageCaptureService;
                if (capture?.Camera?.CameraType?.Value != CameraTypes.Position)
                    throw new InvalidOperationException("Position camera unavailable.");
                if (target != GeometryTarget.ProposedPickup && !(inSequence && target==GeometryTarget.Pickup)) ClearPickupProposal();
                if (target == GeometryTarget.Pickup || target == GeometryTarget.ProposedPickup)
                    ActivatePickupVision(machine);
                else if (target == GeometryTarget.TapeHole)
                    ActivateTapeHoleVision(machine);
                else
                    machine.SetVisionProfile(CameraTypes.Position, target == GeometryTarget.Fiducial
                        ? VisionProfile.VisionProfile_FeederLandmark : VisionProfile.VisionProfile_Defauilt);
                var ready = await capture.EnsureCaptureReadyAsync();
                if (!ready.Successful) throw new InvalidOperationException(ready.ErrorMessage);
                await CheckAsync();
                machine.SendSafeMoveHeight();
                await PlacementIdleAsync(machine, feeder);
                await CheckAsync();
                await machine.MoveToCameraAsync();
                await PlacementIdleAsync(machine, feeder);
                await CheckAsync();
                if (machine.CurrentMachineToolHead != null) throw new InvalidOperationException("Camera navigation unavailable.");
                PlacementStatus = $"Moving to {(UseCalculatedGeometry ? "calculated" : "calibrated")} {target}: {FormatGeometry(point)}.";
                machine.GotoPoint(point);
                await PlacementIdleAsync(machine, feeder);
                await CheckAsync();
                var location = await machine.GetCurrentLocationAsync(5000);
                await CheckAsync();
                if (!location.Successful || !BoardRigidTransform.Valid(location.Result))
                    throw new InvalidOperationException("Could not verify arrived position.");
                PlacementStatus = $"Requested {FormatGeometry(point)}; actual {FormatGeometry(location.Result)}; difference {BoardRigidTransform.Distance(point, location.Result):F3} mm. Inspect the live camera; no offsets changed.";
                if (target == GeometryTarget.ProposedPickup)
                {
                    capture.ResetDetections();
                    PlacementStatus = "At proposed pickup. Verify the intended pocket and component in the part profile. Nothing saved.";
                }
                if(!inSequence) machine.TopLightOn = true; // Existing bounded 5-minute preview.
            }
            catch (Exception ex)
            {
                if(inSequence) throw;
                PlacementStatus = "Navigation stopped: " + ex.Message;
                machine?.AddStatusMessage(StatusMessageTypes.Warning, PlacementStatus);
            }
            finally { if(!inSequence) { _placementRunning = false; NotifyGeometryChanged(); RaiseCanExecuteChanged(); } }
        }

        private Point2D<double> _proposedPickup, _measuredTapeHole, _proposalNominal, _proposalLandmark;
        private Point2D<double> _verifiedPocket;
        private double[] _verifiedAppearance;
        private PocketPresenceDecision _verifiedPresence;

        // Presentation only: a completed optical observation, not a live sensor or pick gate.
        private string _pocketPresenceStatus = "Not validated";
        public string PocketPresenceStatus
        {
            get => _pocketPresenceStatus;
            private set => Set(ref _pocketPresenceStatus,value);
        }
        private string _pocketReferenceStatus = "Validate or teach to check references.";
        public string PocketReferenceStatus
        {
            get => _pocketReferenceStatus;
            private set => Set(ref _pocketReferenceStatus,value);
        }
        private void ClearPresenceDisplay(bool clearReferences=false)
        {
            PocketPresenceStatus="Not validated";
            _livePresence.Reset();
            LivePocketPresenceStatus="No pocket detected";
            LivePocketPresenceDiagnostic=_livePresence.Diagnostic;
            if(clearReferences) PocketReferenceStatus="Validate or teach to check references.";
        }
        private void ShowVerifiedPresence()
        {
            PocketPresenceStatus=_verifiedPresence==PocketPresenceDecision.Present ? "Occupied" :
                _verifiedPresence==PocketPresenceDecision.Empty ? "Empty" : "Unknown";
        }
        private void ShowPresenceReferences(double[] occupied,double[] empty,string source)
        {
            PocketReferenceStatus=$"Occupied: {(TapePocketPresence.Valid(occupied)?"taught":"not taught")} | Empty: {(TapePocketPresence.Valid(empty)?"taught":"not taught")} | {source}";
        }
        // Passive preview only. Never updates verified geometry, teaching samples or pick authorization.
        private readonly LivePocketPresenceTracker _livePresence = new LivePocketPresenceTracker();
        private string _livePocketPresenceStatus = "No pocket detected";
        public string LivePocketPresenceStatus
        {
            get => _livePocketPresenceStatus;
            private set => Set(ref _livePocketPresenceStatus,value);
        }

        private string _livePocketPresenceDiagnostic="Waiting for pocket observation.";
        public string LivePocketPresenceDiagnostic
        {
            get => _livePocketPresenceDiagnostic;
            private set => Set(ref _livePocketPresenceDiagnostic,value);
        }

        public void RefreshLivePocketPresence()
        {
            var machine=Machine;
            var feeder=Current;
            var package=CurrentComponentPackage;
            var capture=machine?.PositionImageCaptureService;
            var camera=capture?.Camera;
            var profile=capture?.Profile;
            if(PlacementBusy || PhotonFeederViewModel.IsBusBusy || ManualSourceLocked ||
                machine?.Connected!=true || machine.Busy || !machine.TopLightOn ||
                capture?.IsCapturing!=true || feeder==null || package==null ||
                CurrentComponent?.Id!=feeder.Component?.Id || camera==null || profile==null)
            {
                _livePresence.Reset();
                LivePocketPresenceStatus=PlacementBusy || machine?.Busy==true ? "Observing..." : "No pocket detected";
                LivePocketPresenceDiagnostic=_livePresence.Diagnostic;
                return;
            }

            var color=PickupTapeColor();
            var expectedProfile=color==TapeColors.Black ? VisionProfile.VisionProfile_PartInBlackTape :
                color==TapeColors.Clear ? VisionProfile.VisionProfile_PartInClearTape : VisionProfile.VisionProfile_PartInWhiteTape;
            if(profile.Key!=expectedProfile || !profile.FindRectangles || !profile.PerformShapeDetection ||
                camera.CurrentVisionProfile?.Key!=profile.Key)
            {
                _livePresence.Reset();
                LivePocketPresenceStatus="No pocket detected";
                LivePocketPresenceDiagnostic=_livePresence.Diagnostic;
                return;
            }

            var context=PresenceContext(machine,feeder);
            var reference=PocketAppearanceReference.Resolve(CurrentComponent?.PocketAppearanceReferences,
                package.PocketAppearanceReferences,context,out var source);
            var session=_sessionTapeCalibration;
            if(SessionOnlyCalibration && session!=null && SessionCalibrationValid(machine,feeder,session) &&
                session.PresenceContext==context)
            {
                reference.Occupied=session.Occupied??reference.Occupied;
                reference.Empty=session.Empty??reference.Empty;
                source="session / "+source;
            }
            ShowPresenceReferences(reference.Occupied,reference.Empty,source);

            var observation=capture.LatestPocketCalibration;
            if(observation?.Expectation?.IsPocket!=true || observation.Expectation.PackageId!=package.PackageId ||
                observation.CameraId!=camera.Id.ToString() || observation.ProfileKey!=profile.Key ||
                Math.Abs(observation.PixelsPerMm-camera.EffectivePixelsPerMM)>0.0001 ||
                observation.FoundCount<Math.Max(5,profile.StabilizationCount))
                observation=null;

            var state=_livePresence.Observe(observation,DateTimeOffset.UtcNow,
                feeder.Id+"|"+context,reference.Occupied,reference.Empty);
            LivePocketPresenceDiagnostic=_livePresence.Diagnostic;
            // Live Empty can revoke a prior ready state, but the preview never
            // creates pickup authorization from unverified geometry.
            if(state==PocketPresenceDecision.Empty && _validatedManualGeometry!=null)
                _validatedManualGeometry.Presence=PocketPresenceDecision.Empty;
            LivePocketPresenceStatus=state==PocketPresenceDecision.Present ? "Occupied" :
                state==PocketPresenceDecision.Empty ? "Empty" :
                state==PocketPresenceDecision.Ambiguous ? "Unknown" :
                state==PocketPresenceDecision.CameraUnavailable ? "No pocket detected" : "Observing...";
        }

        private string _verifiedPresenceContext;
        private string PresenceContext(IMachine machine,AutoFeeder feeder)
        {
            var camera=machine.PositionImageCaptureService.Camera;
            var profile=camera.CurrentVisionProfile;
            var package=CurrentComponentPackage;
            var featureVersion=profile.Key==VisionProfile.VisionProfile_PartInWhiteTape ? "v2-white" : "v1";
            return FormattableString.Invariant($"{featureVersion}|{package?.Id}|{PickupTapeColor()}|{package?.TapeMaterialType?.Value}|{package?.TapeSize?.Value}|{package?.TapePitch?.Value}|{package?.Length:R}|{package?.Width:R}|{package?.TapePocketLength:R}|{package?.TapePocketWidth:R}|{camera.Id}|{profile.Key}|{camera.EffectivePixelsPerMM:R}|{camera.MirrorXAxis}|{camera.MirrorYAxis}|{camera.EffectiveExposure}|{camera.EffectiveContrast}");
        }

        private static string PresenceSummary(PocketPresenceDecision value)
            => value==PocketPresenceDecision.Present ? "PART PRESENT (supervised validation)" :
                value==PocketPresenceDecision.Empty ? "POCKET EMPTY - do not pick" : "PRESENCE UNKNOWN - advisory; verify pickup with vacuum";

        private bool _teachComponentOnly;
        public bool TeachComponentOnly
        {
            get => _teachComponentOnly;
            set { if(!PlacementBusy) Set(ref _teachComponentOnly,value); }
        }
        private string _presenceReferenceSource="not taught";

        private async Task SavePresenceReferenceAsync(IMachine machine,AutoFeeder feeder,Action check,bool occupied)
        {
            if(machine.AreSettingsLocked || !TapePocketPresence.Valid(_verifiedAppearance))
                throw new InvalidOperationException("No stable appearance sample or settings are locked.");
            var context=_verifiedPresenceContext;
            var component=CurrentComponent;
            var package=CurrentComponentPackage;
            var componentOnly=TeachComponentOnly;
            if(component==null || package==null || component.Id!=feeder.Component?.Id ||
                component.ComponentPackage?.Id!=package.Id || context!=PresenceContext(machine,feeder))
                throw new InvalidOperationException("Presence catalog context changed.");
            await PlacementIdleAsync(machine,feeder);
            var identity=await PhotonFeederViewModel.VerifyFeederIdentityAsync((byte)feeder.Slot,feeder.FeederId);
            if(!identity.Successful) throw new InvalidOperationException(identity.ErrorMessage);
            check();
            if(machine.AreSettingsLocked || context!=PresenceContext(machine,feeder) ||
                !ReferenceEquals(component,CurrentComponent) || !ReferenceEquals(package,CurrentComponentPackage))
                throw new InvalidOperationException("Presence context changed before save.");
            var endpoint=componentOnly?$"/api/mfg/component/{component.Id}":$"/api/mfg/component/package/{package.Id}";
            var teaching=new PocketAppearanceTeaching { Context=context,Occupied=occupied,Sample=(double[])_verifiedAppearance.Clone() };
            var result=await _restClient.PutAsync(endpoint+"/pocketappearance",teaching);
            if(!result.Successful) throw new InvalidOperationException(result.ErrorMessage);
            System.Collections.Generic.List<PocketAppearanceReference> references;
            if(componentOnly)
            {
                var read=await _restClient.GetAsync<DetailResponse<Component>>(endpoint);
                if(!read.Successful || read.Result?.Model==null) throw new InvalidOperationException("Unable to verify component appearance save.");
                references=read.Result.Model.PocketAppearanceReferences;
            }
            else
            {
                var read=await _restClient.GetAsync<DetailResponse<ComponentPackage>>(endpoint);
                if(!read.Successful || read.Result?.Model==null) throw new InvalidOperationException("Unable to verify package appearance save.");
                references=read.Result.Model.PocketAppearanceReferences;
            }
            var saved=PocketAppearanceReference.Find(references,context);
            if(TapePocketPresence.Distance(occupied?saved?.Occupied:saved?.Empty,teaching.Sample)>0.000001)
                throw new InvalidOperationException("Server did not retain appearance reference. Update API models and reload.");
            check();
            if(componentOnly) component.PocketAppearanceReferences=references;
            else package.PocketAppearanceReferences=references;
            var effective=PocketAppearanceReference.Resolve(component.PocketAppearanceReferences,package.PocketAppearanceReferences,context,out var source);
            ShowPresenceReferences(effective.Occupied,effective.Empty,source);
            var separation=TapePocketPresence.Distance(effective.Occupied,effective.Empty);
            PlacementStatus=$"{(occupied?"Occupied":"Empty")} reference saved to {(componentOnly?"component":"package")} ({source}). "+
                (!TapePocketPresence.Valid(effective.Occupied)||!TapePocketPresence.Valid(effective.Empty)
                    ? "Teach the other state." : separation<TapePocketPresence.MinimumSeparation
                    ? "References overlap; presence remains unknown." : $"Reference separation {separation:F3}; validate fresh examples.");
        }
        private async Task SaveVerifiedPickupAsync(IMachine machine,AutoFeeder feeder,Action check)
        {
            check();
            if(machine.AreSettingsLocked || !ProposedPickupValid() ||
                !_proposalRotation.HasValue ||
                !AutoFeederPlacementMath.TryVerifiedPickupOffsets(_proposalLandmark,_measuredTapeHole,_verifiedPocket,
                    _proposalRotation.Value,CurrentComponentPackage,machine.Settings.WorkAreaSize,out var holeOffset,out var pickupOffset))
                throw new InvalidOperationException("Verified pickup geometry or settings permission unavailable.");
            await PlacementIdleAsync(machine,feeder);
            var identity=await PhotonFeederViewModel.VerifyFeederIdentityAsync((byte)feeder.Slot,feeder.FeederId);
            if(!identity.Successful) throw new InvalidOperationException(identity.ErrorMessage);
            check();
            if(machine.AreSettingsLocked || !ProposedPickupValid())
                throw new InvalidOperationException("Calibration context changed before save.");
            var oldHole=feeder.TapeHoleOffset;
            var oldPickup=feeder.PickOffset;
            var oldComponent=feeder.TapeCalibrationComponentId;
            var oldId=feeder.TapeCalibrationFeederId;
            var oldSlot=feeder.TapeCalibrationSlot;
            var oldRotation=feeder.TapeCalibrationRailRotation;
            var oldLandmark=feeder.TapeCalibrationFiducialOffset;
            try
            {
                feeder.TapeHoleOffset=holeOffset;
                feeder.PickOffset=pickupOffset;
                feeder.TapeCalibrationComponentId=feeder.Component.Id;
                feeder.TapeCalibrationFeederId=feeder.FeederId;
                feeder.TapeCalibrationSlot=feeder.Slot;
                feeder.TapeCalibrationRailRotation=_proposalRotation;
                feeder.TapeCalibrationFiducialOffset=new Point2D<double>(feeder.FiducialOffset.X,feeder.FiducialOffset.Y);
                var result=await _restClient.PutAsync("/api/mfg/autofeeder",feeder);
                if(!result.Successful) throw new InvalidOperationException(result.ErrorMessage);
                var read=await _restClient.GetAsync<DetailResponse<AutoFeeder>>($"/api/mfg/autofeeder/{feeder.Id}");
                var saved=read.Result?.Model;
                if(!read.Successful || !HasSavedTapeGeometry(saved) ||
                    BoardRigidTransform.Distance(saved.TapeHoleOffset,holeOffset)>0.000001 ||
                    BoardRigidTransform.Distance(saved.PickOffset,pickupOffset)>0.000001)
                    throw new InvalidOperationException("Server did not retain tape calibration. Update manufacturing API models and reload; save outcome may be partial.");
            }
            catch
            {
                feeder.TapeHoleOffset=oldHole; feeder.PickOffset=oldPickup;
                feeder.TapeCalibrationComponentId=oldComponent; feeder.TapeCalibrationFeederId=oldId;
                feeder.TapeCalibrationSlot=oldSlot; feeder.TapeCalibrationRailRotation=oldRotation;
                feeder.TapeCalibrationFiducialOffset=oldLandmark;
                throw;
            }
            ClearPickupProposal();
            PlacementStatus="Tape reference and pickup offsets saved; "+PresenceSummary(_verifiedPresence)+".";
        }
        private IMachine _proposalMachine;
        private AutoFeeder _proposalFeeder;
        private FeederRotations? _proposalRotation;
        private int _proposalGeneration;
        private string _proposalId;
        private int _proposalSlot;
        private bool ProposedPickupValid()
        {
            if (_proposedPickup == null || !ReferenceEquals(Machine, _proposalMachine) ||
                !ReferenceEquals(Current, _proposalFeeder) || Current == null ||
                Current.FeederId != _proposalId || Current.Slot != _proposalSlot ||
                _proposalGeneration != Volatile.Read(ref _placementGeneration) ||
                UseCalculatedGeometry || GetRail()?.Rotation?.Value != _proposalRotation) return false;
            var pickup = FindPickLocation();
            var landmark = FindFeederFiducial();
            return pickup.Successful && landmark.Successful &&
                BoardRigidTransform.Distance(pickup.Result, _proposalNominal) < 0.000001 &&
                BoardRigidTransform.Distance(landmark.Result, _proposalLandmark) < 0.000001 &&
                BoardRigidTransform.InWorkArea(_proposedPickup, Machine.Settings.WorkAreaSize);
        }

        public string PickupProposalText => ProposedPickupValid()
            ? $"Measured hole: {FormatGeometry(_measuredTapeHole)} | Proposed pickup: {FormatGeometry(_proposedPickup)} | Correction: {FormatGeometry(_proposedPickup - _proposalNominal)} mm (not saved)"
            : "No measured pickup proposal.";

        private void ClearPickupProposal()
        {
            _validatedManualGeometry=null;
            ClearPresenceDisplay();
            _proposedPickup = null;
            _measuredTapeHole = null;
            _verifiedPocket = null;
            _proposalFeeder = null;
            _proposalMachine = null;
            RaisePropertyChanged(nameof(PickupProposalText));
        }

        // First supervised use of shared pocket geometry. One bounded correction,
        // followed by independent verification; never saves offsets or picks parts.
        private static bool IsOpticalPreviewFailure(Exception ex) =>
            ex is PocketGeometryMismatchException || ex is PocketNotObservedException || ex is TapeHoleNotObservedException;

        private sealed class PocketGeometryMismatchException : Exception
        {
            public PocketGeometryMismatchException(string message) : base(message) { }
        }

        private sealed class PocketNotObservedException : InvalidOperationException
        {
            public PocketNotObservedException() : base("No fresh stable pocket within the bounded pickup region.") { }
        }

        private sealed class TapeHoleNotObservedException : InvalidOperationException
        {
            public TapeHoleNotObservedException(string message) : base(message) { }
        }

        private async Task ResolvePickupPhaseAsync(IMachine machine,Action check)
        {
            if(!_proposalRotation.HasValue ||
                !AutoFeederPlacementMath.TryPickupCandidates(_measuredTapeHole,_proposalRotation.Value,
                    CurrentComponentPackage,machine.Settings.WorkAreaSize,out var candidates))
                throw new InvalidOperationException("Cannot calculate package pickup phases.");
            if(candidates.Length==1) return; // Keep the proven 4 mm path unchanged.
            Point2D<double> selected=null;
            foreach(var candidate in candidates.OrderBy(p=>BoardRigidTransform.Distance(p,_proposalNominal)))
            {
                check();
                _proposedPickup=candidate;
                PlacementStatus=$"Checking pocket phase at {FormatGeometry(candidate)}.";
                await NavigateGeometryAsync(GeometryTarget.ProposedPickup,true,check);
                try
                {
                    await CenterPocketAsync(true,check,probeOnly:true);
                }
                catch(PocketNotObservedException)
                {
                    // A timeout is not proof that a pocket is empty. Only a
                    // positively verified candidate may be selected.
                    continue;
                }
                check();
                if(_verifiedPocket==null)
                    throw new InvalidOperationException("Pocket phase evidence unavailable.");
                if(selected!=null)
                    throw new PocketGeometryMismatchException("Both pocket phases detected. Inspect the tape and retry; nothing saved.");
                selected=candidate;
            }
            if(selected==null)
                throw new PocketGeometryMismatchException("Neither pocket phase could be verified. Inspect the tape and vision profile.");
            _proposedPickup=selected;
            PlacementStatus=$"Pocket phase selected at {FormatGeometry(selected)}. Verifying final pickup.";
        }

        private async Task CenterPocketAsync(bool inSequence=false, Action sequenceCheck=null, bool validateOnly=false, SessionTapeCalibration session=null,bool sessionOnly=false,bool probeOnly=false,Point2D<double> validationTarget=null)
        {
            if (!inSequence && (!CanNavigateGeometry() || !ProposedPickupValid())) return;
            sequenceCheck?.Invoke();
            var directValidation=inSequence && validateOnly && validationTarget!=null && sequenceCheck!=null;
            if(!directValidation && !ProposedPickupValid()) throw new InvalidOperationException("No verified pickup proposal.");
            var observationLandmark=directValidation ? FindFeederFiducial().Result : _proposalLandmark;
            var machine=Machine;
            var feeder=Current;
            ClearPresenceDisplay(clearReferences:true);
            _verifiedPocket=null;
            _verifiedAppearance=null;
            _verifiedPresence=PocketPresenceDecision.Ambiguous;
            _verifiedPresenceContext=null;
            _presenceReferenceSource="not taught";
            var expected=validateOnly ? (validationTarget ?? session?.Pickup ?? FindPickLocation().Result) : _proposedPickup;
            var approach=new Point2D<double>(expected.X,expected.Y);
            var package=CurrentComponentPackage;
            var componentId=CurrentComponent?.Id;
            var capture=machine.PositionImageCaptureService;
            var completed=false;
            var opticalFailure=false;
            _placementRunning=true;
            RaiseCanExecuteChanged();
            try
            {
                await WaitGeometryIdleAsync(machine,feeder);
                if (package==null || componentId!=feeder.Component?.Id || machine.CurrentMachineToolHead!=null)
                    throw new InvalidOperationException("Navigate to Proposed Pickup with the assigned package first.");
                ActivatePickupVision(machine);
                var camera=capture.Camera;
                var profile=capture.Profile;
                var scale=camera.EffectivePixelsPerMM;
                var mirrorX=camera.MirrorXAxis; var mirrorY=camera.MirrorYAxis;
                var autoThreshold=profile.AutoThreshold;
                var manualThreshold=profile.PrimaryThreshold;
                var canny=profile.UseCannyEdgeDetection;
                var mask=profile.ApplyMask;
                var invert=profile.Invert;
                var radius=profile.TargetImageRadius;
                var exposure=camera.EffectiveExposure;
                var contrast=camera.EffectiveContrast;
                void Check()
                {
                    RequireGeometryContext(machine,feeder);
                    sequenceCheck?.Invoke();
                    if((!directValidation && !ProposedPickupValid()) || !ReferenceEquals(package,CurrentComponentPackage) ||
                        componentId!=CurrentComponent?.Id || componentId!=feeder.Component?.Id ||
                        !ReferenceEquals(capture,machine.PositionImageCaptureService) ||
                        !ReferenceEquals(camera,capture.Camera) || !ReferenceEquals(profile,capture.Profile) ||
                        !capture.IsCapturing || machine.CurrentMachineToolHead!=null ||
                        !BoardRigidTransform.Finite(scale) || scale<=0 ||
                        Math.Abs(camera.EffectivePixelsPerMM-scale)>0.0001 ||
                        mirrorX!=camera.MirrorXAxis || mirrorY!=camera.MirrorYAxis ||
                        autoThreshold!=profile.AutoThreshold || manualThreshold!=profile.PrimaryThreshold ||
                        canny!=profile.UseCannyEdgeDetection || mask!=profile.ApplyMask || invert!=profile.Invert ||
                        radius!=profile.TargetImageRadius || exposure!=camera.EffectiveExposure || contrast!=camera.EffectiveContrast ||
                        !profile.FindRectangles || !profile.PerformShapeDetection)
                        throw new InvalidOperationException("Pocket calibration context changed.");
                }
                var ready=await capture.EnsureCaptureReadyAsync();
                if(!ready.Successful) throw new InvalidOperationException(ready.ErrorMessage);
                Check();
                if(!inSequence)
                {
                    await PlacementIdleAsync(machine,feeder);
                    Check();
                }
                await using(var light=await machine.BeginTopCameraAcquisitionAsync(30000))
                {
                    machine.SendSafeMoveHeight();
                    await PlacementIdleAsync(machine,feeder);
                    Check(); light.ThrowIfInvalid();
                    for(int attempt=0;attempt<2;attempt++)
                    {
                        var settled=await PlacementIdleAsync(machine,feeder,opticalSettle:true);
                        Check(); light.ThrowIfInvalid();
                        var before=await machine.GetCurrentLocationAsync(5000);
                        Check();
                        if(!before.Successful || !BoardRigidTransform.InWorkArea(before.Result,machine.Settings.WorkAreaSize) ||
                            BoardRigidTransform.Distance(before.Result,approach)>PocketCalibrationObservation.MaxCorrectionMm)
                            throw new InvalidOperationException("Camera is not at the intended proposed pocket.");
                        var epoch=capture.BeginPocketCalibrationObservation();
                        PlacementStatus=attempt==0?"Acquiring fresh stable pocket geometry.":"Verifying pocket after correction.";
                        var clock=System.Diagnostics.Stopwatch.StartNew();
                        PocketCalibrationObservation observation=null;
                        while(clock.ElapsedMilliseconds<PocketCalibrationObservation.DetectionTimeoutMs)
                        {
                            Check(); light.ThrowIfInvalid();
                            var latest=capture.LatestPocketCalibration;
                            if(!machine.Busy && PocketCalibrationObservation.TryTarget(latest,epoch,settled,DateTimeOffset.UtcNow,
                                camera.Id.ToString(),profile.Key,scale,profile.StabilizationCount,before.Result,approach,machine.Settings.WorkAreaSize,out _,out _))
                            { observation=latest; break; }
                            await Task.Delay(50);
                        }
                        if(observation==null) throw new PocketNotObservedException();
                        var after=await machine.GetCurrentLocationAsync(5000);
                        Check(); light.ThrowIfInvalid();
                        var current=capture.LatestPocketCalibration;
                        if(!after.Successful || machine.Busy || BoardRigidTransform.Distance(before.Result,after.Result)>0.02 ||
                            !PocketCalibrationObservation.TryTarget(current,epoch,settled,DateTimeOffset.UtcNow,
                                camera.Id.ToString(),profile.Key,scale,profile.StabilizationCount,after.Result,approach,machine.Settings.WorkAreaSize,out var target,out var residual) ||
                            Math.Abs(current.OffsetXpx-observation.OffsetXpx)/scale>0.075 ||
                            Math.Abs(current.OffsetYpx-observation.OffsetYpx)/scale>0.075)
                            throw new InvalidOperationException("Pocket observation changed before correction.");
                        if(probeOnly)
                        {
                            _verifiedPocket=target; // Fresh, bounded geometry only; no move or presence decision.
                            return;
                        }
                        if(residual<=PocketCalibrationObservation.CenterToleranceMm)
                        {
                            _verifiedPocket=target;
                            _verifiedPresenceContext=PresenceContext(machine,feeder);
                            // Three distinct real frames, all at the verified position.
                            // No occupancy decision based solely on an outline.
                            var samples=new System.Collections.Generic.List<double[]>();
                            var lastAt=DateTimeOffset.MinValue;
                            var presenceClock=System.Diagnostics.Stopwatch.StartNew();
                            while(samples.Count<3 && presenceClock.ElapsedMilliseconds<1200)
                            {
                                Check(); light.ThrowIfInvalid();
                                var fresh=capture.LatestPocketCalibration;
                                if(!machine.Busy && fresh!=null && fresh.CapturedAtUtc>lastAt &&
                                    TapePocketPresence.Valid(fresh.Appearance) &&
                                    PocketCalibrationObservation.TryTarget(fresh,epoch,settled,DateTimeOffset.UtcNow,
                                        camera.Id.ToString(),profile.Key,scale,profile.StabilizationCount,after.Result,approach,
                                        machine.Settings.WorkAreaSize,out var freshTarget,out _) &&
                                    BoardRigidTransform.Distance(freshTarget,target)<=0.075)
                                {
                                    samples.Add(fresh.Appearance);
                                    lastAt=fresh.CapturedAtUtc;
                                }
                                if(samples.Count<3) await Task.Delay(40);
                            }
                            Check(); light.ThrowIfInvalid();
                            var finalPosition=await machine.GetCurrentLocationAsync(5000);
                            Check(); light.ThrowIfInvalid();
                            if(!finalPosition.Successful || machine.Busy ||
                                BoardRigidTransform.Distance(finalPosition.Result,after.Result)>0.02 ||
                                _verifiedPresenceContext!=PresenceContext(machine,feeder))
                                throw new InvalidOperationException("Machine or vision context changed during presence sampling.");
                            if(samples.Count==3 && samples.All(a=>samples.All(b=>TapePocketPresence.Distance(a,b)<=0.045)))
                            {
                                _verifiedAppearance=Enumerable.Range(0,TapePocketPresence.FeatureCount).Select(i=>samples.Average(a=>a[i])).ToArray();
                                var reference=PocketAppearanceReference.Resolve(CurrentComponent?.PocketAppearanceReferences,
                                    CurrentComponentPackage?.PocketAppearanceReferences,_verifiedPresenceContext,out _presenceReferenceSource);
                                if((sessionOnly || session!=null) && SessionCalibrationValid(machine,feeder,session) &&
                                    session.PresenceContext==_verifiedPresenceContext)
                                {
                                    reference.Occupied=session.Occupied??reference.Occupied;
                                    reference.Empty=session.Empty??reference.Empty;
                                    _presenceReferenceSource="session / catalog";
                                }
                                ShowPresenceReferences(reference.Occupied,reference.Empty,_presenceReferenceSource);
                                _verifiedPresence=TapePocketPresence.EvaluateConsensus(samples,reference.Occupied,reference.Empty);
                            }
                            var measuredOffset=target-observationLandmark;
                            PlacementStatus=$"Pocket verified centered: residual {residual:F3} mm; measured pickup offset {FormatGeometry(measuredOffset)} mm. Not saved. {PresenceSummary(_verifiedPresence)}.";
                            break;
                        }
                        if(validateOnly && (validationTarget==null || attempt!=0))
                            throw new PocketGeometryMismatchException($"Pocket outside validation tolerance ({residual:F3} mm); recalibration required.");
                        if(attempt!=0)
                            throw new PocketGeometryMismatchException($"Pocket residual {residual:F3} mm after correction; inspect before retry.");
                        Check(); light.ThrowIfInvalid();
                        if(machine.Busy) throw new InvalidOperationException("Machine became busy before correction.");
                        PlacementStatus=$"Centering pocket: {residual:F3} mm toward {FormatGeometry(target)}.";
                        machine.GotoPoint(target);
                        // The next iteration performs the full optical settle once.
                    }
                }
                completed=true;
            }
            catch(Exception ex)
            {
                if(inSequence) throw;
                opticalFailure=IsOpticalPreviewFailure(ex);
                PlacementStatus="Pocket centering stopped: "+ex.Message;
                machine?.AddStatusMessage(StatusMessageTypes.Warning,PlacementStatus);
            }
            finally
            {
                capture?.BeginPocketCalibrationObservation();
                if(!inSequence)
                {
                    if(completed) ShowVerifiedPresence();
                    if(machine?.Connected==true && !opticalFailure)
                        try { machine.TopLightOn=completed; } catch(Exception ex) { machine.AddStatusMessage(StatusMessageTypes.Warning,ex.Message); }
                    _placementRunning=false;
                    RaiseCanExecuteChanged();
                }
            }
        }

        private static bool IsTapeHoleProfile(string key) =>
            key == VisionProfile.VisionProfile_TapeHoleWhiteTape ||
            key == VisionProfile.VisionProfile_TapeHoleBlackTape ||
            key == VisionProfile.VisionProfile_TapeHoleClearTape;

        // Reuse the existing locator event and stable-circle jog. Centering
        // performs at most one operator-requested correction; calculating
        // pickup requires an independent fresh observation after settling.
        private async Task MeasureTapeHoleAsync(bool center, bool inSequence=false,
            Action sequenceCheck=null, bool calculateAfterCenter=false, Point2D<double> validationHole=null)
        {
            if (!inSequence && !CanNavigateGeometry()) return;
            sequenceCheck?.Invoke();
            var machine = Machine;
            var feeder = Current;
            var generation = Volatile.Read(ref _placementGeneration);
            var slot = feeder.Slot;
            var id = feeder.FeederId;
            _placementRunning = true;
            ClearPickupProposal();
            RaiseCanExecuteChanged();
            try
            {
                await WaitGeometryIdleAsync(machine, feeder);
                if (UseCalculatedGeometry || HasPlacementCandidate)
                    throw new InvalidOperationException("Use saved calibrated geometry and finish landmark calibration first.");
                var capture = machine.PositionImageCaptureService;
                var profile = capture?.Profile;
                var camera = capture?.Camera;
                var scale = camera?.EffectivePixelsPerMM ?? 0;
                var nominal = FindPickLocation();
                var landmark = FindFeederFiducial();
                var approach = validationHole!=null ? InvokeResult<Point2D<double>>.Create(validationHole) : GeometryPoint(GeometryTarget.TapeHole);
                var rotation = GetRail()?.Rotation?.Value;
                var radius = profile?.TargetImageRadius ?? 0;
                if (camera == null || !IsTapeHoleProfile(profile?.Key) || !profile.FindCircles ||
                    !profile.PerformShapeDetection || !BoardRigidTransform.Finite(scale) || scale <= 0 ||
                    !nominal.Successful || !landmark.Successful || !approach.Successful || !rotation.HasValue ||
                    !BoardRigidTransform.Finite(radius) || radius<=0 || machine.CurrentMachineToolHead != null)
                    throw new InvalidOperationException("Navigate to the tape hole with the calibrated position camera first.");

                void Check()
                {
                    RequirePlacementMachine(machine, feeder);
                    sequenceCheck?.Invoke();
                    var currentPickup = FindPickLocation();
                    var currentLandmark = FindFeederFiducial();
                    if (generation != Volatile.Read(ref _placementGeneration) || feeder.Slot != slot || feeder.FeederId != id ||
                        UseCalculatedGeometry || GetRail()?.Rotation?.Value != rotation ||
                        !ReferenceEquals(machine.PositionImageCaptureService, capture) ||
                        !ReferenceEquals(capture.Camera, camera) || !ReferenceEquals(capture.Profile, profile) ||
                        !capture.IsCapturing || Math.Abs(camera.EffectivePixelsPerMM - scale) > 0.0001 ||
                        !profile.FindCircles || !profile.PerformShapeDetection || profile.TargetImageRadius!=radius || machine.CurrentMachineToolHead != null ||
                        !currentPickup.Successful || !currentLandmark.Successful ||
                        BoardRigidTransform.Distance(currentPickup.Result, nominal.Result) > 0.000001 ||
                        BoardRigidTransform.Distance(currentLandmark.Result, landmark.Result) > 0.000001)
                        throw new InvalidOperationException("Tape-hole context changed. Navigate and acquire again.");
                }

                var ready = await capture.EnsureCaptureReadyAsync();
                if (!ready.Successful) throw new InvalidOperationException(ready.ErrorMessage);
                if(!inSequence)
                {
                    await PlacementIdleAsync(machine, feeder);
                    Check();
                }
                // Initial calibration can land between two 4 mm-spaced holes.
                // Keep the detector's uniqueness gate; shift only the camera
                // along the tape to isolate a hole. Validation never searches.
                var allowSearch=center && calculateAfterCenter && validationHole==null;
                var searchApproach=approach.Result;
                var searchIndex=0;
                var corrected=false;
                await using (var light=await machine.BeginTopCameraAcquisitionAsync(allowSearch?45000:30000))
                {
                    while(true)
                    {
                    light.ThrowIfInvalid();
                    var settled = await PlacementIdleAsync(machine, feeder, opticalSettle: true);
                    Check();
                    var before = await machine.GetCurrentLocationAsync(5000);
                    Check();
                    if (!before.Successful || !BoardRigidTransform.InWorkArea(before.Result, machine.Settings.WorkAreaSize))
                        throw new InvalidOperationException("Cannot verify camera position.");
                    capture.ResetDetections();
                    var handler = new FeederFiducialObservationHandler(capture, profile, scale, settled);
                    var acquisitionMs=searchIndex>0 && !corrected?5000:10000;
                    _locatorViewModel.RegisterCircleLocatedHandler(handler, acquisitionMs);
                    FiducialCircleObservation observation;
                    try
                    {
                        PlacementStatus = corrected ? "Verifying tape-hole center after correction." :
                            searchIndex==0 ? "Acquiring a fresh stable tape-hole center." :
                            $"Acquiring tape hole at alternate approach {searchIndex}/2.";
                        var completed = await Task.WhenAny(handler.Completion.Task, Task.Delay(acquisitionMs+1000));
                        observation = completed == handler.Completion.Task ? await handler.Completion.Task : null;
                    }
                    finally { _locatorViewModel.UnregisterCircleLocatedHandler(handler); }
                    Check();
                    light.ThrowIfInvalid();
                    var after = await machine.GetCurrentLocationAsync(5000);
                    Check();
                    if (!after.Successful || machine.Busy ||
                        BoardRigidTransform.Distance(before.Result, after.Result) > 0.02)
                        throw new InvalidOperationException("Camera position changed during tape-hole observation.");
                    if (!FiducialCalibrationGate.TryQualify(observation, profile.Key, scale, settled, DateTimeOffset.UtcNow, out _) ||
                        !AutoFeederPlacementMath.TryMeasureCalibrationHole(after.Result,approach.Result,searchApproach,
                            observation,scale,profile.HoughCirclesMinRadius,profile.HoughCirclesMaxRadius,
                            machine.Settings.WorkAreaSize,radius,validationHole!=null,out var hole,out var residual))
                    {
                        if(allowSearch && !corrected)
                        {
                            Point2D<double> next=null;
                            while(searchIndex<2 && next==null)
                            {
                                searchIndex++;
                                AutoFeederPlacementMath.TryTapeHoleSearchPoint(approach.Result,rotation.Value,
                                    searchIndex,radius,machine.Settings.WorkAreaSize,out next);
                            }
                            if(next!=null)
                            {
                                Check(); light.ThrowIfInvalid();
                                searchApproach=next;
                                PlacementStatus=$"Tape hole not isolated. Searching {FormatGeometry(next)}.";
                                machine.SendSafeMoveHeight();
                                await PlacementIdleAsync(machine,feeder);
                                Check(); light.ThrowIfInvalid();
                                machine.GotoPoint(next);
                                await PlacementIdleAsync(machine,feeder);
                                Check(); light.ThrowIfInvalid();
                                continue;
                            }
                        }
                        throw new TapeHoleNotObservedException(allowSearch
                            ? "No fresh stable tape hole at the nominal or alternate approaches. Inspect tape and calculated pickup."
                            : $"No fresh stable tape hole within {AutoFeederPlacementMath.TapeHoleAcquisitionRadius(radius,validationHole!=null):F2} mm of the estimated reference.");
                    }
                    if (center && !corrected && residual>0.075)
                    {
                        Check(); light.ThrowIfInvalid();
                        var jog = capture.TryJogToObservedCircle(observation.TrackId,
                            Math.Round(observation.OffsetXpx / scale, 1), -Math.Round(observation.OffsetYpx / scale, 1), profile.Key);
                        if (!jog.Successful) throw new InvalidOperationException(jog.ErrorMessage);
                        corrected=true;
                        if(calculateAfterCenter) continue; // next iteration verifies after the move
                        await PlacementIdleAsync(machine, feeder, opticalSettle: true);
                    }
                    if(center && !calculateAfterCenter)
                    {
                        PlacementStatus = $"Tape-hole centering completed (initial residual {residual:F3} mm). Calculate Pickup to verify a fresh center.";
                    }
                    else
                    {
                        if (validationHole==null && residual > 0.20)
                            throw new InvalidOperationException($"Tape hole residual {residual:F3} mm exceeds 0.20 mm. Center on Tape Hole again.");
                        if (!AutoFeederPlacementMath.TryPickupCandidates(hole, rotation.Value, CurrentComponentPackage,
                            machine.Settings.WorkAreaSize, out var candidates))
                            throw new InvalidOperationException("Missing package tape geometry or proposed pickup outside work area.");
                        _measuredTapeHole = hole;
                        _proposedPickup = candidates.OrderBy(p=>BoardRigidTransform.Distance(p,nominal.Result)).First();
                        _proposalNominal = new Point2D<double>(nominal.Result.X, nominal.Result.Y);
                        _proposalLandmark = new Point2D<double>(landmark.Result.X, landmark.Result.Y);
                        _proposalMachine = machine;
                        _proposalFeeder = feeder;
                        _proposalGeneration = generation;
                        _proposalRotation = rotation;
                        _proposalId = id;
                        _proposalSlot = slot;
                        PlacementStatus = $"Tape hole verified, residual {residual:F3} mm. Pickup proposed, not saved. Verify the intended pocket.";
                    }
                    break;
                    }
                }
                if(!inSequence)
                {
                    // Lease ended: explicit short preview only, no indefinite light.
                    await PlacementIdleAsync(machine, feeder);
                    Check();
                    machine.TopLightOn = true;
                }
            }
            catch (Exception ex)
            {
                ClearPickupProposal();
                if(inSequence) throw;
                if (machine?.Connected == true && !IsOpticalPreviewFailure(ex))
                    try { machine.TopLightOn = false; } catch (Exception lightError) { machine.AddStatusMessage(StatusMessageTypes.Warning, lightError.Message); }
                PlacementStatus = "Tape-hole procedure stopped: " + ex.Message;
                machine?.AddStatusMessage(StatusMessageTypes.Warning, PlacementStatus);
            }
            finally { if(!inSequence) { _placementRunning = false; RaiseCanExecuteChanged(); } }
        }

        private void ActivateTapeHoleVision(IMachine machine)
        {
            var capture = machine.PositionImageCaptureService;
            var color = PickupTapeColor();
            var key = color == TapeColors.Black ? VisionProfile.VisionProfile_TapeHoleBlackTape :
                color == TapeColors.Clear ? VisionProfile.VisionProfile_TapeHoleClearTape :
                VisionProfile.VisionProfile_TapeHoleWhiteTape;
            machine.SetVisionProfile(CameraTypes.Position, key);
            var profile = capture.Camera.CurrentVisionProfile;
            if (profile?.Key != key)
                throw new InvalidOperationException("Tape-hole profile unavailable: " + key);
            profile.FindCircles = true;
            profile.FindRectangles = false;
            profile.PerformShapeDetection = true;
            profile.ApplyThreshold = true;
            capture.ResetDetections();
            RaisePropertyChanged(nameof(ActiveVisionProfileSummary));
        }

        // Inspection only: the operator selects the physical sprocket hole.
        // No feeder advance, camera move, or calibration persistence is allowed here.
        private async Task InspectTapeHoleAsync()
        {
            if (!CanNavigateGeometry()) return;
            var machine = Machine;
            var feeder = Current;
            _placementRunning = true;
            RaiseCanExecuteChanged();
            try
            {
                await WaitGeometryIdleAsync(machine, feeder);
                var capture = machine.PositionImageCaptureService;
                if (capture?.Camera?.CameraType?.Value != CameraTypes.Position ||
                    machine.CurrentMachineToolHead != null)
                    throw new InvalidOperationException("Navigate to the pickup with the position camera first.");
                ActivateTapeHoleVision(machine);
                var ready = await capture.EnsureCaptureReadyAsync();
                if (!ready.Successful) throw new InvalidOperationException(ready.ErrorMessage);
                await WaitGeometryIdleAsync(machine, feeder);
                machine.TopLightOn = true;
                PlacementStatus = "Tape-hole inspection: identify the 1.5 mm sprocket hole. Adjust threshold and inspect the circle. No pickup correction measured or saved.";
            }
            catch (Exception ex)
            {
                if (machine?.Connected == true)
                    try { machine.TopLightOn = false; } catch (Exception lightError) { machine.AddStatusMessage(StatusMessageTypes.Warning, lightError.Message); }
                PlacementStatus = "Tape-hole inspection unavailable: " + ex.Message;
            }
            finally { _placementRunning = false; RaiseCanExecuteChanged(); }
        }

        private async Task PreviewGeometryAsync()
        {
            if (!CanNavigateGeometry()) return;
            var machine = Machine;
            var feeder = Current;
            _placementRunning = true;
            RaiseCanExecuteChanged();
            try
            {
                await WaitGeometryIdleAsync(machine, feeder);
                var capture = machine.PositionImageCaptureService;
                if (capture?.Camera?.CameraType?.Value != CameraTypes.Position)
                    throw new InvalidOperationException("Position camera unavailable.");
                var ready = await capture.EnsureCaptureReadyAsync();
                if (!ready.Successful) throw new InvalidOperationException(ready.ErrorMessage);
                await WaitGeometryIdleAsync(machine, feeder);
                machine.TopLightOn = true;
                PlacementStatus = "Position camera preview requested (5-minute inactivity timeout).";
            }
            catch (Exception ex) { PlacementStatus = "Preview unavailable: " + ex.Message; }
            finally { _placementRunning = false; RaiseCanExecuteChanged(); }
        }

        public RelayCommand GoToRailReferenceCommand { get; }
        public RelayCommand GoToSlotOriginCommand { get; }
        public RelayCommand GoToCalculatedFiducialCommand { get; }
        public RelayCommand GoToCalculatedPickupCommand { get; }
        public RelayCommand RefreshGeometryCommand { get; }
        public RelayCommand PreviewGeometryCommand { get; }
        public RelayCommand InspectTapeHoleCommand { get; }
        public RelayCommand GoToTapeHoleCommand { get; }
        public RelayCommand CenterTapeHoleCommand { get; }
        public RelayCommand CalculatePickupCommand { get; }
        public RelayCommand GoToProposedPickupCommand { get; }
        public RelayCommand CenterPocketCommand { get; }
        public RelayCommand CalibratePickupCommand { get; }
        public RelayCommand CalibrateFeederCommand { get; }
        public RelayCommand ValidateFeederCommand { get; }
        public RelayCommand TeachOccupiedCommand { get; }
        public RelayCommand TeachEmptyCommand { get; }
        public RelayCommand TurnOffPreviewLightCommand { get; }

        public async void GoToFeederFiducial()
        {
            if (_placementRunning || _saving) return;
            var machine = Machine;
            var feeder = Current;
            var result = FindFeederFiducial();
            try
            {
                RequirePlacementMachine(machine, feeder);
                if (!result.Successful || !BoardRigidTransform.InWorkArea(result.Result, machine.Settings.WorkAreaSize))
                    throw new InvalidOperationException("Invalid or out-of-bounds feeder fiducial target.");
                _placementRunning = true;
                RaiseCanExecuteChanged();
                await PlacementIdleAsync(machine, feeder);
                machine.SendSafeMoveHeight();
                await PlacementIdleAsync(machine, feeder);
                await machine.MoveToCameraAsync();
                await PlacementIdleAsync(machine, feeder);
                if (machine.CurrentMachineToolHead != null) throw new InvalidOperationException("Camera navigation unavailable.");
                machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_FeederFiducial);
                machine.GotoPoint(result.Result);
                await PlacementIdleAsync(machine, feeder);
                PlacementStatus = "At saved/estimated feeder fiducial. Enable timed camera preview to inspect.";
            }
            catch (Exception ex) { PlacementStatus = ex.Message; machine?.AddStatusMessage(StatusMessageTypes.Warning, ex.Message); }
            finally { _placementRunning = false; RaiseCanExecuteChanged(); }
        }

        private bool ValidCurrent => Current != null && Current.Slot > 0 && Current.Slot < 255;
        public bool ConfiguredFeedUncertain => ValidCurrent && PhotonFeederViewModel.IsFeedPositionUncertain((byte)Current.Slot);
        public RelayCommand RecoverFeedCommand { get; }

        private async Task RecoverConfiguredFeedAsync()
        {
            if(!CanTestConfigured() || !ConfiguredFeedUncertain) return;
            var machine=Machine;
            var feeder=Current;
            _placementRunning=true;
            RaiseCanExecuteChanged();
            try
            {
                RequirePlacementMachine(machine,feeder);
                ClearPickupProposal();
                _sessionTapeCalibration=null;
                var result=await PhotonFeederViewModel.ReconcileFeedAsync((byte)feeder.Slot,feeder.FeederId);
                if(!result.Successful) throw new InvalidOperationException(result.ErrorMessage);
                RequirePlacementMachine(machine,feeder);
                result=await PhotonFeederViewModel.InitializeFeederAsync((byte)feeder.Slot,feeder.FeederId);
                if(!result.Successful) throw new InvalidOperationException(result.ErrorMessage);
                PlacementStatus="Feed error cleared; feeder initialized. Validate tape before pickup.";
            }
            catch(Exception ex) { PlacementStatus="Feed recovery stopped: "+ex.Message; }
            finally
            {
                _placementRunning=false;
                RaisePropertyChanged(nameof(ConfiguredFeedUncertain));
                RaisePropertyChanged(nameof(ConfiguredFeederStatus));
                RaiseCanExecuteChanged();
            }
        }

        public string ConfiguredFeederStatus
        {
            get
            {
                if (!ValidCurrent) return "No valid configured slot.";
                var found = PhotonFeederViewModel.DiscoveredFeeders.FirstOrDefault(f => f.Slot == Current.Slot);
                if (found == null) return PhotonFeederViewModel.GetDiscoveryStatus((byte)Current.Slot);
                if (!string.Equals(found.Address, Current.FeederId, StringComparison.OrdinalIgnoreCase)) return "Mismatched feeder: " + found.Address;
                if(ConfiguredFeedUncertain) return "Feed completion unconfirmed. Inspect tape/peel, then Reset feed error.";
                return PhotonFeederViewModel.IsInitialized((byte)Current.Slot, Current.FeederId)
                    ? "Discovered and initialized" : "Discovered; initialize feeder.";
            }
        }
        private bool CanTestConfigured() => !ManualSourceLocked && !_placementRunning && !_saving && ValidCurrent && Machine != null && Machine.Connected &&
            Machine.Mode == OperatingMode.Manual && !Machine.IsLocating &&
            !PhotonFeederViewModel.IsBusBusy &&
            PhotonFeederViewModel.DiscoveredFeeders.Any(f => f.Slot == Current.Slot && string.Equals(f.Address, Current.FeederId, StringComparison.OrdinalIgnoreCase));
        private bool CanMoveConfigured() => CanTestConfigured() && PhotonFeederViewModel.IsInitialized((byte)Current.Slot, Current.FeederId) &&
            LagoVista.PickAndPlace.LumenSupport.PhotonProtocolHandler.TryEncodeDistance(PhotonFeederViewModel.ManualDistance, out _);
        public RelayCommand ForwardPocketCommand { get; }
        public RelayCommand BackPocketCommand { get; }

        private bool TryPocketPitch(out double pitch)
        {
            pitch=0;
            if (!ValidCurrent || CurrentComponent?.Id!=Current.Component?.Id || Current.Component==null ||
                CurrentComponentPackage==null) return false;
            pitch=CurrentComponentPackage.CustomTapePitch??CurrentComponentPackage.SpacingX??0;
            return BoardRigidTransform.Finite(pitch) && pitch>0 &&
                LagoVista.PickAndPlace.LumenSupport.PhotonProtocolHandler.TryEncodeDistance(pitch,out _);
        }

        private bool CanMovePocket() => CanTestConfigured() &&
            PhotonFeederViewModel.IsInitialized((byte)Current.Slot,Current.FeederId) &&
            TryPocketPitch(out _);

        private async Task TestConfiguredAsync(bool? forward,bool onePocket=false)
        {
            if (forward.HasValue ? !(onePocket?CanMovePocket():CanMoveConfigured()) : !CanTestConfigured()) return;
            if (Machine.Busy || Machine.ToSendQueueCount != 0 || Machine.UnacknowledgedBytesSent != 0)
            {
                PhotonFeederViewModel.Status = "Machine is busy. No feeder command sent; try again when idle.";
                return;
            }
            var feeder = Current;
            var machine = Machine;
            var distance = PhotonFeederViewModel.ManualDistance;
            if(onePocket && !TryPocketPitch(out distance)) return;
            _placementRunning=true;
            ClearPickupProposal();
            _verifiedAppearance=null;
            _verifiedPresence=PocketPresenceDecision.Ambiguous;
            _verifiedPresenceContext=null;
            RaiseCanExecuteChanged();
            try
            {
                if(onePocket) RequirePlacementMachine(machine,feeder);
                if(machine.Busy || machine.ToSendQueueCount!=0 || machine.UnacknowledgedBytesSent!=0)
                    throw new InvalidOperationException("Machine became busy before feeder movement.");
                var action=!forward.HasValue?"Initialize":forward.Value?"Forward":"Back";
                PlacementStatus=$"Slot {feeder.Slot}: {action}"+(forward.HasValue?$" {distance:F2} mm":"")+"...";
                var result = !forward.HasValue ? await PhotonFeederViewModel.InitializeFeederAsync((byte)feeder.Slot, feeder.FeederId) :
                    forward.Value ? await PhotonFeederViewModel.AdvanceFeed((byte)feeder.Slot, distance, feeder.FeederId) :
                    await PhotonFeederViewModel.RetractFeed((byte)feeder.Slot, distance, feeder.FeederId);
                if (!result.Successful)
                    throw new InvalidOperationException(result.ErrorMessage);
                PlacementStatus=$"Slot {feeder.Slot}: {action} confirmed"+(forward.HasValue?$" ({distance:F2} mm)":"")+". Validate feeder before pickup.";
            }
            catch(Exception ex)
            {
                PhotonFeederViewModel.Status=ex.Message;
                PlacementStatus="Feeder operation stopped: "+ex.Message;
            }
            finally
            {
                _placementRunning=false;
                RaiseCanExecuteChanged();
            }
        }
        public Task<InvokeResult> InitializeFeederAsync() => !ValidCurrent ? Task.FromResult(InvokeResult.FromError("No valid feeder selected.")) :
            PhotonFeederViewModel.InitializeFeederAsync((byte)Current.Slot, Current.FeederId);
        public Task<InvokeResult> AdvanceFeedAsync() => ManualSourceLocked || !TryPocketPitch(out var pitch)
            ? Task.FromResult(InvokeResult.FromError("Valid feeder and assigned component pitch required."))
            : PhotonFeederViewModel.AdvanceFeed((byte)Current.Slot,pitch,Current.FeederId);
        public Task<InvokeResult> RetractFeedAsync() => ManualSourceLocked || !TryPocketPitch(out var pitch)
            ? Task.FromResult(InvokeResult.FromError("Valid feeder and assigned component pitch required."))
            : PhotonFeederViewModel.RetractFeed((byte)Current.Slot,pitch,Current.FeederId);

        public InvokeResult<Point2D<double>> FindFeederFiducial(string autoFeederId)
        {
            Current = Feeders.SingleOrDefault(fdr => fdr.Id == autoFeederId);
            if(Current == null)
            {
                return InvokeResult<Point2D<double>>.FromError($"Could find find auto feeder with id {autoFeederId}");
            }

            return FindFeederFiducial();
        }

        public InvokeResult<Point2D<double>> FindPickLocation(string autoFeederId)
        {
            Current = Feeders.SingleOrDefault(fdr => fdr.Id == autoFeederId);
            if (Current == null)
            {
                return InvokeResult<Point2D<double>>.FromError($"Could find find auto feeder with id {autoFeederId}");
            }

            return FindPickLocation();
        }


        public InvokeResult<Point2D<double>> FindPickLocation()
        {
            var origin = GetCurrentFeederOrigin();
            if (origin.Successful)
            {
                if (!BoardRigidTransform.Valid(Current.FiducialOffset) || !BoardRigidTransform.Valid(Current.PickOffset))
                    return InvokeResult<Point2D<double>>.FromError("Feeder fiducial or pickup offset is missing.");
                var pickLocation = (origin.Result + Current.FiducialOffset + Current.PickOffset).Round(2);
                return InvokeResult<Point2D<double>>.Create(pickLocation);
            }
            else
                return origin;

        }

        public void GoToPickLocation()
        {
            var result = FindPickLocation();
            if(result.Successful)
            {
                if (CurrentComponentPackage != null)
                {
                    var tapeColor = CurrentComponentPackage.TapeColor.Value;
                    if(!EntityHeader.IsNullOrEmpty(CurrentComponent.TapeColor))
                    {
                        tapeColor = CurrentComponent.TapeColor.Value;
                    }

                    switch (tapeColor)
                    {
                        case TapeColors.Clear:
                            Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInClearTape);
                            break;
                        case TapeColors.Black:
                            Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInBlackTape);
                            break;
                        case TapeColors.White:
                            Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape);
                            break;

                    }
                }
                else
                    Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_PartInWhiteTape);

                Machine.GotoPoint(result.Result);
            //    MachineConfiguration.PositioningCamera.CurrentVisionProfile = MachineConfiguration.PositioningCamera.VisionProfiles.FirstOrDefault(prf => prf.Key == VisionProfile.VisionProfile_SquarePart);
            }
            else
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, result.ErrorMessage);
            }
        }


        private bool _placementRunning, _saving;
        private int _placementGeneration;
        private Point2D<double> _placementCandidate, _placementOrigin, _placementPrevious;
        private AutoFeeder _placementFeeder;
        private IMachine _placementMachine;
        private int _placementSlot;
        private string _placementId;
        private MachineFeederRail _placementRail;
        private double? _placementRailPitch;
        private FeederRotations? _placementRailRotation;
        private int? _placementRailCount;

        private bool TryRailReferenceCandidate(out Point2D<double> candidate)
        {
            candidate = null;
            var rail = GetRail();
            return HasPlacementCandidate && rail != null && ReferenceEquals(rail, _placementRail) &&
                Current?.Slot == rail.SlotStartIndex && Current.Slot == _placementSlot &&
                rail.SlotWidth == _placementRailPitch && rail.Rotation?.Value == _placementRailRotation &&
                rail.NumberSlots == _placementRailCount &&
                BoardRigidTransform.Valid(rail.FirstFeederOrigin) &&
                BoardRigidTransform.Distance(rail.FirstFeederOrigin, _placementOrigin) <= 0.000001 &&
                BoardRigidTransform.Valid(Current.FiducialOffset) &&
                BoardRigidTransform.Distance(Current.FiducialOffset, _placementPrevious) <= 0.000001 &&
                TryNominalLandmark(out var nominal) &&
                AutoFeederPlacementMath.TryBackfillFirstSlot(rail.FirstFeederOrigin, _placementCandidate,
                    nominal, Current.Slot, rail.SlotStartIndex, Machine?.Settings?.WorkAreaSize, out candidate);
        }
        public bool HasRailReferenceCandidate => TryRailReferenceCandidate(out _);
        public string RailReferenceCandidateText => TryRailReferenceCandidate(out var p)
            ? $"Proposed rail reference: {FormatGeometry(p)} (shift {BoardRigidTransform.Distance(p, _placementOrigin):F3} mm). Uses half feeder width and template rail-to-landmark Y; affects every slot on this rail."
            : "Rail reference adjustment requires a measured first slot and its original template.";
        public RelayCommand SaveRailReferenceCommand { get; }

        private async Task SaveRailReferenceAsync()
        {
            if (PlacementBusy || !TryRailReferenceCandidate(out var candidate)) return;
            var machine = Machine;
            var feeder = Current;
            var rail = GetRail();
            var previous = rail.FirstFeederOrigin;
            var applied = false;
            var railSaved = false;
            var rebasePending = false;
            _saving = true;
            RaiseCanExecuteChanged();
            try
            {
                RequirePlacementMachine(machine, feeder);
                if (machine.AreSettingsLocked || !ReferenceEquals(machine, _placementMachine) ||
                    !ReferenceEquals(feeder, _placementFeeder) || feeder.FeederId != _placementId)
                    throw new InvalidOperationException("Calibration context changed or settings locked.");
                await PlacementIdleAsync(machine, feeder);
                if (!TryRailReferenceCandidate(out var rechecked) ||
                    BoardRigidTransform.Distance(candidate, rechecked) > 0.000001 ||
                    machine.AreSettingsLocked || !ReferenceEquals(machine, _placementMachine) ||
                    !ReferenceEquals(feeder, _placementFeeder) || feeder.FeederId != _placementId)
                    throw new InvalidOperationException("Rail or calibration context changed.");
                rail.FirstFeederOrigin = candidate;
                applied = true;
                var result = await MachineRepo.SaveCurrentMachineAsync();
                if (!result.Successful) throw new InvalidOperationException(result.ErrorMessage);
                railSaved = true;
                // A previously calibrated first feeder has absorbed the rail error.
                // Rebase its offset to preserve the measured absolute XY. The
                // machine and feeder are separate cloud records; explicitly stage
                // the feeder write rather than pretend the two saves are atomic.
                var rebased = _placementOrigin + _placementCandidate - candidate;
                if (BoardRigidTransform.Distance(rebased, feeder.FiducialOffset) > 0.000001)
                {
                    _placementOrigin = new Point2D<double>(candidate.X, candidate.Y);
                    _placementCandidate = rebased;
                    _placementRail = null; // Rail correction is already persisted.
                    rebasePending = true;
                    LandmarkState = "Rail saved - feeder offset pending";
                    PlacementStatus = $"Rail {rail.Name} reference saved at {FormatGeometry(candidate)}. Resetting reference feeder correction to zero. Other feeder offsets unchanged.";
                }
                else
                {
                    ClearPlacementCandidate();
                    LandmarkState = "Rail reference saved";
                    PlacementStatus = $"Rail {rail.Name} reference saved at {FormatGeometry(candidate)}. Feeder offsets and slot numbering unchanged.";
                }
            }
            catch (Exception ex)
            {
                if (applied && !railSaved) rail.FirstFeederOrigin = previous;
                LandmarkState = "Save failed";
                PlacementStatus = "Rail reference save failed: " + ex.Message + ". Previous origin retained locally; reload if server outcome is uncertain.";
                machine?.AddStatusMessage(StatusMessageTypes.Warning, PlacementStatus);
            }
            finally { _saving = false; NotifyGeometryChanged(); RaiseCanExecuteChanged(); }
            // Separate existing cloud writes; if the feeder write fails the
            // staged rebase remains available for explicit retry, not re-calibration.
            if (railSaved && rebasePending)
            {
                await SaveCoreAsync(true);
                if (!HasPlacementCandidate && ReferenceEquals(Current, feeder))
                {
                    LandmarkState = "Rail reference saved";
                    PlacementStatus = $"Rail {rail.Name} saved at {FormatGeometry(candidate)}; reference feeder calibration correction reset to zero.";
                }
                else if (ReferenceEquals(Current, feeder))
                {
                    LandmarkState = "Rail saved - feeder offset pending";
                    PlacementStatus = "Rail saved, but reference feeder reset not confirmed. Retry Save Feeder Offset before using this feeder. " + PlacementStatus;
                }
            }
        }
        private string _landmarkState = "Not measured";
        public string LandmarkState
        {
            get => _landmarkState;
            private set => Set(ref _landmarkState, value);
        }
        public string LandmarkResult => HasPlacementCandidate
            ? $"Measured XY: {FormatGeometry(_placementOrigin + _placementCandidate)} | Correction: {FormatGeometry(_placementCandidate - _placementPrevious)} mm"
            : "No unsaved landmark measurement.";
        private string _placementStatus = "Select a saved feeder, then calibrate its landmark.";
        public ObservableCollection<string> PlacementMessages { get; } = new ObservableCollection<string>();
        public string PlacementStatus
        {
            get => _placementStatus;
            private set
            {
                Set(ref _placementStatus, value);
                PlacementMessages.Insert(0, $"{DateTime.Now:HH:mm:ss}  {value}");
                if (PlacementMessages.Count > 100) PlacementMessages.RemoveAt(PlacementMessages.Count - 1);
            }
        }
        public bool PlacementBusy => _placementRunning || _saving;
        public bool HasPlacementCandidate => _placementCandidate != null;
        public RelayCommand SavePlacementCommand { get; }

        protected override void RaiseCanExecuteChanged()
        {
            base.RaiseCanExecuteChanged();
            RaisePropertyChanged(nameof(PickupProposalText));
            RaisePropertyChanged(nameof(ActiveVisionProfileSummary));
            RaisePropertyChanged(nameof(PlacementBusy));
            RaisePropertyChanged(nameof(LandmarkResult));
            RaisePropertyChanged(nameof(HasPlacementCandidate));
            RaisePropertyChanged(nameof(HasRailReferenceCandidate));
            RaisePropertyChanged(nameof(RailReferenceCandidateText));
            RaisePropertyChanged(nameof(GeometryPreflight));
        }

        public void ResetPlacementDialog()
        {
            if (PlacementBusy) return;
            ClearPlacementCandidate();
            PlacementMessages.Clear();
            PlacementStatus = "Select a saved feeder, unlock settings and press Calibrate Landmark.";
            RaiseCanExecuteChanged();
        }

        private void ClearPlacementCandidate()
        {
            _sessionTapeCalibration=null;
            ClearPresenceDisplay(clearReferences:true);
            if (_placementCandidate != null)
                PlacementStatus = "Unsaved placement candidate cleared; calibrate again before saving.";
            Interlocked.Increment(ref _placementGeneration);
            Machine?.PositionImageCaptureService?.SetComponentRectangleExpectation(null);
            ClearPickupProposal();
            _placementCandidate = null;
            _placementFeeder = null;
            _placementMachine = null;
            _placementRail = null;
            LandmarkState = "Not measured";
            RaisePropertyChanged(nameof(LandmarkResult));
            RaisePropertyChanged(nameof(HasPlacementCandidate));
            RaisePropertyChanged(nameof(HasRailReferenceCandidate));
            RaisePropertyChanged(nameof(RailReferenceCandidateText));
        }

        private bool CanCalibratePlacement() => !_placementRunning && !_saving && ValidCurrent && _isEding &&
            Machine != null && Machine.Connected && !Machine.AreSettingsLocked &&
            Machine.Mode == OperatingMode.Manual && Machine.WasMachineHomed && Machine.WasMachinOriginCalibrated &&
            !Machine.IsLocating && !PhotonFeederViewModel.IsBusBusy;

        private void RequirePlacementMachine(IMachine machine, AutoFeeder feeder, bool noLocator = true)
        {
            if (machine == null || !ReferenceEquals(machine, Machine) || !ReferenceEquals(machine, MachineRepo.CurrentMachine) ||
                feeder == null || !ReferenceEquals(feeder, Current) || feeder.Machine?.Id != machine.Settings?.Id ||
                !machine.Connected || !machine.WasMachineHomed || !machine.WasMachinOriginCalibrated ||
                machine.Mode != OperatingMode.Manual || machine.LeftVacuumPump || machine.RightVacuumPump ||
                PhotonFeederViewModel.IsBusBusy || (noLocator && (machine.IsLocating || _locatorViewModel.IsLocating)))
                throw new InvalidOperationException("Requires selected feeder on the connected, homed, origin-calibrated Manual machine, vacuum off and no conflicting operation.");
        }

        private async Task<DateTimeOffset> PlacementIdleAsync(IMachine machine, AutoFeeder feeder, bool opticalSettle = false)
        {
            RequirePlacementMachine(machine, feeder);
            var idle = await machine.SpinUntilIdleAsync(10000);
            if (!idle.Successful) throw new InvalidOperationException(idle.ErrorMessage);
            int quiet = 0;
            for (int n = 0; n < 50; n++)
            {
                RequirePlacementMachine(machine, feeder);
                quiet = machine.Busy ? 0 : quiet + 1;
                if (quiet >= (opticalSettle ? 11 : 1)) return DateTimeOffset.UtcNow;
                await Task.Delay(100);
            }
            throw new InvalidOperationException("Machine did not settle.");
        }

        public Task CalibrateFeederPlacementAsync() => CalibrateFeederPlacementAsync(false);

        private async Task CalibrateFeederPlacementAsync(bool useNominalApproach, bool previewAfterMeasurement=true)
        {
            if (!CanCalibratePlacement()) return;
            var machine = Machine;
            var feeder = Current;
            var slot = feeder.Slot;
            var id = feeder.FeederId;
            _placementRunning = true;
            ClearPlacementCandidate();
            PlacementMessages.Clear();
            LandmarkState = "Measuring";
            PlacementStatus = $"Starting placement calibration for {feeder.Name}, slot {slot}, expected ID {id}.";
            var generation = Volatile.Read(ref _placementGeneration);
            RaiseCanExecuteChanged();
            try
            {
                RequirePlacementMachine(machine, feeder);
                var origin = GetCurrentFeederOrigin();
                var approach = useNominalApproach ? FindNominalGeometry(false) : FindFeederFiducial();
                if (!origin.Successful || !approach.Successful ||
                    !BoardRigidTransform.InWorkArea(approach.Result, machine.Settings.WorkAreaSize))
                    throw new InvalidOperationException("Invalid feeder rail or fiducial target.");
                var previous = new Point2D<double>(feeder.FiducialOffset.X, feeder.FiducialOffset.Y);
                await PlacementIdleAsync(machine, feeder);
                if (generation != Volatile.Read(ref _placementGeneration))
                    throw new InvalidOperationException("Calibration context changed.");
                PlacementStatus = "Preparing position camera for optical measurement. Feeder communication is not required.";
                var capture = machine.PositionImageCaptureService;
                if (capture?.Camera?.CameraType?.Value != CameraTypes.Position)
                    throw new InvalidOperationException("Position camera unavailable.");
                machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_FeederLandmark);
                // Earlier navigation may have created an unconfigured profile.
                // Initialize it only if detection was never enabled.
                var selectedProfile = capture.Camera.CurrentVisionProfile;
                if (selectedProfile?.Key == VisionProfile.VisionProfile_FeederLandmark &&
                    (!selectedProfile.FindCircles || !selectedProfile.PerformShapeDetection))
                    FeederLandmarkGeometry.InitializeProfile(selectedProfile);
                var ready = await capture.EnsureCaptureReadyAsync();
                if (!ready.Successful) throw new InvalidOperationException(ready.ErrorMessage);
                var profile = capture.Profile;
                var camera = capture.Camera;
                var scale = camera.EffectivePixelsPerMM;
                if (profile?.Key != VisionProfile.VisionProfile_FeederLandmark || !profile.PerformShapeDetection ||
                    !profile.FindCircles || !BoardRigidTransform.Finite(scale) || scale <= 0 ||
                    !BoardRigidTransform.Finite(profile.ErrorToleranceMM) || profile.ErrorToleranceMM <= 0 ||
                    !BoardRigidTransform.Finite(profile.TargetImageRadius) || profile.TargetImageRadius <= 0 ||
                    !BoardRigidTransform.Finite(profile.HoughCirclesMinRadius) || !BoardRigidTransform.Finite(profile.HoughCirclesMaxRadius) ||
                    profile.HoughCirclesMinRadius <= 0 || profile.HoughCirclesMaxRadius <= profile.HoughCirclesMinRadius ||
                    profile.StabilizationCount < 2)
                    throw new InvalidOperationException("Feeder Landmark profile requires calibrated scale, circle detection, radius range and stabilization.");
                var tolerance = profile.ErrorToleranceMM;
                var radius = profile.TargetImageRadius;
                var min = profile.HoughCirclesMinRadius;
                var max = profile.HoughCirclesMaxRadius;
                var count = profile.StabilizationCount;
                var threshold = profile.PrimaryThreshold;
                var auto = profile.AutoThreshold;
                var invert = profile.Invert;
                var exposure = camera.EffectiveExposure;
                var centerDiameter = profile.FeederLandmarkCenterDotDiameterMm;
                var sideDiameter = profile.FeederLandmarkSideDotDiameterMm;
                var spacing = profile.FeederLandmarkCenterToSideSpacingMm;
                var rail = GetRail();
                var railId = rail?.Id;
                var railStart = rail?.SlotStartIndex;
                var railPitch = rail?.SlotWidth;
                var railRotation = rail?.Rotation?.Value;
                // The acquisition supersedes the idle preview without an OFF pulse.
                await PlacementIdleAsync(machine, feeder);
                void Check()
                {
                    RequirePlacementMachine(machine, feeder);
                    var actualOrigin = GetCurrentFeederOrigin();
                    if (generation != Volatile.Read(ref _placementGeneration) ||
                        feeder.Slot != slot || feeder.FeederId != id || machine.AreSettingsLocked ||
                        !actualOrigin.Successful || BoardRigidTransform.Distance(actualOrigin.Result, origin.Result) > 0.000001 ||
                        !BoardRigidTransform.Valid(feeder.FiducialOffset) || BoardRigidTransform.Distance(feeder.FiducialOffset, previous) > 0.000001 ||
                        !ReferenceEquals(machine.PositionImageCaptureService, capture) || !ReferenceEquals(capture.Camera, camera) ||
                        !ReferenceEquals(capture.Profile, profile) || !capture.IsCapturing ||
                        Math.Abs(camera.EffectivePixelsPerMM - scale) > 0.0001 || profile.ErrorToleranceMM != tolerance ||
                        profile.TargetImageRadius != radius || profile.HoughCirclesMinRadius != min || profile.HoughCirclesMaxRadius != max ||
                        profile.StabilizationCount != count || profile.PrimaryThreshold != threshold || profile.AutoThreshold != auto ||
                        profile.Invert != invert || camera.EffectiveExposure != exposure || !profile.FindCircles || !profile.PerformShapeDetection ||
                        profile.FeederLandmarkCenterDotDiameterMm != centerDiameter || profile.FeederLandmarkSideDotDiameterMm != sideDiameter ||
                        profile.FeederLandmarkCenterToSideSpacingMm != spacing || GetRail()?.Id != railId ||
                        GetRail()?.SlotStartIndex != railStart || GetRail()?.SlotWidth != railPitch || GetRail()?.Rotation?.Value != railRotation)
                        throw new InvalidOperationException("Feeder, rail or camera context changed; restart calibration.");
                }
                Check();
                machine.SendSafeMoveHeight();
                await PlacementIdleAsync(machine, feeder);
                Check();
                await machine.MoveToCameraAsync();
                await PlacementIdleAsync(machine, feeder);
                Check();
                if (machine.CurrentMachineToolHead != null) throw new InvalidOperationException("Camera navigation unavailable.");
                PlacementStatus = $"Moving to slot {slot} fiducial at {approach.Result}.";
                machine.GotoPoint(approach.Result);
                var settled = await PlacementIdleAsync(machine, feeder, opticalSettle: true);
                Point2D<double> measured = null;
                var landmarkSearchIndex=0;
                // One bounded acquisition for this active optical procedure:
                // keep illumination steady across correction moves and fresh frames.
                await using (var light = await machine.BeginTopCameraAcquisitionAsync(90000))
                {
                for (int attempt = 0; attempt <= FeederAutoCornerJogMath.MaxAutomaticJogs; attempt++)
                {
                    light.ThrowIfInvalid();
                    Check();
                    if (machine.Busy || machine.CurrentMachineToolHead != null) throw new InvalidOperationException("Machine moved during acquisition.");
                    PlacementStatus = $"Acquiring fresh three-dot landmark (observation {attempt + 1}).";
                    FiducialCircleObservation observation;
                    {
                        capture.ResetDetections();
                        var handler = new FeederFiducialObservationHandler(capture, profile, scale, settled);
                        _locatorViewModel.RegisterCircleLocatedHandler(handler, 10000);
                        try
                        {
                            var completed = await Task.WhenAny(handler.Completion.Task, Task.Delay(11000));
                            light.ThrowIfInvalid();
                            observation = completed == handler.Completion.Task ? await handler.Completion.Task : null;
                        }
                        finally { _locatorViewModel.UnregisterCircleLocatedHandler(handler); }
                    }
                    Check();
                    light.ThrowIfInvalid();
                    if (observation == null)
                    {
                        // A side dot can be outside the frame at the nominal
                        // approach. Reposition the camera; never infer a landmark
                        // from an incomplete two-dot pattern.
                        Point2D<double> searchPoint=null;
                        if(attempt==0)
                        {
                            while(landmarkSearchIndex<2 && searchPoint==null)
                            {
                                landmarkSearchIndex++;
                                AutoFeederPlacementMath.TryLandmarkSearchPoint(approach.Result,radius,
                                    capture.CaptureFrameSize.Width/scale,landmarkSearchIndex,
                                    machine.Settings.WorkAreaSize,out searchPoint);
                            }
                        }
                        if(searchPoint==null)
                            throw new InvalidOperationException($"No fresh stable feeder fiducial within configured {radius:F2} mm search radius. Check that all three dots are visible and inspect profile/lighting.");
                        PlacementStatus=$"Landmark not isolated. Searching {FormatGeometry(searchPoint)} within configured {radius:F2} mm radius.";
                        Check(); light.ThrowIfInvalid();
                        machine.GotoPoint(searchPoint);
                        settled=await PlacementIdleAsync(machine,feeder,opticalSettle:true);
                        attempt--; // Search moves do not consume a centering correction.
                        continue;
                    }
                    if (machine.Busy || machine.CurrentMachineToolHead != null) throw new InvalidOperationException("Machine moved during observation.");
                    var position = await machine.GetCurrentLocationAsync(5000);
                    Check();
                    if (!position.Successful || machine.Busy || machine.CurrentMachineToolHead != null ||
                        !FiducialCalibrationGate.TryQualify(observation, profile.Key, scale, settled, DateTimeOffset.UtcNow, out _) ||
                        !AutoFeederPlacementMath.TryMeasure(position.Result, approach.Result, observation, scale, radius, min, max,
                            machine.Settings.WorkAreaSize, out var target, out var residual))
                        throw new InvalidOperationException("Fiducial observation is stale or outside safe acquisition geometry.");
                    PlacementStatus = $"Slot {slot}: residual {residual:F3} mm, radius {observation.RadiusMm:F3} mm.";
                    if (residual <= tolerance) { measured = target; break; }
                    if (!FeederAutoCornerJogMath.CanJogAgain(attempt)) throw new InvalidOperationException("Fiducial did not center within five corrections.");
                    Check();
                    light.ThrowIfInvalid();
                    PlacementStatus = $"Landmark found. Centering correction {attempt + 1}: {residual:F3} mm toward {FormatGeometry(target)}.";
                    machine.GotoPoint(target);
                    settled = await PlacementIdleAsync(machine, feeder, opticalSettle: true);
                }
                light.ThrowIfInvalid();
                if (measured == null) throw new InvalidOperationException("No centered fiducial.");
                } // Acquisition complete; idle illumination may remain active.
                await PlacementIdleAsync(machine, feeder);
                Check();
                // Stage optical evidence without RS485. SaveCoreAsync still
                // verifies the live identity before persisting to this feeder.
                _placementCandidate = measured - origin.Result;
                _placementOrigin = origin.Result;
                _placementPrevious = previous;
                _placementFeeder = feeder;
                _placementMachine = machine;
                _placementSlot = slot;
                _placementId = id;
                _placementRail = rail;
                _placementRailPitch = railPitch;
                _placementRailRotation = railRotation;
                _placementRailCount = rail?.NumberSlots;
                LandmarkState = "Measured - not saved";
                RaisePropertyChanged(nameof(LandmarkResult));
                PlacementStatus = $"SUCCESS: centered landmark at {FormatGeometry(measured)}. Measurement not saved. " +
                    (HasRailReferenceCandidate ? "First slot: choose Save Rail Reference or Save Feeder Offset, not both." : "Save Feeder Offset verifies live identity.");
                RaisePropertyChanged(nameof(RailReferenceCandidateText));
                if (previewAfterMeasurement)
                try
                {
                    // A bounded manual preview, not an ongoing acquisition.
                    // Preview failure does not invalidate the measured result.
                    Check();
                    machine.TopLightOn = true;
                    PlacementStatus = "SUCCESS: landmark measured. Final camera preview requested (5-minute inactivity timeout). Choose a save action; nothing saved yet.";
                }
                catch (Exception previewError)
                {
                    PlacementStatus = "SUCCESS: landmark measured; final preview unavailable: " + previewError.Message + ". Nothing saved yet.";
                }
            }
            catch (Exception ex)
            {
                ClearPlacementCandidate();
                LandmarkState = "Failed - not saved";
                PlacementStatus = "Calibration stopped: " + ex.Message + " Previous offset retained.";
                machine?.AddStatusMessage(StatusMessageTypes.Warning, PlacementStatus);
            }
            finally
            {
                _placementRunning = false;
                RaiseCanExecuteChanged();
            }
        }

        private sealed class FeederFiducialObservationHandler : ICircleLocatedHandler
        {
            private readonly IImageCaptureService _capture;
            private readonly VisionProfile _profile;
            private readonly double _scale;
            private readonly DateTimeOffset _settled;
            internal readonly TaskCompletionSource<FiducialCircleObservation> Completion =
                new TaskCompletionSource<FiducialCircleObservation>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal FeederFiducialObservationHandler(IImageCaptureService capture, VisionProfile profile, double scale, DateTimeOffset settled)
            { _capture = capture; _profile = profile; _scale = scale; _settled = settled; }

            public void CircleLocated(MVLocatedCircle circle)
            {
                if (Completion.Task.IsCompleted || circle == null || !circle.Stabilized || !circle.PositionStable ||
                    !ReferenceEquals(_capture.Profile, _profile) || circle.CenterPixels == null || circle.OffsetPixels == null) return;
                var snapshot = new FiducialCircleObservation
                {
                    TrackId = circle.Id, CameraType = circle.CameraType, ProfileKey = _profile.Key,
                    ObservedAtUtc = DateTimeOffset.UtcNow, FrameAtUtc = _capture.LastProcessedFrameUtc,
                    PixelsPerMillimeter = circle.PixelsPerMM, FrameWidth = _capture.CaptureFrameSize.Width,
                    FrameHeight = _capture.CaptureFrameSize.Height, Stabilized = circle.Stabilized,
                    PositionStable = circle.PositionStable, Centered = circle.Centered, FoundCount = circle.FoundCount,
                    CenterXpx = circle.CenterPixels.X, CenterYpx = circle.CenterPixels.Y,
                    OffsetXpx = circle.OffsetPixels.X, OffsetYpx = circle.OffsetPixels.Y,
                    RadiusPx = circle.RadiusPixels, RadiusMm = circle.RadiusPixels / _scale,
                    ErrorToleranceMm = _profile.ErrorToleranceMM
                };
                if (FiducialCalibrationGate.TryQualify(snapshot, _profile.Key,
                    _scale, _settled, DateTimeOffset.UtcNow, out _)) Completion.TrySetResult(snapshot);
            }
            public void CircleLocatorTimeout() => Completion.TrySetResult(null);
            public void CircleLocatorAborted() => Completion.TrySetResult(null);
        }

        public void SetPickLocationCommand()
        {
            if (_placementRunning || _saving || _placementCandidate != null)
            {
                PlacementStatus = "Finish or discard the placement calibration before changing pickup offset.";
                return;
            }
            var origin = GetCurrentFeederOrigin();
            if(origin.Successful)
            {
                Current.PickOffset = (Machine.MachinePosition.ToPoint2D() - (Current.FiducialOffset + origin.Result)).Round(2);
                NotifyGeometryChanged();
            }
            else
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, origin.ErrorMessage);
            }
            
        }

        public async void CreateAutoFeederFromTemplateAsync()
        {
            var result = await _restClient.GetAsync<DetailResponse<AutoFeeder>>($"/api/mfg/autofeeder/template/{SelectedTemplateId}/factory");
            if (result.Successful)
            {
                Current = result.Result.Model;
            }
        }

        public async void Save() => await SaveCoreAsync(false);

        private async Task SaveCoreAsync(bool placementOnly)
        {
            if (Current == null || _saving || _placementRunning || (placementOnly && (!HasPlacementCandidate || !_isEding))) return;
            if (String.IsNullOrEmpty(Current.Name))
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, $"Please ensure you have a name for your auto feeder.");
                return;
            }

            if (!placementOnly)
            {
                if(CurrentComponent != null)
                    Current.Component = EntityHeader<Component>.Create(CurrentComponent.Id, CurrentComponent.Key, CurrentComponent.Name);
                else
                    Current.Component = null;
            }

            var feeder = Current;
            var editing = _isEding;
            var oldOffset = feeder.FiducialOffset;
            var candidate = _placementCandidate;
            var saved = false;
            _saving = true;
            RaiseCanExecuteChanged();
            try
            {
                if (candidate != null)
                {
                    PlacementStatus = "Verifying feeder identity and calibration context before save.";
                    var machine = Machine;
                    RequirePlacementMachine(machine, feeder);
                    var origin = GetCurrentFeederOrigin();
                    if (!ReferenceEquals(_placementFeeder, feeder) || !ReferenceEquals(_placementMachine, machine) ||
                        feeder.Slot != _placementSlot || feeder.FeederId != _placementId || machine.AreSettingsLocked ||
                        !origin.Successful || BoardRigidTransform.Distance(origin.Result, _placementOrigin) > 0.000001 ||
                        !BoardRigidTransform.Valid(oldOffset) || BoardRigidTransform.Distance(oldOffset, _placementPrevious) > 0.000001)
                        throw new InvalidOperationException("Calibration context changed; recalibrate before saving.");
                    await PlacementIdleAsync(machine, feeder);
                    var identity = await PhotonFeederViewModel.VerifyFeederIdentityAsync((byte)feeder.Slot, feeder.FeederId);
                    if (!identity.Successful) throw new InvalidOperationException(identity.ErrorMessage);
                    RequirePlacementMachine(machine, feeder);
                    origin = GetCurrentFeederOrigin();
                    if (!ReferenceEquals(_placementCandidate, candidate) || feeder.Slot != _placementSlot || feeder.FeederId != _placementId ||
                        machine.AreSettingsLocked || !origin.Successful ||
                        BoardRigidTransform.Distance(origin.Result, _placementOrigin) > 0.000001 ||
                        !BoardRigidTransform.Valid(feeder.FiducialOffset) ||
                        BoardRigidTransform.Distance(feeder.FiducialOffset, _placementPrevious) > 0.000001)
                        throw new InvalidOperationException("Calibration context changed.");
                    feeder.FiducialOffset = candidate;
                }
                var result = editing ? await _restClient.PutAsync("/api/mfg/autofeeder", feeder) : await _restClient.PostAsync("/api/mfg/autofeeder", feeder);
                if (!result.Successful) throw new InvalidOperationException(result.ErrorMessage);
                saved = true;
                if (!editing) _autoFeeders.Add(feeder);
                if (candidate != null)
                {
                    ClearPlacementCandidate();
                    LandmarkState = "Feeder offset saved";
                    PlacementStatus = "Feeder fiducial saved. Reload/reselect and verify Go To Fiducial.";
                }
                if (!placementOnly && ReferenceEquals(Current, feeder)) Current = null;
            }
            catch (Exception ex)
            {
                if (candidate != null && !saved) feeder.FiducialOffset = oldOffset;
                if (candidate != null) LandmarkState = "Save failed";
                PlacementStatus = "Save failed: " + ex.Message + (candidate == null ? "" : " Previous offset retained locally; reload if server outcome is uncertain.");
                Machine?.AddStatusMessage(StatusMessageTypes.FatalError, PlacementStatus);
            }
            finally { _saving = false; NotifyGeometryChanged(); RaiseCanExecuteChanged(); }
        }

        public void Cancel()
        {
            Current = null;
        }

        private async Task LoadFeeders()
        {
            var autoFeeders = await _restClient.GetListResponseAsync<AutoFeeder>($"/api/mfg/machine/{MachineRepo.CurrentMachine.Settings.Id}/autofeeders?loadcomponents=true");
            _autoFeeders = new ObservableCollection<AutoFeeder>(autoFeeders.Model);

            RaisePropertyChanged(nameof(Feeders));
        }

        public async override Task<InvokeResult> NextPartAsync()
        {
            if (ManualSourceLocked) return InvokeResult.FromError("Return the manual test part before advancing.");
            if (Current == null)
            {
                return InvokeResult.FromError("No current feeder.");
            }
            
            var feeder = Current;
            if (feeder.PartCount <= 0) return InvokeResult.FromError("No parts remaining.");
            var result = await AdvanceFeedAsync();
            if (!result.Successful) return result;
            feeder.PartCount--;
            await _restClient.PutAsync($"/api/mfg/autofeeder/{feeder.Id}/partcount/{feeder.PartCount}", new { }, waitCursor: false);

            return result;
        
        }

        AutoFeeder _current;
        public AutoFeeder Current
        {
            get => _current;
            set
            {
                if (ManualSourceLocked || ReferenceEquals(_current, value))
                    return;

                ClearPlacementCandidate();
                Set(ref _current, value);
                if (!PlacementBusy)
                {
                    PlacementMessages.Clear();
                    PlacementStatus = value == null ? "Select a feeder to inspect its geometry." :
                        $"Selected slot {value.Slot}: {value.Name}. Select a calculated target to navigate.";
                }
                _ = LoadNominalGeometryAsync(value);
                NotifyGeometryChanged();
                RaisePropertyChanged(nameof(ConfiguredFeedUncertain));
                RaisePropertyChanged(nameof(ConfiguredFeederStatus));
                _isEding = true;
                RaiseCanExecuteChanged();
                if (value != null)
                {
                    _tapeSize = value.TapeSize;
                }
                else
                {
                    _tapeSize = null;
                }

                RaisePropertyChanged(nameof(TapeSize));

                if(value?.Component != null)
                {
                    LoadComponent(value.Component.Id);
                }
                else
                {
                    LoadComponent(null);
                }
            }
        }

        PhotonFeeder _currentPhotonFeeder;
        public PhotonFeeder CurrentPhotonFeeder
        {
            get => _currentPhotonFeeder;
            set => Set(ref _currentPhotonFeeder, value);
        }

        private string _selectedTemplateId = StringExtensions.NotSelectedId;
        public string SelectedTemplateId
        {
            get => _selectedTemplateId;
            set
            {
                Set(ref _selectedTemplateId, value);
                RaiseCanExecuteChanged();
            }
        }

        public override int AvailableParts
        {
            get
            {
                if(Current == null)
                {
                    return 0;
                }
                else
                {
                    return Current.PartCount;
                }
            }
        }

        protected override bool ManualFeederReady => !PlacementBusy && !PhotonFeederViewModel.IsBusBusy;
        public override string ManualSourceDescription => Current == null ? "No auto feeder selected" : $"Slot {Current.Slot}: {Current.Name}";

        protected override InvokeResult<Point2D<double>> ResolveManualPickupPocket()
        {
            if(!ValidCurrent || Current.Component?.Id!=CurrentComponent?.Id || ConfiguredFeedUncertain)
                return InvokeResult<Point2D<double>>.FromError("Select the assigned feeder and resolve any feed error.");
            var validated=_validatedManualGeometry;
            if(!SessionCalibrationValid(Machine,Current,validated))
                return InvokeResult<Point2D<double>>.FromError("Validate the feeder pocket before pickup.");
            if(!TapePocketPresence.AllowsSupervisedPickup(true,validated.Presence))
                return InvokeResult<Point2D<double>>.FromError("Pocket empty or not verified. Validate the feeder before pickup.");
            return InvokeResult<Point2D<double>>.Create(validated.Pickup);
        }

        protected override InvokeResult<Point2D<double>> ResolveManualPocket()
        {
            if (!ValidCurrent || Current.Component?.Id != CurrentComponent?.Id)
                return InvokeResult<Point2D<double>>.FromError("Select a feeder with its assigned component loaded.");
            if(SessionCalibrationValid(Machine,Current,_validatedManualGeometry))
                return InvokeResult<Point2D<double>>.Create(_validatedManualGeometry.Pickup);
            if (SessionOnlyCalibration && SessionCalibrationValid(Machine, Current, _sessionTapeCalibration))
                return InvokeResult<Point2D<double>>.Create(_sessionTapeCalibration.Pickup);
            return FindPickLocation();
        }

        public override Point2D<double> CurrentPartLocation 
        { 
            get
            {
                var result = FindPickLocation();
                if (!result.Successful)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.FatalError, $"Could not find current feeder location: {result.ErrorMessage}.");

                    return null;
                }

                return result.Result;
            }
            
        }

        public override double? PickHeight => _current?.PickHeight;

        ObservableCollection<AutoFeederTemplateSummary> _templates;
        public ObservableCollection<AutoFeederTemplateSummary> Templates 
        {
            get => _templates;
            private set => Set(ref _templates, value);
        } 
        
        public ObservableCollection<MachineFeederRail> FeederRails { get => MachineRepo.CurrentMachine.Settings.FeederRails; }
        public ObservableCollection<AutoFeeder> Feeders { get => _autoFeeders; }


        public IPhotonFeederViewModel PhotonFeederViewModel { get; }

        public RelayCommand CreateAutoFeederFromTemplateCommand { get; }

        public RelayCommand SetPartPickLocationCommand { get; }
        public RelayCommand SetFeederFiducialLocationCommand { get; }

        public RelayCommand SaveCommand { get; }

        public RelayCommand AdvanceFeedCommand { get; }
        public RelayCommand RetractFeedCommand { get; }

        public RelayCommand GoToPickLocationCommand { get; }
        public RelayCommand GoToFiducialCommand { get; }

        public RelayCommand AddCommand { get; }

        public RelayCommand CancelCommand { get; }

        public RelayCommand RefreshTemplatesCommand { get; }

        public RelayCommand ReloadFeederCommand { get; }
        public RelayCommand InitializeFeederCommand { get; }
    }
}
