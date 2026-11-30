using LagoVista.Core.Commanding;
using LagoVista.Core.Models;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.ViewModels.PickAndPlace
{
    public abstract partial class FeederViewModel
    {
        // Only supervised, job-independent manipulation uses this snapshot.
        // The job path continues to use its own placement and feeder context.
        private sealed class ManualPickup
        {
            public IMachine Machine;
            public Point2D<double> Pocket, Target;
            public double Height;
            public MachineToolHead Head;
            public Component Component;
            public ComponentPackage Package;
            public bool ReleaseCommanded;
        }

        private ManualPickup _manualPickup;
        private IVacuumViewModel _manualVacuumViewModel;
        private bool _manualBusy;
        private int _manualPocketIndex = 1;
        private double _manualAngle;
        private double? _settledManualAngle;
        private double _manualTargetDirection;
        public double ManualTargetDirection { get => _manualTargetDirection; set => Set(ref _manualTargetDirection, value); }
        private string _manualCorrectionStatus = "Rotate to a known angle, then correct image direction.";
        public string ManualCorrectionStatus { get => _manualCorrectionStatus; private set => Set(ref _manualCorrectionStatus, value); }
        public RelayCommand ManualCorrectDirectionCommand { get; private set; }
        private bool CanCorrectDirection() => CanUseHeldPart() && _pickStates == PickStates.Inspecting &&
            _settledManualAngle.HasValue && AsymmetricPinPattern.PinCountForPackage(_manualPickup.Package.Key) > 0;
        private string _manualStatus = "Ready for an explicit pickup. No feeder advance.";
        private string _manualVacuum = "Not checked";
        private bool _manualInspectionCameraActive;

        public bool ManualBusy => _manualBusy;
        public bool ManualInspectionCameraActive
        {
            get => _manualInspectionCameraActive;
            private set => Set(ref _manualInspectionCameraActive, value);
        }
        public bool ManualSourceHeld => _manualPickup != null;
        public bool ManualSourceLocked => ManualBusy || ManualSourceHeld;
        public virtual bool ManualHasPocketIndex => false;
        public virtual int ManualDefaultPocketIndex => 1;
        public virtual string ManualSourceDescription => "Selected feeder";
        public int ManualPocketIndex
        {
            get => _manualPocketIndex;
            set { if (!ManualSourceLocked) Set(ref _manualPocketIndex, value); }
        }
        public double ManualAngle { get => _manualAngle; set => Set(ref _manualAngle, value); }
        public string ManualStatus { get => _manualStatus; private set => Set(ref _manualStatus, value); }
        public string ManualVacuum { get => _manualVacuum; private set => Set(ref _manualVacuum, value); }
        public string ManualHead => _manualPickup?.Head?.Name ??
            (CurrentComponentPackage != null ? FindCompatibleHead()?.Name ?? "No compatible head" :
                Machine?.CurrentMachineToolHead?.Name ?? "Position camera");
        public string ManualNozzle => _manualPickup?.Head?.CurrentNozzle?.Text ??
            (CurrentComponentPackage != null ? FindCompatibleHead()?.CurrentNozzle?.Text ?? "No compatible nozzle" :
                Machine?.CurrentMachineToolHead?.CurrentNozzle?.Text ?? "-");
        public string ManualPickHeight
        {
            get
            {
                if (_manualPickup != null) return $"{_manualPickup.Height:0.###} mm";
                if (CurrentComponentPackage == null) return "Not configured";
                var height = ResolvePickHeight(FindCompatibleHead());
                return height.HasValue ? $"{height.Value:0.###} mm" : "Not configured";
            }
        }

        public RelayCommand ManualGoCommand { get; private set; }
        public RelayCommand ManualPickCommand { get; private set; }
        public RelayCommand ManualCheckPresentCommand { get; private set; }
        public RelayCommand ManualInspectCommand { get; private set; }
        public RelayCommand ManualRotateCommand { get; private set; }
        public RelayCommand ManualReturnCommand { get; private set; }
        public RelayCommand ManualConfirmReleaseCommand { get; private set; }
        public RelayCommand ManualVisualReleaseCommand { get; private set; }

        private void InitializeManualCommands()
        {
            ManualGoCommand = CreatedMachineConnectedCommand(async () => await ManualGoAsync(), CanStartManual);
            ManualPickCommand = CreatedMachineConnectedCommand(async () => await ManualPickAsync(), CanStartManual);
            ManualCheckPresentCommand = CreatedMachineConnectedCommand(async () => await ManualCheckPresentAsync(), CanUseHeldPart);
            ManualInspectCommand = CreatedMachineConnectedCommand(async () => await ManualInspectAsync(), CanUseHeldPart);
            ManualRotateCommand = CreatedMachineConnectedCommand(async () => await ManualRotateAsync(), () => CanUseHeldPart() && _pickStates == PickStates.Inspecting);
            ManualCorrectDirectionCommand = CreatedMachineConnectedCommand(async () => await ManualCorrectDirectionAsync(), CanCorrectDirection);
            ManualReturnCommand = CreatedMachineConnectedCommand(async () => await ManualReturnAsync(), CanUseHeldPart);
            ManualConfirmReleaseCommand = CreatedMachineConnectedCommand(async () => await ManualConfirmReleaseAsync(), CanConfirmRelease);
            ManualVisualReleaseCommand = CreateCommand(ManualConfirmVisualRelease, () => !ManualBusy && ManualSourceHeld &&
                Machine != null && ReferenceEquals(Machine, _manualPickup.Machine) && !Machine.LeftVacuumPump && !Machine.RightVacuumPump);
        }

        public void BeginManualManipulation()
        {
            if (!ManualSourceLocked)
            {
                ManualPocketIndex = ManualDefaultPocketIndex;
                ManualAngle = 0;
                _settledManualAngle = null;
                ManualCorrectionStatus = "Rotate to a known angle, then correct image direction.";
                ManualStatus = "Ready for an explicit pickup. No feeder advance.";
                ManualVacuum = "Not checked";
                ManualInspectionCameraActive = false;
                _feederOffset = new Point2D<double>();
            }
            NotifyManualChanged();
        }

        private void NotifyManualChanged()
        {
            RaisePropertyChanged(nameof(ManualBusy));
            RaisePropertyChanged(nameof(ManualSourceHeld));
            RaisePropertyChanged(nameof(ManualSourceLocked));
            RaisePropertyChanged(nameof(ManualHead));
            RaisePropertyChanged(nameof(ManualNozzle));
            RaisePropertyChanged(nameof(ManualPickHeight));
            RaisePropertyChanged(nameof(ManualSourceDescription));
            RaiseCanExecuteChanged();
        }

        private bool ManualMachineReady => Machine != null && Machine.Connected && Machine.WasMachineHomed &&
            Machine.WasMachinOriginCalibrated && !Machine.IsLocating && Machine.Mode == OperatingMode.Manual;

        protected virtual bool ManualFeederReady => true;

        public string ManualPickupBlocker
        {
            get
            {
                if (ManualBusy) return "Manual operation running.";
                if (ManualSourceHeld) return "Part held; finish inspection or return.";
                if (Machine == null || !Machine.Connected) return "Connect the machine.";
                if (!Machine.WasMachineHomed) return "Home the machine.";
                if (!Machine.WasMachinOriginCalibrated) return "Calibrate machine origin.";
                if (Machine.IsLocating) return "Waiting for current vision operation.";
                if (Machine.Mode != OperatingMode.Manual) return $"Waiting for Manual mode (current: {Machine.Mode}).";
                if (!ManualFeederReady) return "Waiting for feeder operation to finish.";
                if (Machine.LeftVacuumPump || Machine.RightVacuumPump) return "A vacuum pump is still on.";
                if (CurrentComponent == null || CurrentComponentPackage == null) return "Select an assigned component and package.";
                return null;
            }
        }

        protected override void RaiseCanExecuteChanged()
        {
            base.RaiseCanExecuteChanged();
            RaisePropertyChanged(nameof(ManualPickupBlocker));
        }

        private bool CanStartManual() => ManualPickupBlocker == null;

        private bool SameManualHead => _manualPickup != null && ReferenceEquals(Machine, _manualPickup.Machine) &&
            ReferenceEquals(Machine.CurrentMachineToolHead, _manualPickup.Head);

        private bool CanUseHeldPart() => !ManualBusy && ManualMachineReady && SameManualHead &&
            !_manualPickup.ReleaseCommanded && Machine.VacuumPump;

        private bool CanConfirmRelease() => !ManualBusy && ManualMachineReady && SameManualHead &&
            _manualPickup.ReleaseCommanded && !Machine.VacuumPump;

        protected virtual InvokeResult<Point2D<double>> ResolveManualPocket()
        {
            var pocket = CurrentPartLocation;
            return pocket == null ? InvokeResult<Point2D<double>>.FromError("No pickup location.")
                : InvokeResult<Point2D<double>>.Create(pocket);
        }

        protected virtual InvokeResult<Point2D<double>> ResolveManualPickupPocket() => ResolveManualPocket();

        private MachineToolHead FindCompatibleHead()
        {
            var requiredNozzle = CurrentComponentPackage?.NozzleTip;
            var toolHeads = MachineConfiguration?.ToolHeads;
            if (toolHeads == null) return null;
            return EntityHeader.IsNullOrEmpty(requiredNozzle)
                ? toolHeads.FirstOrDefault()
                : toolHeads.FirstOrDefault(th => th.CurrentNozzle?.Id == requiredNozzle.Id);
        }

        private double? ResolvePickHeight(MachineToolHead head)
        {
            var height=PickHeight??head?.PickHeight;
            return height.HasValue && height.Value!=0 && BoardRigidTransform.Finite(height.Value)?height:null;
        }

        private InvokeResult<ManualPickup> CaptureManualPickup(bool picking=false)
        {
            var pocket = picking ? ResolveManualPickupPocket() : ResolveManualPocket();
            if (!pocket.Successful) return InvokeResult<ManualPickup>.FromError(pocket.ErrorMessage);
            var head = FindCompatibleHead();
            if (head == null) return InvokeResult<ManualPickup>.FromError("Install the required nozzle.");
            var height=ResolvePickHeight(head);
            if(!height.HasValue) return InvokeResult<ManualPickup>.FromError("Configure feeder or selected tool head pick height.");
            var point = pocket.Result + CurrentComponentPackage.PickOffset;
            if (!BoardRigidTransform.InWorkArea(point, MachineConfiguration.WorkAreaSize))
                return InvokeResult<ManualPickup>.FromError("Pickup is outside the machine work area.");
            return InvokeResult<ManualPickup>.Create(new ManualPickup
            {
                Machine = Machine, Pocket = new Point2D<double>(pocket.Result.X, pocket.Result.Y),
                Target = new Point2D<double>(point.X, point.Y), Height = height.Value,
                Head = head, Component = CurrentComponent, Package = CurrentComponentPackage
            });
        }

        private async Task<InvokeResult> RunManualAsync(string action, Func<bool> canRun, Func<Task<InvokeResult>> run)
        {
            if (!canRun())
            {
                ManualStatus = action + ": unavailable for the current machine or pickup state.";
                return InvokeResult.FromError(ManualStatus);
            }

            var machine = Machine;
            var previousMode = machine.Mode;
            _manualBusy = true;
            ManualStatus = action + " ...";
            NotifyManualChanged();
            try
            {
                if (!machine.SetMode(OperatingMode.PlacingParts))
                    return InvokeResult.FromError(ManualStatus = "Could not enter part manipulation mode.");
                var result = await run();
                ManualStatus = action + (result.Successful ? ": complete." : ": " + result.ErrorMessage);
                return result;
            }
            catch (Exception ex)
            {
                ManualStatus = action + ": " + ex.Message;
                machine.AddStatusMessage(StatusMessageTypes.FatalError, ManualStatus);
                return InvokeResult.FromError(ManualStatus);
            }
            finally
            {
                machine.SetMode(previousMode);
                _manualBusy = false;
                NotifyManualChanged();
            }
        }

        public Task<InvokeResult> ManualGoAsync() => RunManualAsync("Go to pickup", CanStartManual, async () =>
        {
            var source = CaptureManualPickup();
            if (!source.Successful) return InvokeResult.FromError(source.ErrorMessage);
            await Machine.MoveToCameraAsync();
            if (Machine.CurrentMachineToolHead != null) return InvokeResult.FromError("Could not select position camera.");
            ManualInspectionCameraActive = false;
            return await MoveToPocketCoreAsync(source.Result.Target);
        });

        public Task<InvokeResult> ManualPickAsync() => RunManualAsync("Pick", CanStartManual, async () =>
        {
            var source = CaptureManualPickup(picking:true);
            if (!source.Successful) return InvokeResult.FromError(source.ErrorMessage);
            _pickStates = PickStates.Idle;
            _settledManualAngle = null;
            ManualCorrectionStatus = "Rotate to a known angle, then correct image direction.";
            _feederOffset = new Point2D<double>();
            ManualVacuum = "Not checked";
            return await PickCoreAsync(null, source.Result);
        });

        public Task<InvokeResult> ManualCheckPresentAsync() => RunManualAsync("Check part present", CanUseHeldPart, async () =>
        {
            var result = await _manualVacuumViewModel.CheckPartPresent(_manualPickup.Component, 1000,
                _manualPickup.Package.PresenseVacuumOverride);
            ManualVacuum = _manualVacuumViewModel.Vacuum?.ToString() ?? "Unavailable";
            if (result.Successful && _pickStates == PickStates.Idle) _pickStates = PickStates.Picked;
            return result;
        });

        // This expectation is preview-only: the package-aware rectangle detector
        // never calls the legacy locator/motion handler. Re-arm after rotation
        // so samples from the old angle cannot qualify the new observation.
        private void SetManualInspectionPreview(bool enabled)
        {
            var capture = Machine?.PartInspectionCaptureService;
            if (capture == null) return;
            var package = _manualPickup?.Package;
            ComponentRectangleExpectation expectation = null;
            if (enabled && package != null && BoardRigidTransform.Finite(package.Length) &&
                BoardRigidTransform.Finite(package.Width) && package.Length > 0 && package.Width > 0)
                expectation = ComponentRectangleExpectation.ForInspection(Convert.ToString(package.Id), package.Key, package.Length, package.Width);
            capture.SetComponentRectangleExpectation(expectation);
        }

        public Task<InvokeResult> ManualInspectAsync() => RunManualAsync("Move to bottom camera", CanUseHeldPart, async () =>
        {
            SetManualInspectionPreview(false);
            var result = await InspectCurrentPartAsync();
            if (result.Successful)
            {
                var component = _manualPickup.Component;
                if (component.PartInspectionVisionProfile != null)
                    Machine.SetVisionProfile(CameraTypes.PartInspection, VisionProfileSource.Component, component.Id, component.PartInspectionVisionProfile);
                SetManualInspectionPreview(true);
                ManualInspectionCameraActive = true;
            }
            return result;
        });

        public Task<InvokeResult> ManualRotateAsync() => RunManualAsync("Rotate", 
            () => CanUseHeldPart() && _pickStates == PickStates.Inspecting, async () =>
        {
            if (!BoardRigidTransform.Finite(ManualAngle)) return InvokeResult.FromError("Enter a valid rotation angle.");
            return await RotateManualForObservationAsync(ManualAngle);
        });

        private async Task<InvokeResult> RotateManualForObservationAsync(double angle)
        {
            _settledManualAngle = null;
            SetManualInspectionPreview(false);
            Machine.SetAbsoluteMode();
            Machine.RotateToolHeadAngleAbsolute(angle);
            var result = await Machine.SpinUntilIdleAsync();
            if (result.Successful)
            {
                _settledManualAngle = angle;
                ManualAngle = angle;
                SetManualInspectionPreview(true);
            }
            return result;
        }

        private async Task<HeldPartPose> AwaitManualPoseAsync(DateTimeOffset newerThan)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(4);
            while (DateTimeOffset.UtcNow < deadline)
            {
                if (!SameManualHead || !Machine.Connected || !Machine.VacuumPump) return null;
                var pose = Machine.PartInspectionCaptureService?.LatestHeldPartPose;
                if (pose != null && pose.CapturedAt > newerThan &&
                    pose.Expectation?.PackageId == Convert.ToString(_manualPickup.Package.Id))
                    return pose;
                await Task.Delay(50);
            }
            return null;
        }

        // Supervised rotary correction only: no XY, Z or release. The same
        // existing manual rotary route is used for the known sign probe.
        public Task<InvokeResult> ManualCorrectDirectionAsync() => RunManualAsync("Correct image direction", CanCorrectDirection, async () =>
        {
            var target = ManualTargetDirection;
            if (!BoardRigidTransform.Finite(target)) return InvokeResult.FromError("Enter a finite target image direction.");
            var before = await AwaitManualPoseAsync(DateTimeOffset.UtcNow);
            if (before == null) return InvokeResult.FromError("No fresh stable pin pose. Check the bottom camera.");
            var start = _settledManualAngle.Value;
            // Keep the probe inside the usual 0..360 test range when possible.
            var probe = start + (start <= 270 ? 90 : -90);
            ManualCorrectionStatus = "Measuring rotation direction...";
            var moved = await RotateManualForObservationAsync(probe);
            if (!moved.Successful) return moved;
            var after = await AwaitManualPoseAsync(DateTimeOffset.UtcNow);
            if (after == null) return InvokeResult.FromError("No stable pin pose after rotation probe.");
            var sign = HeldPartRotation.ProbeSign(before.Direction, after.Direction) * Math.Sign(probe - start);
            if (sign == 0) return InvokeResult.FromError("Rotation probe did not match 90 degrees; inspect before continuing.");
            var correction = HeldPartRotation.Correction(after.Direction, target, sign);
            var destination = NozzleRunoutMath.NormalizeAngle(probe + correction);
            ManualCorrectionStatus = $"Image sign {sign:+0;-0}; command {destination:F2} deg; verifying...";
            moved = await RotateManualForObservationAsync(destination);
            if (!moved.Successful) return moved;
            var final = await AwaitManualPoseAsync(DateTimeOffset.UtcNow);
            if (final == null) return InvokeResult.FromError("No fresh stable pin pose after correction.");
            var error = AsymmetricPinPattern.AngleDelta(final.Direction, target);
            ManualCorrectionStatus = $"Target {NozzleRunoutMath.NormalizeAngle(target):F1}°, measured {final.Direction:F1}°, residual {error:+0.0;-0.0;0.0}°; image XY {final.X:+0.000;-0.000;0.000}, {final.Y:+0.000;-0.000;0.000} mm.";
            return Math.Abs(error) <= 5 ? InvokeResult.Success :
                InvokeResult.FromError("Residual exceeds provisional 5 degree test tolerance; no placement attempted.");
        });

        public Task<InvokeResult> ManualReturnAsync() => RunManualAsync("Return to source pocket", CanUseHeldPart, async () =>
        {
            SetManualInspectionPreview(false);
            var result = await RecycleCoreAsync(_manualPickup);
            if (result.Successful) ManualInspectionCameraActive = false;
            return result;
        });

        public Task<InvokeResult> ManualConfirmReleaseAsync() => RunManualAsync("Confirm release", CanConfirmRelease, async () =>
        {
            var idle = await Machine.SpinUntilIdleAsync();
            if (!idle.Successful) return idle;
            var result = await _manualVacuumViewModel.CheckNoPartPresent(_manualPickup.Component, 1000);
            ManualVacuum = _manualVacuumViewModel.Vacuum?.ToString() ?? "Unavailable";
            if (result.Successful) ClearManualPickup();
            return result;
        });

        // Explicit operator evidence after a returned part or manual recovery.
        // No movement, vacuum change, inventory change or automatic release.
        private void ManualConfirmVisualRelease()
        {
            if (ManualBusy || !ManualSourceHeld || !ReferenceEquals(Machine, _manualPickup.Machine) ||
                Machine.LeftVacuumPump || Machine.RightVacuumPump) return;
            ClearManualPickup();
            ManualStatus = "Operator visually confirmed release / recovery.";
            NotifyManualChanged();
        }

        private void ClearManualPickup()
        {
            SetManualInspectionPreview(false);
            ManualInspectionCameraActive = false;
            _manualPickup = null;
            _settledManualAngle = null;
            _pickStates = PickStates.Idle;
            _feederOffset = new Point2D<double>();
        }
    }
}
