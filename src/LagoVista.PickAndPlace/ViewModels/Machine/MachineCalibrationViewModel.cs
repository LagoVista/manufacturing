// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 02e031acc2cc85a45d8c2f14cc506ec83bafa1277b5f8260dd888703076f53a9
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Commanding;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using LagoVista.PickAndPlace.Interfaces;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.ViewModels.Machine
{
    public class MachineCalibrationViewModel : MachineViewModelBase, IMachineCalibrationViewModel
    {
        private readonly KnownLocationCylinderCenteringRunner _cylinderCentering;

        public MachineCalibrationViewModel(IMachineRepo machineRepo, ILocatorViewModel locator)
            : base(machineRepo)
        {
            // Even before the first run, show the operator the complete
            // independent exposure procedure in the shared step panel.
            ResetExposureSteps();
            _cylinderCentering = new KnownLocationCylinderCenteringRunner(machineRepo, locator);
            VerifyKnownLocationCylinderCommand = new RelayCommand(
                async () => await VerifyKnownLocationCylinderAsync(),
                () => !_cylinderCentering.Running);

            SetStagingPlateReferenceHole1LocationCommand = CreatedMachineConnectedSettingsCommand(() =>
            {
                SelectedStagingPlate.ReferenceHoleLocation1 = Machine.MachinePosition.ToPoint2D();
                SelectedStagingPlate.IsCalibrated = false;
            }, () => SelectedStagingPlate != null);
            SetStagingPlateReferenceHole2LocationCommand = CreatedMachineConnectedSettingsCommand(() =>
            {
                SelectedStagingPlate.ReferenceHoleLocation2 = Machine.MachinePosition.ToPoint2D();
                SelectedStagingPlate.IsCalibrated = false;
            }, () => SelectedStagingPlate != null);
            SetFirstAutoFeederOriginCommand = CreatedMachineConnectedSettingsCommand(() => SelectedFeederRail.FirstFeederOrigin = Machine.MachinePosition.ToPoint2D(), () => SelectedFeederRail != null);

            SetMachineFiducialCommand = CreateCommand(() => MachineConfiguration.MachineFiducial = Machine.MachinePosition.ToPoint2D());
            SetDefaultPCBOrigin = CreatedMachineConnectedSettingsCommand(() => MachineConfiguration.DefaultWorkOrigin = Machine.MachinePosition.ToPoint2D());

            SetDefaultSafeMoveHeightCommand = CreatedMachineConnectedSettingsCommand(() => MachineConfiguration.DefaultSafeMoveHeight = Machine.MachinePosition.Z);
            MoveToDefaultSafeMoveHeightCommand = CreatedMachineConnectedCommand(() => Machine.SendSafeMoveHeight());

            CaptureKnownLocationCommand = CreatedMachineConnectedSettingsCommand(() => MachineConfiguration.KnownCalibrationPoint = Machine.MachinePosition.ToPoint2D());

            MoveToKnownLocationCommand = CreatedMachineConnectedCommand(() => {
                Machine.GotoPoint(MachineConfiguration.KnownCalibrationPoint);
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_KnownLocation    );
            }, () => !MachineConfiguration.KnownCalibrationPoint.IsOrigin());

            MoveToCameraLocationCommand = CreatedMachineConnectedCommand(MoveToSelectedCamera, () => SelectedMachineCamera != null && SelectedMachineCamera.AbsolutePosition != null);
            SetCameraLocationCommand = CreatedMachineConnectedSettingsCommand(() => {
                SelectedMachineCamera.AbsolutePosition = Machine.MachinePosition.ToPoint2D();
                SelectedMachineCamera.FocusHeight = Machine.MachinePosition.Z;
            }, () => SelectedMachineCamera != null);

            AutoTuneCameraExposureCommand = CreatedMachineConnectedSettingsCommand(
                async () => await AutoTuneCameraExposureAsync(),
                () => SelectedMachineCamera != null &&
                      SelectedMachineCamera.CameraType?.Value == CameraTypes.Position &&
                      Machine.PositionImageCaptureService != null &&
                      !MachineConfiguration.MachineFiducial.IsOrigin() &&
                      !ExposureCalibrationRunning);

            SetCameraPixelsPerMMCommand = new RelayCommand(
                async () => await SetCameraPixelsPerMMAsync(),
                () => !_savingCameraPixelsPerMM && SelectedMachineCamera != null &&
                      CameraPixelScaleCalibration.TryCalculateText(CameraMeasuredMM, out _));


            MoveToStagingPlateReferenceHole1LocationCommand = CreatedMachineConnectedCommand(() =>
            {
                Machine.GotoPoint(SelectedStagingPlate.ReferenceHoleLocation1);
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_StagingPlateHole);
                
            }, () => SelectedStagingPlate != null && (UseCalibratedLocation || SelectedStagingPlate.ReferenceHoleLocation1 != null));
        
            MoveToStagingPlateReferenceHole2LocationCommand = CreatedMachineConnectedCommand(() =>
            {
                Machine.GotoPoint(SelectedStagingPlate.ReferenceHoleLocation2);
                Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_StagingPlateHole);

            }, () => SelectedStagingPlate != null && (UseCalibratedLocation || SelectedStagingPlate.ReferenceHoleLocation2 != null));

            MoveToFirstAutoFeederOriginCommand = CreatedMachineConnectedCommand(() => Machine.GotoPoint(SelectedFeederRail.FirstFeederOrigin), () => SelectedFeederRail != null && SelectedFeederRail.FirstFeederOrigin != null);

            MoveToMachineFiducialCommand = CreatedMachineConnectedCommand(() => Machine.GotoPoint(Machine.Settings.MachineFiducial), () => !Machine.Settings.MachineFiducial.IsOrigin());

            MoveToDefaultPCBOrigin = CreatedMachineConnectedCommand(() => Machine.GotoPoint(MachineConfiguration.DefaultWorkOrigin), () => !MachineConfiguration.DefaultWorkOrigin.IsOrigin());
        }



        private string _cylinderCenterStatus =
            "Ready: verify the cylinder with the existing Known Location circle profile.";
        public string CylinderCenterStatus
        {
            get => _cylinderCenterStatus;
            private set => Set(ref _cylinderCenterStatus, value);
        }
        public RelayCommand VerifyKnownLocationCylinderCommand { get; }

        private async Task VerifyKnownLocationCylinderAsync()
        {
            if (_cylinderCentering.Running) return;
            CylinderCenterStatus = "Locating and checking the calibration cylinder...";
            VerifyKnownLocationCylinderCommand.RaiseCanExecuteChanged();
            try
            {
                var result = await _cylinderCentering.RunAsync();
                CylinderCenterStatus = _cylinderCentering.Status;
                Machine?.AddStatusMessage(
                    result.Successful ? StatusMessageTypes.Info : StatusMessageTypes.Warning,
                    CylinderCenterStatus);
            }
            finally
            {
                VerifyKnownLocationCylinderCommand.RaiseCanExecuteChanged();
            }
        }

        private bool _savingCameraPixelsPerMM;
        // Text-backed input lets the operator type intermediate values such as "2."
        // without WPF rounding away the decimal point on each keystroke.
        private string _cameraMeasuredMM;
        public string CameraMeasuredMM
        {
            get => _cameraMeasuredMM;
            set
            {
                Set(ref _cameraMeasuredMM, value);
                SetCameraPixelsPerMMCommand.RaiseCanExecuteChanged();
            }
        }

        private bool _clearAllVisionProfilePixelOverrides;
        public bool ClearAllVisionProfilePixelOverrides
        {
            get => _clearAllVisionProfilePixelOverrides;
            set => Set(ref _clearAllVisionProfilePixelOverrides, value);
        }

        private string _cameraCalibrationStatus = "Measure the displayed 200px square to calibrate the selected camera.";
        public string CameraCalibrationStatus
        {
            get => _cameraCalibrationStatus;
            private set => Set(ref _cameraCalibrationStatus, value);
        }

        private async Task SetCameraPixelsPerMMAsync()
        {
            if (_savingCameraPixelsPerMM || SelectedMachineCamera == null ||
                !CameraPixelScaleCalibration.TryCalculateText(CameraMeasuredMM, out var pixelsPerMm))
                return;

            var camera = SelectedMachineCamera;
            var clearOverrides = ClearAllVisionProfilePixelOverrides;
            _savingCameraPixelsPerMM = true;
            SetCameraPixelsPerMMCommand.RaiseCanExecuteChanged();
            try
            {
                CameraPixelScaleCalibration.ApplyToCamera(camera, pixelsPerMm, clearOverrides);
                CameraCalibrationStatus = "Saving camera calibration...";
                var result = await MachineRepo.SaveCurrentMachineAsync();
                if (result.Successful)
                {
                    CameraCalibrationStatus = $"Saved {camera.Name}: {camera.PixelsPerMM:F1} px/mm" +
                        (clearOverrides ? "; profile overrides cleared." : "; profile overrides retained.");
                    Machine?.AddStatusMessage(StatusMessageTypes.Info, CameraCalibrationStatus);
                }
                else
                {
                    CameraCalibrationStatus = $"Calibration applied locally but save failed: {result.ErrorMessage}";
                    Machine?.AddStatusMessage(StatusMessageTypes.Warning, CameraCalibrationStatus);
                }
            }
            catch (Exception ex)
            {
                CameraCalibrationStatus = $"Could not save camera calibration: {ex.Message}";
                Machine?.AddStatusMessage(StatusMessageTypes.Warning, CameraCalibrationStatus);
            }
            finally
            {
                _savingCameraPixelsPerMM = false;
                SetCameraPixelsPerMMCommand.RaiseCanExecuteChanged();
            }
        }

        private readonly System.Diagnostics.Stopwatch _exposureRunClock = new System.Diagnostics.Stopwatch();
        private TimeSpan _exposureStepStarted;
        private int _exposureCurrentStep = -1;
        private bool _exposureCalibrationRunning;
        private string _exposureCalibrationStatus = "Ready for exposure calibration.";

        public ObservableCollection<ExposureCalibrationStep> ExposureSteps { get; } =
            new ObservableCollection<ExposureCalibrationStep>();

        public bool ExposureCalibrationRunning
        {
            get => _exposureCalibrationRunning;
            private set
            {
                if (Set(ref _exposureCalibrationRunning, value))
                {
                    RaisePropertyChanged(nameof(ExposureCalibrationCanRun));
                    AutoTuneCameraExposureCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public bool ExposureCalibrationCanRun => !ExposureCalibrationRunning;

        public string ExposureCalibrationStatus
        {
            get => _exposureCalibrationStatus;
            private set => Set(ref _exposureCalibrationStatus, value);
        }

        public string ExposureElapsed => _exposureRunClock.Elapsed.TotalSeconds.ToString("F1") + " s";

        private bool _bottomExposurePhase;
        public bool BottomExposurePhase
        {
            get => _bottomExposurePhase;
            private set
            {
                Set(ref _bottomExposurePhase, value);
                RaisePropertyChanged(nameof(TopExposurePhase));
                RaisePropertyChanged(nameof(ExposureCapture));
                RaisePropertyChanged(nameof(ExposureReferenceLabel));
            }
        }
        public bool TopExposurePhase => !BottomExposurePhase;
        public IImageCaptureService ExposureCapture => BottomExposurePhase
            ? Machine?.PartInspectionCaptureService : Machine?.PositionImageCaptureService;
        public string ExposureReferenceLabel => BottomExposurePhase
            ? "Bottom camera: disk median / upper brightness (no white target)"
            : "Top camera: dark / white fiducial reference";

        private void ResetExposureSteps()
        {
            BottomExposurePhase = false;
            ExposureSteps.Clear();
            foreach (var name in new[]
            {
                "Check camera", "Position camera", "Tune exposure",
                "Verify result", "Save top calibration", "Position empty nozzle",
                "Tune disk exposure", "Return to safe height", "Save bottom calibration"
            })
                ExposureSteps.Add(new ExposureCalibrationStep { Name = name, Status = "Pending" });
            _exposureCurrentStep = -1;
        }

        private void StartExposureStep(int index, string detail)
        {
            if (_exposureCurrentStep >= 0)
            {
                var previous = ExposureSteps[_exposureCurrentStep];
                if (previous.Status == "Running")
                {
                    previous.Status = "Passed";
                    previous.Duration = (_exposureRunClock.Elapsed - _exposureStepStarted)
                        .TotalSeconds.ToString("F1") + " s";
                }
            }

            _exposureCurrentStep = index;
            _exposureStepStarted = _exposureRunClock.Elapsed;
            ExposureSteps[index].Status = "Running";
            ExposureSteps[index].Detail = detail;
            ExposureCalibrationStatus = detail;
            RaisePropertyChanged(nameof(ExposureElapsed));
        }

        private void FailExposureStep(string reason)
        {
            if (_exposureCurrentStep >= 0)
            {
                var step = ExposureSteps[_exposureCurrentStep];
                step.Status = "Failed";
                step.Detail = reason;
                step.Duration = (_exposureRunClock.Elapsed - _exposureStepStarted)
                    .TotalSeconds.ToString("F1") + " s";
            }
            ExposureCalibrationStatus = reason;
            Machine?.AddStatusMessage(StatusMessageTypes.Warning, reason);
            RaisePropertyChanged(nameof(ExposureElapsed));
        }

        // Standalone operation: no machine-origin reset, staging plate calibration
        // or automatic chaining. Also used by the legacy camera Auto-Tune command.
        public async Task RunExposureCalibrationAsync()
        {
            if (ExposureCalibrationRunning)
                return;

            ExposureCalibrationRunning = true;
            ResetExposureSteps();
            _exposureRunClock.Restart();
            MachineCamera camera = null;
            VisionProfile fiducialProfile = null;
            double previousExposure = 0;
            double? previousProfileExposure = null;
            var tuned = false;
            var saved = false;
            try
            {
                StartExposureStep(0, "Checking position camera, machine and live video.");
                var machine = Machine;
                var service = machine?.PositionImageCaptureService;
                camera = SelectedMachineCamera;
                // Exposure calibration is a supervised, self-contained operation.
                // The global settings lock is a UI editing guard, not a machine
                // safety interlock. Do not flip it for this operation: allow
                // calibration with the existing lock state unchanged while still
                // requiring the machine to be connected, homed and idle.
                if (machine == null || !machine.Connected || !machine.WasMachineHomed ||
                    machine.Busy || machine.IsLocating)
                {
                    FailExposureStep("Connect and home an idle machine before calibration.");
                    return;
                }
                if (camera == null || camera.CameraType?.Value != CameraTypes.Position ||
                    service == null || service.Camera == null ||
                    !ReferenceEquals(service.Camera, camera))
                {
                    FailExposureStep("Select the active position camera before calibrating exposure.");
                    return;
                }
                if (MachineConfiguration.MachineFiducial.IsOrigin())
                {
                    FailExposureStep("Configure the machine fiducial location before calibrating exposure.");
                    return;
                }

                var ready = await service.EnsureCaptureReadyAsync();
                if (!ready.Successful)
                {
                    FailExposureStep("No fresh live camera frames: " + ready.ErrorMessage);
                    return;
                }

                previousExposure = camera.Exposure;
                StartExposureStep(1, "Moving safely to the machine fiducial.");
                machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_MachineFiducual);
                fiducialProfile = camera.CurrentVisionProfile;
                if (fiducialProfile?.Key != VisionProfile.VisionProfile_MachineFiducual)
                {
                    FailExposureStep("The required machine-fiducial vision profile is unavailable.");
                    return;
                }
                previousProfileExposure = fiducialProfile.Exposure;

                machine.SendSafeMoveHeight();
                await machine.MoveToCameraAsync();
                machine.GotoPoint(MachineConfiguration.MachineFiducial);
                var move = await machine.SpinUntilIdleAsync(10000);
                if (!move.Successful)
                {
                    FailExposureStep("Camera positioning failed: " + move.ErrorMessage);
                    return;
                }

                if (!machine.Connected || !ReferenceEquals(service.Camera, camera) ||
                    !ReferenceEquals(camera.CurrentVisionProfile, fiducialProfile))
                {
                    FailExposureStep("Machine or active camera/profile changed before tuning.");
                    return;
                }

                StartExposureStep(2, "Sampling the live fiducial and tuning dark/white levels.");
                var result = await service.AutoTuneExposureAsync();
                if (!result.Successful)
                {
                    FailExposureStep("Exposure tuning failed: " + result.ErrorMessage);
                    return;
                }
                tuned = true;

                StartExposureStep(3, "Checking the measured contrast and camera identity.");
                if (!machine.Connected || !ReferenceEquals(service.Camera, camera) ||
                    !ReferenceEquals(camera.CurrentVisionProfile, fiducialProfile) ||
                    service.ExposureTuneProgress?.Usable != true)
                {
                    FailExposureStep("The verified image measurement or active camera/profile changed; nothing saved.");
                    return;
                }

                // Only the machine-fiducial profile inherits this new camera baseline.
                // Unrelated illumination and exposure overrides remain untouched.
                StartExposureStep(4, "Saving the verified camera baseline.");
                fiducialProfile.Exposure = null;
                var persisted = await MachineRepo.SaveCurrentMachineAsync();
                if (!persisted.Successful)
                {
                    FailExposureStep("Exposure verified but save failed: " + persisted.ErrorMessage);
                    return;
                }
                saved = true;
                var step = ExposureSteps[4];
                step.Status = "Passed";
                step.Detail = "Saved exposure " + camera.Exposure.ToString("F1") +
                    " with actual dark/white image measurements.";
                step.Duration = (_exposureRunClock.Elapsed - _exposureStepStarted)
                    .TotalSeconds.ToString("F1") + " s";
                await RunBottomExposurePhaseAsync(machine);
            }
            catch (Exception ex)
            {
                FailExposureStep("Camera exposure calibration stopped: " + ex.Message);
            }
            finally
            {
                // The sampling engine restores failed tuning itself. Restore the
                // original camera baseline and profile override when verification
                // or persistence fails AFTER a successful candidate measurement.
                if (tuned && !saved && camera != null)
                {
                    camera.Exposure = previousExposure;
                    if (fiducialProfile != null)
                        fiducialProfile.Exposure = previousProfileExposure;
                }
                _exposureRunClock.Stop();
                RaisePropertyChanged(nameof(ExposureElapsed));
                ExposureCalibrationRunning = false;
            }
        }

        private async Task RunBottomExposurePhaseAsync(IMachine machine)
        {
            BottomExposurePhase = true;
            StartExposureStep(5, "Checking empty nozzle and bottom camera route.");
            var capture = machine.PartInspectionCaptureService;
            var camera = machine.Settings.Cameras.FirstOrDefault(c => c.CameraType?.Value == CameraTypes.PartInspection);
            var head = machine.Settings.ToolHeads.Where(h => h.CurrentNozzle != null)
                .OrderBy(h => h.HeadIndex).FirstOrDefault();
            bool ContextValid() => ReferenceEquals(machine, Machine) && machine.Connected && machine.WasMachineHomed &&
                machine.Mode == OperatingMode.Manual && !machine.IsLocating &&
                !machine.LeftVacuumPump && !machine.RightVacuumPump &&
                ReferenceEquals(machine.PartInspectionCaptureService, capture) &&
                ReferenceEquals(capture?.Camera, camera);
            bool ControllerIdle() => !machine.Busy && machine.ToSendQueueCount == 0 &&
                machine.UnacknowledgedBytesSent == 0;
            bool Ready() => ContextValid() && ControllerIdle();
            string State() => $"Connected={machine.Connected}, Homed={machine.WasMachineHomed}, Mode={machine.Mode}, " +
                $"Locating={machine.IsLocating}, Vacuum={machine.LeftVacuumPump}/{machine.RightVacuumPump}, " +
                $"Busy={machine.Busy}, Queued={machine.ToSendQueueCount}, Unacknowledged={machine.UnacknowledgedBytesSent}.";
            async Task WaitForSettled(string phase)
            {
                // Firmware acknowledgment may precede the next status-parser update.
                // Wait only for transient busy/queue state, never for lost safety context.
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var quiet = 0;
                while (clock.ElapsedMilliseconds < 5000)
                {
                    if (!ContextValid())
                        throw new InvalidOperationException(phase + ": machine readiness changed. " + State());
                    quiet = ControllerIdle() ? quiet + 1 : 0;
                    if (quiet >= 3) return;
                    await Task.Delay(100);
                }
                throw new InvalidOperationException(phase + ": controller did not settle after acknowledgment. " + State());
            }
            async Task Idle(string phase)
            {
                var result = await machine.SpinUntilIdleAsync(10000);
                if (!result.Successful)
                    throw new InvalidOperationException(phase + ": motion acknowledgment failed: " + result.ErrorMessage);
                await WaitForSettled(phase);
            }
            if (camera == null || capture == null || head == null || !ContextValid() ||
                machine.Settings.FirmwareType != FirmwareTypes.LumenPnP_V4_Marlin)
                throw new InvalidOperationException("Bottom exposure requires an idle homed LumenPnP Marlin machine, installed empty nozzle and active bottom camera.");
            await WaitForSettled("Before bottom-camera setup");
            if (!NozzleInspectionPickHeight.TryResolveCommonZ(head.HeadIndex, head.PickHeight,
                    machine.Settings.SafMoveHeight, out var inspectionZ, out var heightError))
                throw new InvalidOperationException(heightError);
            if (head.PickHeight <= 0)
                throw new InvalidOperationException("Configure the selected head pick height before bottom exposure.");
            machine.SetVisionProfile(CameraTypes.PartInspection, VisionProfile.VisionProfile_PartInspection);
            var profile = camera.CurrentVisionProfile;
            if (profile?.Key != VisionProfile.VisionProfile_PartInspection || camera.ProfileSource != VisionProfileSource.Camera)
                throw new InvalidOperationException("Standard bottom-camera Part Inspection profile unavailable.");
            var ready = await capture.EnsureCaptureReadyAsync();
            if (!ready.Successful)
                throw new InvalidOperationException("Bottom camera not ready: " + ready.ErrorMessage);
            await WaitForSettled("After bottom-camera setup");
            var location = await machine.GetCurrentLocationAsync(5000);
            if (!location.Successful || location.Result == null)
                throw new InvalidOperationException("Could not read controller XY.");
            if (!NozzleRunoutMotionPreflight.TryValidate(location.Result, head.Offset, true,
                    camera.AbsolutePosition, machine.Settings.WorkAreaSize, out var routeError,
                    machine.CurrentMachineToolHead?.Offset))
                throw new InvalidOperationException(routeError);
            machine.SendSafeMoveHeight();
            await Idle("Raise to safe height");
            var atSafe = await machine.GetCurrentLocationAsync(5000);
            if (!atSafe.Successful || !double.IsFinite(machine.ToolCommonZ) ||
                Math.Abs(machine.ToolCommonZ - machine.Settings.SafMoveHeight) > 0.20)
                throw new InvalidOperationException("Safe height was not verified.");
            if (machine.CurrentMachineToolHead != null)
            {
                await machine.MoveToCameraAsync();
                await Idle("Restore camera navigation");
                var after = await machine.GetCurrentLocationAsync(5000);
                if (machine.CurrentMachineToolHead != null || !after.Successful ||
                    !FeederOriginCalibrationMath.SamePosition(after.Result, location.Result, 0.5))
                    throw new InvalidOperationException("Camera coordinate reset did not preserve XY.");
            }
            machine.GotoPoint(camera.AbsolutePosition);
            await Idle("Approach bottom camera");
            var atCamera = await machine.GetCurrentLocationAsync(5000);
            if (!atCamera.Successful || !FeederOriginCalibrationMath.SamePosition(atCamera.Result, camera.AbsolutePosition, 0.5))
                throw new InvalidOperationException("Bottom camera XY was not verified.");
            await machine.MoveToToolHeadAsync(head);
            await Idle("Select nozzle at bottom camera");
            var atHead = await machine.GetCurrentLocationAsync(5000);
            if (!atHead.Successful || !ReferenceEquals(machine.CurrentMachineToolHead, head) ||
                !FeederOriginCalibrationMath.SamePosition(atHead.Result, camera.AbsolutePosition, 0.5) ||
                !double.IsFinite(machine.ToolCommonZ) ||
                Math.Abs(machine.ToolCommonZ - machine.Settings.SafMoveHeight) > 0.20)
                throw new InvalidOperationException("Nozzle XY or safe Z could not be verified before descent.");
            machine.SendCommand(string.Format(System.Globalization.CultureInfo.InvariantCulture, "G0 Z{0:0.###} F5000", inspectionZ));
            await Idle("Lower to pick height");
            var atInspection = await machine.GetCurrentLocationAsync(5000);
            var headZ = head.HeadIndex == 1 ? machine.LeftToolHeadZ : machine.RightToolHeadZ;
            if (!atInspection.Successful || !FeederOriginCalibrationMath.SamePosition(atInspection.Result, camera.AbsolutePosition, 0.5) ||
                !double.IsFinite(machine.ToolCommonZ) || !double.IsFinite(headZ) ||
                Math.Abs(machine.ToolCommonZ - inspectionZ) > 0.20 || Math.Abs(headZ - head.PickHeight) > 0.20)
                throw new InvalidOperationException("Inspection pick height not verified. Review machine position.");
            var previousExposure = camera.Exposure;
            var previousOverride = profile.Exposure;
            var saved = false;
            try
            {
                StartExposureStep(6, "Sampling disk brightness inside a conservative annulus.");
                // Manual-mode M114 polling uses the same command queue/Busy
                // flag as motion. Pause only routine polling during this
                // stationary optical measurement, not explicit readbacks.
                var locationPolling = machine.LocationUpdateEnabled;
                LagoVista.Core.Validation.InvokeResult tune;
                try
                {
                    machine.LocationUpdateEnabled = false;
                    await WaitForSettled("Before disk sampling (position polling paused)");
                    tune = await capture.AutoTuneExposureAsync();
                }
                finally
                {
                    machine.LocationUpdateEnabled = locationPolling;
                }
                var qualified = tune.Successful && capture.ExposureTuneProgress?.Usable == true &&
                    ReferenceEquals(camera.CurrentVisionProfile, profile);
                if (!qualified)
                {
                    ExposureSteps[6].Status = "Failed";
                    ExposureSteps[6].Detail = tune.ErrorMessage ?? "Disk brightness was not qualified.";
                    ExposureSteps[6].Duration = (_exposureRunClock.Elapsed - _exposureStepStarted).TotalSeconds.ToString("F1") + " s";
                }
                StartExposureStep(7, "Returning nozzle to safe height and camera navigation.");
                await WaitForSettled("After disk sampling");
                if (!Ready() || !ReferenceEquals(machine.CurrentMachineToolHead, head))
                    throw new InvalidOperationException("Machine state changed during exposure tuning. Review nozzle position. " + State());
                machine.SendSafeMoveHeight();
                await Idle("Return nozzle to safe height");
                var safe = await machine.GetCurrentLocationAsync(5000);
                if (!safe.Successful || !double.IsFinite(machine.ToolCommonZ) ||
                    Math.Abs(machine.ToolCommonZ - machine.Settings.SafMoveHeight) > 0.20)
                    throw new InvalidOperationException("Nozzle safe height not verified.");
                if (!NozzleRunoutMotionPreflight.TryValidateCameraReturn(safe.Result, head.Offset,
                        machine.Settings.WorkAreaSize, out var returnError))
                    throw new InvalidOperationException(returnError);
                await machine.MoveToCameraAsync();
                await Idle("Return to camera navigation");
                var returned = await machine.GetCurrentLocationAsync(5000);
                if (!returned.Successful || machine.CurrentMachineToolHead != null ||
                    !FeederOriginCalibrationMath.SamePosition(returned.Result, safe.Result, 0.5) ||
                    !double.IsFinite(machine.ToolCommonZ) ||
                    Math.Abs(machine.ToolCommonZ - machine.Settings.SafMoveHeight) > 0.20)
                    throw new InvalidOperationException("Camera navigation return not verified.");
                if (!qualified)
                {
                    ExposureSteps[7].Status = "Passed";
                    ExposureSteps[7].Duration = (_exposureRunClock.Elapsed - _exposureStepStarted).TotalSeconds.ToString("F1") + " s";
                    _exposureCurrentStep = 6;
                    ExposureCalibrationStatus = "Bottom exposure not qualified: " + tune.ErrorMessage;
                    machine.AddStatusMessage(StatusMessageTypes.Warning, ExposureCalibrationStatus);
                    return;
                }
                StartExposureStep(8, "Saving verified bottom-camera baseline.");
                profile.Exposure = null;
                var persist = await MachineRepo.SaveCurrentMachineAsync();
                if (!persist.Successful) throw new InvalidOperationException(persist.ErrorMessage);
                saved = true;
                ExposureSteps[8].Status = "Passed";
                ExposureSteps[8].Detail = $"Saved bottom exposure {camera.Exposure:F1}; Part Inspection inherits.";
                ExposureSteps[8].Duration = (_exposureRunClock.Elapsed - _exposureStepStarted).TotalSeconds.ToString("F1") + " s";
                ExposureCalibrationStatus = $"Both camera exposures calibrated and saved: top {SelectedMachineCamera.Exposure:F1}, bottom {camera.Exposure:F1}.";
            }
            finally
            {
                if (!saved)
                {
                    camera.Exposure = previousExposure;
                    profile.Exposure = previousOverride;
                }
            }
        }

        private async Task AutoTuneCameraExposureAsync()
        {
            await RunExposureCalibrationAsync();
        }

        protected void MoveToSelectedCamera()
        {
            if (SelectedMachineCamera == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.FatalError, "Please select a camera first.");
            }
            else
            {
                // The fixed bottom camera is located using the moving top
                // (Position) camera. Activate the locator profile on the
                // viewing camera, not on the bottom camera being located.
                // Keep other camera-selection operations unchanged.
                if (SelectedMachineCamera.CameraType?.Value == CameraTypes.PartInspection)
                    Machine.SetVisionProfile(CameraTypes.Position, VisionProfile.VisionProfile_CameraLocator);

                Machine.GotoPoint(SelectedMachineCamera.AbsolutePosition);
                Machine.SendCommand($"G0 Z{SelectedMachineCamera.FocusHeight}");
            }
         }


        MachineStagingPlate _selectedStagingPlate;
        public MachineStagingPlate SelectedStagingPlate
        { 
            get => _selectedStagingPlate;
            set
            {
                Set(ref _selectedStagingPlate, value);
                RaiseCanExecuteChanged();
            }
        }

        MachineFeederRail _selectedFeederRail;
        public MachineFeederRail SelectedFeederRail 
        {
            get => _selectedFeederRail;
            set
            {
                Set(ref _selectedFeederRail, value);
                RaiseCanExecuteChanged();
            }
        }        

        MachineCamera _selectedMachineCamera;
        public MachineCamera SelectedMachineCamera
        {
            get => _selectedMachineCamera;
            set
            {
                Set(ref _selectedMachineCamera, value);
                CameraMeasuredMM = null;
                ClearAllVisionProfilePixelOverrides = false;
                CameraCalibrationStatus = "Measure the displayed 200px square to calibrate the selected camera.";
                SetCameraPixelsPerMMCommand.RaiseCanExecuteChanged();
                RaiseCanExecuteChanged();
            }
        }

        ToolNozzleTip _selectedNozzleTip;
        public ToolNozzleTip SelectedNozzleTip
        {
            get => _selectedNozzleTip;
            set => Set(ref _selectedNozzleTip, value);  
        }

        public RelayCommand SetStagingPlateReferenceHole1LocationCommand { get; }
        public RelayCommand SetStagingPlateReferenceHole2LocationCommand { get; }
        public RelayCommand SetFirstAutoFeederOriginCommand { get; }
        
        
        public RelayCommand SetCameraLocationCommand { get; }
        public RelayCommand SetCameraPixelsPerMMCommand { get; }
        public RelayCommand AutoTuneCameraExposureCommand { get; }
        public RelayCommand SetMachineFiducialCommand { get; }
        public RelayCommand MoveToMachineFiducialCommand { get; }

        public RelayCommand MoveToStagingPlateReferenceHole1LocationCommand { get; }
        public RelayCommand MoveToStagingPlateReferenceHole2LocationCommand { get; }

        public RelayCommand MoveToFirstAutoFeederOriginCommand { get; }

        public RelayCommand MoveToCameraLocationCommand { get; }
        
        public RelayCommand SetDefaultSafeMoveHeightCommand { get; }
        public RelayCommand MoveToDefaultSafeMoveHeightCommand { get; }
        public RelayCommand SetDefaultPCBOrigin {get;}
        public RelayCommand MoveToDefaultPCBOrigin { get; }

        public RelayCommand CaptureKnownLocationCommand { get; }
        public RelayCommand MoveToKnownLocationCommand { get; }
        

        private bool _useCalibratedLocation;
        public bool UseCalibratedLocation
        {
            get => _useCalibratedLocation;
            set => Set(ref _useCalibratedLocation, value);
        }
    }
}
