// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 9b0fa03d4c6f50ced258c2080b20ba6d7736e2198efe1def70c5c368ef1fabf6
// IndexVersion: 2
// --- END CODE INDEX META ---
using DirectShowLib;
using Emgu.CV;
using Emgu.CV.Structure;
using LagoVista.Core;
using LagoVista.Core.Commanding;
using LagoVista.Core.Models;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models;
using LagoVista.Manufacturing.Models.Resources;
using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Interfaces.Services;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace LagoVista.PickAndPlace.App.Services
{
    public class ImageCaptureService : MachineViewModelBase, IImageCaptureService
    {
        private bool _running;
        private DateTimeOffset _lastFrameUtc;
        public DateTimeOffset LastProcessedFrameUtc => _lastFrameUtc;

        // A connected device without fresh processed images is NOT ready.
        public bool IsCapturing => _running && _capture != null &&
            _lastFrameUtc != default(DateTimeOffset) &&
            (DateTimeOffset.UtcNow - _lastFrameUtc).TotalSeconds <= 3.0;

        public async Task<InvokeResult> EnsureCaptureReadyAsync()
        {
            if (Camera == null)
                return InvokeResult.FromError("Bottom-camera service is not bound to the machine.");
            if (EntityHeader.IsNullOrEmpty(Camera.CameraDevice))
                return InvokeResult.FromError("The configured bottom camera has no connected capture device.");
            if (IsCapturing)
                return InvokeResult.Success;
            if (_capture == null)
                StartCapture(); // Existing WPF device initialization.
            for (var poll = 0; poll < 80; poll++)
            {
                if (IsCapturing && CaptureFrameSize.Width > 0 &&
                    CaptureFrameSize.Height > 0)
                    return InvokeResult.Success;
                await Task.Delay(100);
            }
            return InvokeResult.FromError(
                "Bottom camera did not produce a fresh frame within 8 seconds. " +
                "Check device connection; no nozzle movement will be sent.");
        }
        private System.Drawing.Size _captureSourceFrameSize;
        public System.Drawing.Size CaptureSourceFrameSize
        {
            get => _captureSourceFrameSize;
            private set => Set(ref _captureSourceFrameSize, value);
        }
        public System.Drawing.Size CaptureFrameSize { get; private set; }

        private string _captureDiagnostics = "Camera has not been opened.";
        public string CaptureDiagnostics
        {
            get => _captureDiagnostics;
            private set => Set(ref _captureDiagnostics, value);
        }
        private System.Drawing.Size _captureRequestedFrameSize;
        private bool _captureWidthSetSupported;
        private bool _captureHeightSetSupported;
        private bool _autoExposureSetSupported;
        private bool _brightnessSetSupported;
        private bool _contrastSetSupported;
        private bool _exposureSetSupported;
        private bool _focusSetSupported;
        private bool _captureDiagnosticsDirty = true;

        private long _processedRectangleFrameId;
        private long _lastRectangleDetectedFrameId;
        private PocketRectangleFrameObservation _latestRectangleFrame;
        public PocketRectangleFrameObservation LatestRectangleFrame =>
            System.Threading.Volatile.Read(ref _latestRectangleFrame);

        private long _pocketObservationEpoch;
        private long _appliedPocketObservationEpoch;
        private PocketCalibrationObservation _latestPocketCalibration;
        public PocketCalibrationObservation LatestPocketCalibration => System.Threading.Volatile.Read(ref _latestPocketCalibration);
        public long BeginPocketCalibrationObservation()
        {
            System.Threading.Volatile.Write(ref _latestPocketCalibration,null);
            return System.Threading.Interlocked.Increment(ref _pocketObservationEpoch);
        }

        // Sample the original camera image, not its thresholded outline.
        // White tape uses dense regional statistics; black/clear retain v1.
        // Mirror back to source coordinates; keep a canonical long-axis direction.
        private static double[] SamplePocketAppearance(Image<Bgr,byte> image, RotatedRect rect, MachineCamera camera,bool denseWhite)
        {
            var width=rect.Size.Width;
            var height=rect.Size.Height;
            var angle=(double)rect.Angle;
            if(width<height) { var tmp=width; width=height; height=tmp; angle+=90; }
            angle=((angle+90)%180+180)%180-90;
            if(width<12 || height<12 || !double.IsFinite(angle)) return null;
            var radians=angle*Math.PI/180;
            var cos=Math.Cos(radians); var sin=Math.Sin(radians);
            if(denseWhite)
            {
                var patch=new double[TapePocketPresence.DenseHeight,TapePocketPresence.DenseWidth];
                for(int row=0;row<TapePocketPresence.DenseHeight;row++)
                    for(int col=0;col<TapePocketPresence.DenseWidth;col++)
                    {
                        var u=((col+.5)/TapePocketPresence.DenseWidth-.5)*width*.86;
                        var v=((row+.5)/TapePocketPresence.DenseHeight-.5)*height*.78;
                        var x=(int)Math.Round(rect.Center.X+u*cos-v*sin);
                        var y=(int)Math.Round(rect.Center.Y+u*sin+v*cos);
                        if(camera.MirrorXAxis) x=image.Width-1-x;
                        if(camera.MirrorYAxis) y=image.Height-1-y;
                        if(x<0||x>=image.Width||y<0||y>=image.Height) return null;
                        var pixel=image[y,x];
                        patch[row,col]=(pixel.Blue*.114+pixel.Green*.587+pixel.Red*.299)/255.0;
                    }
                return TapePocketPresence.DescribeDenseWhitePocket(patch);
            }
            var values=new double[TapePocketPresence.FeatureCount];
            for(int row=0;row<3;row++)
                for(int col=0;col<5;col++)
                {
                    double sum=0;
                    for(int sy=0;sy<3;sy++)
                        for(int sx=0;sx<3;sx++)
                        {
                            var u=((col+(sx+.5)/3)/5-.5)*width*.86;
                            var v=((row+(sy+.5)/3)/3-.5)*height*.78;
                            var x=(int)Math.Round(rect.Center.X+u*cos-v*sin);
                            var y=(int)Math.Round(rect.Center.Y+u*sin+v*cos);
                            if(camera.MirrorXAxis) x=image.Width-1-x;
                            if(camera.MirrorYAxis) y=image.Height-1-y;
                            if(x<0||x>=image.Width||y<0||y>=image.Height) return null;
                            var pixel=image[y,x];
                            sum+=(pixel.Blue*.114+pixel.Green*.587+pixel.Red*.299)/255.0;
                        }
                    values[row*5+col]=sum/9;
                }
            return values;
        }

        public bool? FeederBarcodeVertical { get; set; }
        private double _lastBrightness = -9999;
        private double _lastFocus = -9999;
        private double _lastExposure = -9999;

        private CameraExposureTuneProgress _exposureTuneProgress;
        public CameraExposureTuneProgress ExposureTuneProgress
        {
            get => _exposureTuneProgress;
            private set => Set(ref _exposureTuneProgress, value);
        }
        private double _lastTopContrast = -9999;
        private const double AutoTuneExposureMinimum = -10.0;
        private const double AutoTuneExposureMaximum = 10.0;
        private const double AutoTuneInitialStep = 1.0;
        private const double AutoTuneMinimumStep = 0.1;
        private const double AutoTuneDarkTarget = 64.0;
        private const double AutoTuneDarkTolerance = 8.0;
        private const double AutoTuneWhiteMinimum = 225.0;
        private const double AutoTuneWhiteCeiling = 248.0;
        private const int AutoTuneSettleFrames = 4;
        private const int AutoTuneSampleFrames = 10;
        private const int AutoTuneMaximumIterations = 24;

        private bool _autoTuneExposureRequested;
        private VisionProfile _autoTuneBoardProfile;
        private TopCameraIllumination.Acquisition _exposureIllumination;
        private TaskCompletionSource<InvokeResult> _autoTuneExposureCompletion;
        private bool _nozzleTuneRequested;
        private TaskCompletionSource<InvokeResult<DarkCircularOpeningLocator.TuneResult>> _nozzleTuneCompletion;
        VideoCapture _capture;

        private object _captureLocker = new object();
        private TaskCompletionSource<byte[]> _pendingBarcodeFrame;
        private TaskCompletionSource<byte[]> _pendingRectangleTuningFrame;

        public ComponentRectangleExpectation RectangleTuningExpectation => System.Threading.Volatile.Read(ref _componentRectangleExpectation);
        public HeldPartPose LatestHeldPartPose
        {
            get
            {
                if (!IsCapturing || Machine?.Busy != false || CameraType != CameraTypes.PartInspection ||
                    Profile?.PerformShapeDetection != true) return null;
                var pose = _shapeDetectorService.LatestHeldPartPose;
                return pose != null && pose.Fresh(RectangleTuningExpectation, DateTimeOffset.UtcNow) ? pose : null;
            }
        }

        public string HeldPartInspectionStrategy
        {
            get
            {
                var expectation = RectangleTuningExpectation;
                if (expectation == null || expectation.IsPocket)
                    return "Inspection not armed — click Bottom camera again.";
                if (Profile?.PerformShapeDetection != true)
                    return "Inspection armed — enable Shape detection on bottom camera.";
                if (expectation.AsymmetricPinCount > 0)
                    return $"Inspection armed: SOT23-{expectation.AsymmetricPinCount} pin pattern.";
                return Profile.FindRectangles
                    ? "Inspection armed: body rectangle."
                    : "Body inspection armed — enable Find rectangles.";
            }
        }

        // Capture one raw frame before overlays. No motion, illumination or profile writes.
        public async Task<InvokeResult<byte[]>> CaptureRectangleTuningFrameAsync()
        {
            if (!IsCapturing || Machine?.Busy != false)
                return InvokeResult<byte[]>.FromError("Start the camera and wait for the machine to be idle.");
            var request = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_captureLocker)
            {
                if (_pendingRectangleTuningFrame != null)
                    return InvokeResult<byte[]>.FromError("A tuning frame is already pending.");
                _pendingRectangleTuningFrame = request;
            }
            try
            {
                if (await Task.WhenAny(request.Task, Task.Delay(2500)) != request.Task)
                    return InvokeResult<byte[]>.FromError("Timed out capturing a tuning frame.");
                var bytes = await request.Task;
                return bytes == null ? InvokeResult<byte[]>.FromError("Capture stopped or machine moved.") : InvokeResult<byte[]>.Create(bytes);
            }
            finally
            {
                lock (_captureLocker)
                    if (ReferenceEquals(_pendingRectangleTuningFrame, request)) _pendingRectangleTuningFrame = null;
            }
        }

        IShapeDetectorService<Image<Bgr, byte>> _shapeDetectorService;
        CameraTypes _cameraType;
        public ImageCaptureService(IMachineRepo machineRepo, IShapeDetectorService<Image<Bgr, byte>> shapeDetectorService) : base(machineRepo)
        {
            _shapeDetectorService = shapeDetectorService ?? throw new ArgumentNullException(nameof(shapeDetectorService));

            StartCaptureCommand = new RelayCommand(StartCapture);
            StopCaptureCommand = new RelayCommand(StopCapture);
            CenterFoundItemCommand = CreatedMachineConnectedCommand(CenterFoundItem);
        }

        protected override void MachineChanged(IMachine machine)
        {
            BindCamera(machine);
        }

        private VisionProfile _observedScaleProfile;

        private void ObserveCurrentProfileScale()
        {
            if (_observedScaleProfile != null)
                _observedScaleProfile.PropertyChanged -= VisionProfile_PropertyChanged;

            _observedScaleProfile = Camera?.CurrentVisionProfile;
            if (_observedScaleProfile != null)
                _observedScaleProfile.PropertyChanged += VisionProfile_PropertyChanged;
        }

        private void VisionProfile_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(VisionProfile.PerformShapeDetection) ||
                e.PropertyName == nameof(VisionProfile.FindRectangles))
                RaisePropertyChanged(nameof(HeldPartInspectionStrategy));
            if (e.PropertyName == nameof(VisionProfile.PixelsPerMM))
            {
                // MVLocatedCircle captures px/mm at construction. Invalidate
                // those tracked circles immediately when a profile override changes.
                _shapeDetectorService.Reset();
            }
        }

        private void BindCamera(IMachine machine)
        {
            System.Threading.Volatile.Write(ref _componentRectangleExpectation, null);
            if (Camera != null)
                Camera.PropertyChanged -= Camera_PropertyChanged;
            if (_observedScaleProfile != null)
                _observedScaleProfile.PropertyChanged -= VisionProfile_PropertyChanged;
            _observedScaleProfile = null;

            Camera = machine.Settings.Cameras.FirstOrDefault(c => c.CameraType.Value == CameraType);
            if (Camera != null)
            {
                Camera.CurrentVisionProfile = Camera.VisionProfiles.FirstOrDefault(prf => prf.Key == VisionProfile.VisionProfile_Defauilt);
                if (Camera.CurrentVisionProfile == null)
                {
                    var profile = new VisionProfile()
                    {
                        Id = Guid.NewGuid().ToId(),
                        Key = VisionProfile.VisionProfile_Defauilt,
                        Name = ManufacturingResources.VisionProfile_Defauilt
                    };

                    Camera.VisionProfiles.Add(profile);
                    Camera.CurrentVisionProfile = profile;
                }

                Camera.PropertyChanged += Camera_PropertyChanged;
                ObserveCurrentProfileScale();
                _shapeDetectorService.Reset();
            }
        }

        private void Camera_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if(e.PropertyName == nameof(Camera.CurrentVisionProfile))
            {
                System.Threading.Volatile.Write(ref _componentRectangleExpectation, null);
                // A new vision profile may be looking for an entirely different circle.
                ObserveCurrentProfileScale();
                _shapeDetectorService.Reset();
                RaisePropertyChanged(nameof(Profile));
                RaisePropertyChanged(nameof(HeldPartInspectionStrategy));
            }
            else if (e.PropertyName == nameof(Camera.PixelsPerMM))
            {
                // Camera-level calibration also invalidates all tracked circles;
                // they retain their original px/mm value otherwise.
                _shapeDetectorService.Reset();
            }
        }

        private ComponentRectangleExpectation _componentRectangleExpectation;

        public void SetComponentRectangleExpectation(ComponentRectangleExpectation expectation)
        {
            System.Threading.Volatile.Write(ref _componentRectangleExpectation, expectation);
            RaisePropertyChanged(nameof(HeldPartInspectionStrategy));
            System.Threading.Volatile.Write(ref _latestRectangleFrame, null);
            BeginPocketCalibrationObservation();
            _shapeDetectorService.Reset();
        }

        public void ResetDetections()
        {
            BeginPocketCalibrationObservation();
            _shapeDetectorService.Reset();
        }

        public async Task<InvokeResult<byte[]>> CaptureFeederBarcodeSignalAsync()
        {
            if (!_running || _capture == null ||
                Profile?.Key != VisionProfile.VisionProfile_FeederBarcode ||
                !FeederBarcodeVertical.HasValue)
                return InvokeResult<byte[]>.FromError(
                    "Start the position camera, select Feeder Barcode, and select a feeder orientation.");

            await using var illumination = await Machine.BeginTopCameraAcquisitionAsync(2500);
            TaskCompletionSource<byte[]> request;
            lock (_captureLocker)
            {
                if (_pendingBarcodeFrame != null)
                    return InvokeResult<byte[]>.FromError("A barcode frame is already being requested.");

                request = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingBarcodeFrame = request;
            }

            var finished = await Task.WhenAny(request.Task, Task.Delay(2500));
            if (finished != request.Task)
            {
                lock (_captureLocker)
                {
                    if (_pendingBarcodeFrame == request)
                        _pendingBarcodeFrame = null;
                }
                return InvokeResult<byte[]>.FromError("Timed out capturing a fresh feeder barcode frame.");
            }

            illumination.ThrowIfInvalid();
            var sample = await request.Task;
            return sample == null
                ? InvokeResult<byte[]>.FromError("Camera capture stopped during feeder barcode scan.")
                : InvokeResult<byte[]>.Create(sample);
        }

        private static bool IsFeederTapeProfile(string key) =>
            key == VisionProfile.VisionProfile_TapeHoleBlackTape ||
            key == VisionProfile.VisionProfile_TapeHoleBlackTapeWhiteTray ||
            key == VisionProfile.VisionProfile_TapeHoleBlackTapeBlackTray ||
            key == VisionProfile.VisionProfile_TapeHoleWhiteTape ||
            key == VisionProfile.VisionProfile_TapeHoleClearTape ||
            key == VisionProfile.VisionProfile_PartInWhiteTape;

        /// <summary>
        /// Tape-hole counterpart of the second Play corner jog. The requested
        /// circle must still be the exact same stable detector object; do not
        /// substitute the nearest/newest circle during an automated move.
        /// </summary>
        public InvokeResult TryJogToObservedCircle(Guid circleId,
            double expectedOffsetX, double expectedOffsetY, string expectedProfileKey)
        {
            if (CameraType != CameraTypes.Position ||
                !IsFeederTapeProfile(expectedProfileKey) ||
                Profile?.Key != expectedProfileKey ||
                !Machine.Connected || Machine.Mode != OperatingMode.Manual ||
                !Machine.WasMachineHomed || !Machine.WasMachinOriginCalibrated ||
                Machine.Busy)
                return InvokeResult.FromError(
                    "Tape-hole Jog requires an idle, connected, homed machine in Manual mode with the original tape profile.");

            var circle = _shapeDetectorService.FoundCircles
                .SingleOrDefault(item => item.Id == circleId);
            if (circle == null || circle.CameraType != CameraTypes.Position ||
                !circle.Stabilized || !circle.PositionStable || circle.RadiusMM <= 0)
                return InvokeResult.FromError(
                    "The expected stable tape-hole observation is no longer available.");

            var correction = circle.OffsetMM;
            if (Double.IsNaN(expectedOffsetX) || Double.IsInfinity(expectedOffsetX) ||
                Double.IsNaN(expectedOffsetY) || Double.IsInfinity(expectedOffsetY) ||
                Math.Abs(correction.X - expectedOffsetX) > 0.1 ||
                Math.Abs(correction.Y - expectedOffsetY) > 0.1)
                return InvokeResult.FromError(
                    "Tape-hole observation changed before jog; reacquire it.");

            var machineXY = new Point2D<double>(
                Machine.MachinePosition.X,
                Machine.MachinePosition.Y);

            if (!FeederAutoCornerJogMath.TryTarget(machineXY,
                    correction.X, correction.Y, Machine.Settings.WorkAreaSize, out _))
                return InvokeResult.FromError(
                    "Tape-hole correction exceeds the 10 mm per-axis limit or the machine work area.");

            Machine.AddStatusMessage(StatusMessageTypes.Info,
                $"Tape-hole second Play jog X={correction.X:+0.00;-0.00;0.00}, " +
                $"Y={correction.Y:+0.00;-0.00;0.00} mm.");
            Machine.SendSafeMoveHeight();
            Machine.GotoPoint(correction, relativeMove: true);
            _shapeDetectorService.Reset();
            return InvokeResult.Success;
        }

        private bool _bottomNozzleJogRunning;

        /// <summary>
        /// The fixed bottom camera sees the moving nozzle, not a stationary
        /// feature beneath a moving camera. Unlike top-camera centering, its
        /// observed offset must be negated to move the nozzle toward center.
        /// This does one small operator-triggered XY jog, never an unbounded
        /// sequence or a change to Z/tool selection.
        /// </summary>
        private async Task CenterBottomNozzleAsync()
        {
            if (_bottomNozzleJogRunning)
            {
                Machine.AddStatusMessage(StatusMessageTypes.Warning,
                    "A bottom-camera nozzle jog is already in progress.");
                return;
            }
            _bottomNozzleJogRunning = true;
            try
            {
                var machine = Machine;
                var camera = Camera;
                var profile = Profile;
                var head = machine?.CurrentMachineToolHead;
                if (camera == null || camera.CameraType?.Value != CameraTypes.PartInspection ||
                    (profile?.Key != VisionProfile.VisionProfile_Nozzle &&
                     profile?.Key != VisionProfile.VisionProfile_NozzleCalibration) ||
                    !IsCapturing || machine == null || !machine.Connected ||
                    machine.Mode != OperatingMode.Manual || !machine.WasMachineHomed ||
                    !machine.WasMachinOriginCalibrated || machine.Busy ||
                    head?.CurrentNozzle == null || head.Offset == null ||
                    camera.EffectivePixelsPerMM <= 0)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "Nozzle jog requires a live bottom camera, stable Nozzle profile, " +
                        "installed selected head, and an idle, homed machine in Manual mode.");
                    return;
                }

                var candidates = _shapeDetectorService.FoundCircles
                    .Where(item => item.CameraType == CameraTypes.PartInspection &&
                                   item.Stabilized && item.PositionStable &&
                                   item.RadiusMM > 0)
                    .ToList();
                if (candidates.Count != 1)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        $"Bottom-camera jog requires exactly one stable nozzle circle; found {candidates.Count}. No movement sent.");
                    return;
                }

                var circle = candidates[0];
                var pixelsPerMm = camera.EffectivePixelsPerMM;
                if (Math.Abs(circle.PixelsPerMM - pixelsPerMm) > 0.0001)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        $"Nozzle circle was detected at {circle.PixelsPerMM:F2} px/mm, but the active " +
                        $"camera profile uses {pixelsPerMm:F2} px/mm. Reacquire before jogging.");
                    _shapeDetectorService.Reset();
                    return;
                }
                // Use full pixel resolution. MVLocatedCircle.OffsetMM rounds to
                // 0.1 mm and can leave a visible residual centering error.
                var observation = new Point2D<double>(
                    circle.OffsetPixels.X / pixelsPerMm,
                    -circle.OffsetPixels.Y / pixelsPerMm);
                if (Math.Abs(observation.X) <= profile.ErrorToleranceMM &&
                    Math.Abs(observation.Y) <= profile.ErrorToleranceMM)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Info,
                        "Nozzle is already centered within the vision profile's tolerance.");
                    return;
                }

                var location = await machine.GetCurrentLocationAsync(5000);
                if (!location.Successful || location.Result == null)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "Could not read controller XY for bottom-camera nozzle jog; no movement sent.");
                    return;
                }

                // Awaiting M114 gives another opportunity for motion, tool
                // selection, or the tracked target to change. Revalidate all.
                if (!ReferenceEquals(Machine, machine) || !ReferenceEquals(Camera, camera) ||
                    !ReferenceEquals(Profile, profile) ||
                    !ReferenceEquals(machine.CurrentMachineToolHead, head) ||
                    !machine.Connected || machine.Mode != OperatingMode.Manual ||
                    !machine.WasMachineHomed || machine.Busy || !IsCapturing ||
                    !_shapeDetectorService.FoundCircles.Any(c => ReferenceEquals(c, circle)) ||
                    !circle.Stabilized || !circle.PositionStable ||
                    Math.Abs(circle.PixelsPerMM - pixelsPerMm) > 0.0001 ||
                    Math.Abs(circle.OffsetPixels.X / pixelsPerMm - observation.X) > 0.10 ||
                    Math.Abs(-circle.OffsetPixels.Y / pixelsPerMm - observation.Y) > 0.10)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "Machine or nozzle observation changed during jog preflight; reacquire the circle. No movement sent.");
                    return;
                }

                if (!NozzleOpticalJogMath.TryPlan(location.Result, observation,
                    head.Offset, machine.Settings.WorkAreaSize,
                    out var relativeJog, out var reason))
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "Bottom-camera nozzle jog blocked: " + reason);
                    return;
                }

                Machine.AddStatusMessage(StatusMessageTypes.Info,
                    $"Bottom-camera nozzle jog: observed X={observation.X:+0.000;-0.000;0.000}, " +
                    $"Y={observation.Y:+0.000;-0.000;0.000} mm; physical XY correction " +
                    $"X={relativeJog.X:+0.000;-0.000;0.000}, " +
                    $"Y={relativeJog.Y:+0.000;-0.000;0.000} mm; " +
                    $"scale={pixelsPerMm:F2} px/mm " +
                    $"({(profile.PixelsPerMM.HasValue ? "profile override" : "camera calibration")}).");

                // The nozzle is already at bottom-camera inspection height.
                // Keep Z stationary, send only the bounded XY correction.
                machine.GotoPoint(relativeJog, relativeMove: true);
                _shapeDetectorService.Reset(); // Require fresh stable detection for another jog.
            }
            catch (Exception ex)
            {
                Machine.AddStatusMessage(StatusMessageTypes.Warning,
                    "Bottom-camera nozzle jog stopped: " + ex.Message);
            }
            finally
            {
                _bottomNozzleJogRunning = false;
            }
        }

        private void CenterFoundItem()
        {
            if (CameraType == CameraTypes.PartInspection &&
                (Profile?.Key == VisionProfile.VisionProfile_Nozzle ||
                 Profile?.Key == VisionProfile.VisionProfile_NozzleCalibration))
            {
                _ = CenterBottomNozzleAsync();
                return;
            }

            if (Profile?.Key == VisionProfile.VisionProfile_FeederOrigin)
            {
                // Existing second Play button: only a stable white cut corner
                // from the selected Feeder Origin profile authorizes a jog.
                if (!Machine.Connected || Machine.Mode != OperatingMode.Manual ||
                    !Machine.WasMachineHomed)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "White corner jog requires a homed machine in Manual mode.");
                    return;
                }

                var corner = _shapeDetectorService.FoundCorners
                    .Where(item => item.PositionStable && item.Stabilized)
                    .OrderBy(item => Math.Abs(item.OffsetMM.X) + Math.Abs(item.OffsetMM.Y))
                    .FirstOrDefault();
                if (corner == null)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "White corner is not stable. Tune the Feeder Origin vision profile " +
                        "until the corner marker stays green before jogging.");
                    return;
                }

                // Feeder Origin always uses the active camera/profile
                // calibration for the white-corner jog.
                var correction = corner.OffsetMM;

                // The calculated row/column approach can legitimately be
                // several millimeters away. Keep a single operator-triggered
                // correction; use work-area and homing checks as before.
                const double maxCornerJogMm = 10.0;
                if (Math.Abs(correction.X) > maxCornerJogMm ||
                    Math.Abs(correction.Y) > maxCornerJogMm)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        $"White corner correction X={correction.X:F2}, Y={correction.Y:F2} mm " +
                        $"exceeds the {maxCornerJogMm:F0} mm per-axis jog limit.");
                    return;
                }

                var current = Machine.MachinePosition;
                var targetX = current.X + correction.X;
                var targetY = current.Y + correction.Y;
                if (targetX < 0 || targetY < 0 ||
                    targetX > Machine.Settings.WorkAreaSize.X ||
                    targetY > Machine.Settings.WorkAreaSize.Y)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "White corner jog would move outside the configured work area.");
                    return;
                }

                Machine.AddStatusMessage(StatusMessageTypes.Info,
                    $"White corner jog CAMERA SCALE {corner.PixelsPerMm:F1} px/mm: " +
                    $"X={correction.X:+0.00;-0.00;0.00}, " +
                    $"Y={correction.Y:+0.00;-0.00;0.00} mm; " +
                    $"from ({current.X:F2},{current.Y:F2}) " +
                    $"to ({targetX:F2},{targetY:F2}).");
                Machine.SendSafeMoveHeight();
                Machine.GotoPoint(correction, relativeMove: true);
                // Do not reuse the old location after initiating motion.
                _shapeDetectorService.Reset();
                return;
            }

            if (Profile?.Key == VisionProfile.VisionProfile_StagingPlateHole)
            {
                var stableHole = _shapeDetectorService.FoundCircles
                    .Where(circle => circle.Stabilized && circle.PositionStable)
                    .OrderBy(circle => Math.Pow(circle.OffsetPixels.X, 2) +
                                       Math.Pow(circle.OffsetPixels.Y, 2))
                    .FirstOrDefault();

                if (stableHole == null)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "Staging-plate hole is not stable yet. Wait for the detection crosshairs to settle before centering.");
                    return;
                }

                Machine.GotoPoint(stableHole.OffsetMM, relativeMove: true);
                return;
            }

            if (IsFeederTapeProfile(Profile?.Key))
            {
                var stableHole = _shapeDetectorService.FoundCircles
                    .Where(item => item.Stabilized && item.PositionStable && item.RadiusMM > 0)
                    .OrderBy(item => Math.Abs(item.OffsetMM.X) + Math.Abs(item.OffsetMM.Y))
                    .FirstOrDefault();
                if (stableHole == null)
                {
                    Machine.AddStatusMessage(StatusMessageTypes.Warning,
                        "No stable tape hole is available for the second Play jog.");
                    return;
                }

                var offset = stableHole.OffsetMM;
                var result = TryJogToObservedCircle(stableHole.Id, offset.X, offset.Y, Profile.Key);
                if (!result.Successful)
                    Machine.AddStatusMessage(StatusMessageTypes.Warning, result.ErrorMessage);
                return;
            }

            var firstCircle = _shapeDetectorService.FoundCircles.FirstOrDefault();
            if (firstCircle != null)
            {
                Machine.GotoPoint(firstCircle.OffsetMM, relativeMove: true);
            }
            else
            {
                var firstRect = _shapeDetectorService.FoundRectangles.FirstOrDefault();
                if (firstRect != null)
                {
                    Machine.GotoPoint(firstRect.OffsetMM, relativeMove: true);
                }
            }
        }

        public async void StartCapture()
        {
            CaptureImage = new BitmapImage(new Uri("pack://application:,,/Imgs/PleaseWait.jpg"));

            await Task.Delay(100);

            if (Camera == null)
            {
                Machine.AddStatusMessage(StatusMessageTypes.Warning, $"There are not cameras confirgured for {CameraType} for this machine..");
                MessageBox.Show($"Please add a camera to this machine and set it's type to {CameraType}.");
                return;
            }

            if (EntityHeader.IsNullOrEmpty(Camera.CameraDevice))
            {
                Machine.AddStatusMessage(StatusMessageTypes.Warning, $"Need to associate a physical camera with this camera definition.");
                MessageBox.Show("Please open the camera settings and associate a physical camera.");
                return;
            }

            // If we already have a capture instance, don't try to create another one. 
            if (_capture != null)
            {
                return;
            }

            try
            {
                LoadingMask = true;

                _capture = InitCapture(Camera.CameraDevice.Id);
                if (_capture == null)
                {
                    MessageBox.Show($"Could not load {Camera.CameraDevice.Text}");
                    Machine.AddStatusMessage(StatusMessageTypes.Warning, $"Could not load {Camera.CameraDevice.Text}");
                    return;
                }

                // A new capture device does not inherit the previous device's settings.
                // Force the first frame to apply the active profile's effective camera values.
                _lastBrightness = -9999;
                _lastFocus = -9999;
                _lastExposure = -9999;
                _lastTopContrast = -9999;

                if (Camera.CameraType.Value == CameraTypes.Position)
                {
                    // Preserve the existing request for this diagnostic-only cut.
                    _captureRequestedFrameSize = new System.Drawing.Size(1920, 1920);
                }
                else
                {
                    _captureRequestedFrameSize = new System.Drawing.Size(
                        Convert.ToInt32(Camera.ImageSize.X), Convert.ToInt32(Camera.ImageSize.Y));
                }
                _captureWidthSetSupported = _capture.Set(Emgu.CV.CvEnum.CapProp.FrameWidth, _captureRequestedFrameSize.Width);
                _captureHeightSetSupported = _capture.Set(Emgu.CV.CvEnum.CapProp.FrameHeight, _captureRequestedFrameSize.Height);
                _autoExposureSetSupported = _capture.Set(Emgu.CV.CvEnum.CapProp.AutoExposure, 0);
                _captureDiagnosticsDirty = true;
                CaptureDiagnostics = $"Opening {Camera.CameraDevice.Text}; requested {_captureRequestedFrameSize.Width}x{_captureRequestedFrameSize.Height}.";

                Run();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not start video, please restart your application: " + ex.Message);
            }
        }

        private VideoCapture InitCapture(string devicePath)
        {
            try
            {
                var cameras = DsDevice.GetDevicesOfCat(FilterCategory.VideoInputDevice);

                //    var camera = cameras.FirstOrDefault(cam => cam.N == devicePath);
                var camera = cameras.Select((cam, idx) => new { cam.DevicePath, index = idx }).FirstOrDefault(cam => cam.DevicePath == devicePath);
                if (camera != null)
                    return new VideoCapture(camera.index);
                else
                    return null;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open camera: " + ex.Message);
                return null;
            }
        }

        public async Task<InvokeResult> AutoTuneExposureAsync()
        {
            if (_autoTuneExposureCompletion != null || _nozzleTuneCompletion != null)
                return InvokeResult.FromError("Camera Auto-Tune or nozzle tuning is already running.");

            if (_capture == null || !_running)
            {
                StartCapture();

                for (var attempt = 0; attempt < 30 && (_capture == null || !_running); attempt++)
                    await Task.Delay(100);

                if (_capture == null || !_running)
                    return InvokeResult.FromError("Camera capture could not be started for Auto-Tune.");
            }

            var request = new TaskCompletionSource<InvokeResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _autoTuneExposureCompletion = request;
            var isPosition = CameraType == CameraTypes.Position;
            var board = isPosition && Profile?.Key == VisionProfile.VisionProfile_BoardFiducial ? Profile : null;
            var budget = board == null ? 45000 : 20000;
            bool submitted = false;
            try
            {
                // Acquire on the calling path while the live frame loop is
                // still running; the exposure sampler itself owns the camera.
                var ready = await EnsureCaptureReadyAsync();
                if (!ready.Successful) return InvokeResult.FromError(ready.ErrorMessage);
                await using var illumination = isPosition
                    ? await Machine.BeginTopCameraAcquisitionAsync(budget) : null;
                _exposureIllumination = illumination;
                _autoTuneBoardProfile = board;
                _autoTuneExposureRequested = true;
                submitted = true;
                if (isPosition && await Task.WhenAny(request.Task, Task.Delay(budget)) != request.Task)
                    return InvokeResult.FromError("Position-camera exposure sampling exceeded its bounded illumination window.");
                return await request.Task;
            }
            catch (Exception ex) { return InvokeResult.FromError("Camera exposure illumination/tuning failed: " + ex.Message); }
            finally
            {
                // Once submitted, the capture owner clears its request after
                // restoring exposure, even if the calling scope timed out.
                if (!submitted && ReferenceEquals(_autoTuneExposureCompletion, request))
                    _autoTuneExposureCompletion = null;
            }
        }

        public async Task<InvokeResult<DarkCircularOpeningLocator.TuneResult>> TuneNozzleOpeningAsync()
        {
            if (CameraType != CameraTypes.PartInspection || Camera == null ||
                (Profile?.Key != VisionProfile.VisionProfile_Nozzle &&
                 Profile?.Key != VisionProfile.VisionProfile_NozzleCalibration))
                return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                    "Select the bottom camera's Nozzle or Nozzle Calibration profile.");
            if (_nozzleTuneCompletion != null || _autoTuneExposureCompletion != null)
                return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                    "Another camera-tuning operation is running.");

            var readiness = await EnsureCaptureReadyAsync();
            if (!readiness.Successful)
                return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                    readiness.ErrorMessage);

            if (_nozzleTuneCompletion != null || _autoTuneExposureCompletion != null)
                return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                    "Another camera-tuning operation started.");

            var request = new TaskCompletionSource<InvokeResult<DarkCircularOpeningLocator.TuneResult>>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _nozzleTuneCompletion = request;
            _nozzleTuneRequested = true;
            var finished = await Task.WhenAny(request.Task, Task.Delay(30000));
            if (finished != request.Task)
            {
                _nozzleTuneRequested = false;
                if (ReferenceEquals(_nozzleTuneCompletion, request))
                    _nozzleTuneCompletion = null;
                return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                    "Nozzle tuning timed out; profile unchanged.");
            }
            return await request.Task;
        }

        private async Task<InvokeResult<DarkCircularOpeningLocator.TuneResult>> RunNozzleTuneAsync()
        {
            var camera = Camera;
            var profile = Profile;
            var selectedHead = Machine?.CurrentMachineToolHead;
            var selectedNozzleId = selectedHead?.CurrentNozzle == null ? null
                : Convert.ToString(selectedHead.CurrentNozzle.Id);
            var observations = new List<DarkCircularOpeningLocator.Observation>();
            var rejections = new List<string>();
            const int frameCount = 24;
            for (var index = 0; index < frameCount; index++)
            {
                if (!_running || _capture == null || !ReferenceEquals(Camera, camera) ||
                    !ReferenceEquals(Profile, profile))
                    return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                        "Camera or vision profile changed while tuning.");
                if (selectedHead != null &&
                    (!ReferenceEquals(Machine?.CurrentMachineToolHead, selectedHead) ||
                     !String.Equals(Convert.ToString(selectedHead.CurrentNozzle?.Id),
                         selectedNozzleId, StringComparison.Ordinal)))
                    return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                        "Selected nozzle changed during image tuning; discarded all samples.");

                using (var original = _capture.QueryFrame())
                {
                    if (original == null)
                    {
                        observations.Add(null);
                        rejections.Add("CAMERA FRAME UNAVAILABLE");
                    }
                    else
                    using (var image = original.ToImage<Bgr, byte>())
                    {
                        image.ROI = new System.Drawing.Rectangle(
                            (image.Width - image.Height) / 2, 0, image.Height, image.Height);
                        using (var cropped = image.Copy())
                        using (var grayscale = cropped.Convert<Gray, byte>())
                        {
                            var diagnostic = new DarkCircularOpeningLocator.RejectionDiagnostics();
                            var observation = DarkCircularOpeningLocator.Find(
                                grayscale.Data, grayscale.Width, grayscale.Height,
                                camera.EffectivePixelsPerMM, profile.TargetImageRadius,
                                expectedDiameterMm: 0, diagnostics: diagnostic);
                            observations.Add(observation);
                            if (observation == null)
                                rejections.Add(diagnostic.PrimaryReason);
                            if (index == 0)
                                CaptureImage = Emgu.CV.WPF.BitmapSourceConvert.ToBitmapSource(cropped.ToUMat());
                        }
                    }
                }
                await Task.Delay(50);
            }

            if (!DarkCircularOpeningLocator.TryValidate(observations,
                camera.EffectivePixelsPerMM, out var tuned, out var reason))
            {
                var prominentRejections = rejections
                    .GroupBy(item => item)
                    .OrderByDescending(group => group.Count())
                    .Take(2)
                    .Select(group => $"{group.Key} ({group.Count()} frames)");
                var diagnosticSummary = rejections.Count > 0
                    ? " Dominant raw-image rejections: " +
                      String.Join("; ", prominentRejections) + "."
                    : String.Empty;
                return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                    "Nozzle image tune did not lock: " + reason + diagnosticSummary);
            }
            if (selectedHead != null)
            {
                if (!ReferenceEquals(Machine?.CurrentMachineToolHead, selectedHead) ||
                    !String.Equals(Convert.ToString(selectedHead.CurrentNozzle?.Id),
                        selectedNozzleId, StringComparison.Ordinal))
                    return InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                        "Selected nozzle changed before tune completion; no diameter was associated.");
                if (!String.IsNullOrWhiteSpace(selectedNozzleId))
                    _shapeDetectorService.RegisterVerifiedNozzleOpening(
                        $"{selectedHead.HeadIndex}:{selectedNozzleId}",
                        tuned.DiameterMm, camera.EffectivePixelsPerMM);
            }
            return InvokeResult<DarkCircularOpeningLocator.TuneResult>.Create(tuned);
        }

        /// <summary>
        /// Explicit PCB-only exposure tune. The existing exposure capture owner
        /// samples the physical board ROI; only the selected board profile may
        /// be updated, never the calibrated camera-level exposure.
        /// This is photometric qualification, not circle/board acceptance.
        /// </summary>
        private async Task<InvokeResult> RunBoardAutoTuneExposureAsync(VisionProfile profile, TopCameraIllumination.Acquisition illumination)
        {
            var device = _capture;
            var camera = Camera;
            var machine = Machine;
            var scale = camera?.EffectivePixelsPerMM ?? 0;
            var search = profile.TargetImageRadius;
            var maximumRadius = profile.HoughCirclesMaxRadius;
            var original = profile.Exposure;
            var starting = camera?.EffectiveExposure ?? 0;
            var completion = _autoTuneExposureCompletion;
            bool committed = false;

            void Check()
            {
                illumination?.ThrowIfInvalid();
                if (!_running || device == null || !ReferenceEquals(device, _capture) ||
                    !ReferenceEquals(completion, _autoTuneExposureCompletion) ||
                    !ReferenceEquals(camera, Camera) || !ReferenceEquals(profile, Profile) ||
                    !ReferenceEquals(machine, Machine) || machine == null ||
                    !machine.Connected || !machine.WasMachineHomed || !machine.WasMachinOriginCalibrated ||
                    machine.Mode != OperatingMode.Manual || machine.Busy || machine.IsLocating ||
                    machine.CurrentMachineToolHead != null || machine.LeftVacuumPump || machine.RightVacuumPump ||
                    CameraType != CameraTypes.Position || profile.Key != VisionProfile.VisionProfile_BoardFiducial ||
                    !BoardRigidTransform.Finite(scale) || scale <= 0 ||
                    !BoardRigidTransform.Finite(starting) ||
                    !BoardRigidTransform.Finite(search) || search <= 0 ||
                    !BoardRigidTransform.Finite(maximumRadius) || maximumRadius <= 0 ||
                    camera.EffectivePixelsPerMM != scale || profile.TargetImageRadius != search ||
                    profile.HoughCirclesMaxRadius != maximumRadius || profile.Exposure != original)
                    throw new InvalidOperationException("Board exposure tuning requires unchanged, idle, homed camera navigation and valid board profile geometry.");
            }

            try
            {
                Check();
                ExposureTuneProgress = null;
                var candidates = new[] { 0, -1, 1, -2, 2, -3, 3, -4, 4 }
                    .Select(delta => Math.Max(AutoTuneExposureMinimum,
                        Math.Min(AutoTuneExposureMaximum, starting + delta))).Distinct();
                foreach (var exposure in candidates)
                {
                    Check();
                    device.Set(Emgu.CV.CvEnum.CapProp.Exposure, exposure);
                    _lastExposure = exposure;
                    for (int settle = 0; settle < AutoTuneSettleFrames; settle++)
                    {
                        Check();
                        using (var ignored = device.QueryFrame()) { }
                        await Task.Delay(50);
                    }

                    var thresholds = new List<double>();
                    var separation = new List<double>();
                    string rejection = "missing fresh frame";
                    for (int sample = 0; sample < 5; sample++)
                    {
                        Check();
                        using (var frame = device.QueryFrame())
                        {
                            if (frame != null)
                            using (var raw = frame.ToImage<Gray, byte>())
                            {
                                // Capture's normal square crop is centered in
                                // the sensor. A small centered ROI is equivalent
                                // in uncropped coordinates and includes the full
                                // configured fiducial size, not the machine disc.
                                if (!BoardFiducialImageGeometry.TrySamplingRadius(raw.Width, raw.Height,
                                    scale, search, maximumRadius, out var radius))
                                    throw new InvalidOperationException("Invalid board image geometry: check calibrated scale and profile radii.");
                                var roi = new System.Drawing.Rectangle(raw.Width / 2 - radius,
                                    raw.Height / 2 - radius, 2 * radius, 2 * radius);
                                using (var region = raw.GetSubRect(roi))
                                using (var smooth = new Image<Gray, byte>(roi.Size))
                                using (var binary = new Image<Gray, byte>(roi.Size))
                                {
                                    CvInvoke.GaussianBlur(region, smooth, new System.Drawing.Size(3, 3), 0);
                                    var threshold = CvInvoke.Threshold(smooth, binary, 0, 255,
                                        Emgu.CV.CvEnum.ThresholdType.Binary | Emgu.CV.CvEnum.ThresholdType.Otsu);
                                    if (KnownLocationAutoThresholdGate.Assess(smooth.Data, region.Data,
                                        (int)threshold, out var contrast, out rejection, 0.005))
                                    {
                                        thresholds.Add(threshold);
                                        separation.Add(contrast);
                                    }
                                }
                            }
                        }
                        await Task.Delay(50);
                    }
                    Check();
                    bool stable = thresholds.Count == 5 &&
                        thresholds.Max() - thresholds.Min() <= KnownLocationAutoThresholdGate.MaximumThresholdSpread;
                    machine.AddStatusMessage(StatusMessageTypes.Info,
                        $"Board exposure {exposure:F1}: {thresholds.Count}/5 valid fresh frames; " +
                        (stable ? $"stable threshold {thresholds.Average():F0}/255, contrast {separation.Average():F0}." :
                         thresholds.Count == 5 ? "threshold unstable." : rejection));
                    if (!stable) continue;
                    profile.Exposure = exposure;
                    _lastExposure = exposure;
                    committed = true;
                    machine.AddStatusMessage(StatusMessageTypes.Info,
                        $"Board profile exposure tuned to {exposure:F1}. Check unique circle detection before aligning.");
                    return InvokeResult.Success;
                }
                return InvokeResult.FromError("No stable unsaturated board ROI in the bounded exposure search; previous profile exposure retained. Adjust lighting or framing.");
            }
            catch (Exception ex)
            {
                return InvokeResult.FromError("Board exposure tuning stopped: " + ex.Message);
            }
            finally
            {
                if (!committed && ReferenceEquals(device, _capture) && device != null)
                {
                    // Do not write shared camera calibration, including on
                    // exceptions or when the operator switched profiles.
                    try
                    {
                        var active = Camera?.EffectiveExposure ?? starting;
                        device.Set(Emgu.CV.CvEnum.CapProp.Exposure, active);
                        _lastExposure = active;
                    }
                    catch (Exception ex)
                    {
                        _lastExposure = -9999;
                        machine?.DebugWriteLine("Board exposure restore failed: " + ex.Message);
                    }
                }
            }
        }

        // The empty nozzle disk is a dark reference, not a black/white target.
        // Reuse capture-owned sampling and do not change other profile settings.
        private async Task<InvokeResult> RunDiskAutoTuneExposureAsync()
        {
            var camera = Camera;
            var profile = Profile;
            var machine = Machine;
            var device = _capture;
            var head = machine?.CurrentMachineToolHead;
            var previous = camera.Exposure;
            var initial = camera.EffectiveExposure;
            var success = false;
            ExposureTuneProgress = null;
            string InvalidReason()
            {
                if (!_running || !ReferenceEquals(device, _capture)) return "capture stopped or device changed";
                if (!ReferenceEquals(camera, Camera) || !ReferenceEquals(profile, Profile)) return "camera or profile changed";
                if (!ReferenceEquals(machine, Machine) || machine?.Connected != true || !machine.WasMachineHomed)
                    return "machine changed, disconnected or no longer homed";
                if (machine.Mode != OperatingMode.Manual || machine.IsLocating)
                    return $"mode={machine.Mode}, locating={machine.IsLocating}";
                if (machine.Busy || machine.ToSendQueueCount != 0 || machine.UnacknowledgedBytesSent != 0)
                    return $"controller busy={machine.Busy}, queued={machine.ToSendQueueCount}, unacknowledged={machine.UnacknowledgedBytesSent}, polling={machine.LocationUpdateEnabled}";
                if (head == null || !ReferenceEquals(head, machine.CurrentMachineToolHead)) return "selected nozzle head changed";
                if (machine.LeftVacuumPump || machine.RightVacuumPump) return "vacuum pump enabled";
                if (profile?.Key != VisionProfile.VisionProfile_PartInspection || camera.ProfileSource != VisionProfileSource.Camera)
                    return "standard camera-owned Part Inspection profile required";
                return null;
            }
            void CheckContext()
            {
                var reason = InvalidReason();
                if (reason != null) throw new InvalidOperationException("Bottom-camera tuning context changed: " + reason + ".");
            }
            try
            {
                CheckContext();
                var candidate = Math.Round(initial >= -10 && initial <= -1 ? initial : -8.8, 1);
                var step = 0.5;
                var direction = 0;
                for (int i = 0; i < 16; i++)
                {
                    CheckContext();
                    var sample = await MeasureReferenceTargetAsync(candidate, true, CheckContext);
                    CheckContext();
                    var usable = CameraExposureQuality.IsDiskUsable(sample.Dark, sample.White, sample.DarkRange, sample.WhiteRange);
                    ExposureTuneProgress = new CameraExposureTuneProgress
                    {
                        ObservedAtUtc = DateTimeOffset.UtcNow, Iteration = i + 1,
                        SampleFrames = AutoTuneSampleFrames, CandidateExposure = candidate,
                        DarkLevel = sample.Dark, WhiteLevel = sample.White,
                        DarkRange = sample.DarkRange, WhiteRange = sample.WhiteRange,
                        Preferred = usable, Usable = usable,
                        Decision = usable ? "Stable disk background" : "Searching for stable disk brightness"
                    };
                    if (usable)
                    {
                        camera.Exposure = candidate;
                        success = true;
                        return InvokeResult.Success;
                    }
                    var nextDirection = sample.Dark > CameraExposureQuality.DiskMaximum || sample.White > 130 ? -1 :
                        sample.Dark < CameraExposureQuality.DiskMinimum ? 1 : 0;
                    if (nextDirection == 0) break; // spatial/temporal quality failed, not just exposure
                    if (direction != 0 && direction != nextDirection) step = Math.Max(0.1, step / 2);
                    direction = nextDirection;
                    var next = Math.Round(Math.Max(-10, Math.Min(10, candidate + direction * step)), 1);
                    if (next == candidate) break;
                    candidate = next;
                }
                return InvokeResult.FromError("No stable disk brightness found. Check framing, illumination and disk surface.");
            }
            catch (InvalidOperationException ex)
            {
                return InvokeResult.FromError(ex.Message);
            }
            finally
            {
                if (!success && ReferenceEquals(camera, Camera) && ReferenceEquals(device, _capture))
                {
                    camera.Exposure = previous;
                    device.Set(Emgu.CV.CvEnum.CapProp.Exposure, initial);
                    _lastExposure = initial;
                }
            }
        }

        private async Task<InvokeResult> RunAutoTuneExposureAsync(TopCameraIllumination.Acquisition illumination)
        {
            var originalExposure = Camera.Exposure;
            var candidate = Math.Max(AutoTuneExposureMinimum,
                Math.Min(AutoTuneExposureMaximum, Camera.EffectiveExposure));
            var step = AutoTuneInitialStep;
            var previousDirection = 0;
            (double Dark, double White, double DarkRange, double WhiteRange)? lastSample = null;
            ExposureTuneProgress = null;

            Machine.AddStatusMessage(StatusMessageTypes.Info,
                $"Camera Auto-Tune started at exposure {candidate:F1}.");

            for (var iteration = 0; iteration < AutoTuneMaximumIterations; iteration++)
            {
                illumination?.ThrowIfInvalid();
                var sample = await MeasureReferenceTargetAsync(candidate);
                illumination?.ThrowIfInvalid();
                lastSample = sample;
                Machine.DebugWriteLine(
                    $"[AutoTuneExposure] exposure={candidate:F1}, dark={sample.Dark:F1}, white={sample.White:F1}, darkRange={sample.DarkRange:F1}, whiteRange={sample.WhiteRange:F1}");

                var darkLow = AutoTuneDarkTarget - AutoTuneDarkTolerance;
                var darkHigh = AutoTuneDarkTarget + AutoTuneDarkTolerance;
                var darkInRange = sample.Dark >= darkLow && sample.Dark <= darkHigh;
                var whiteInRange =
                    sample.White >= AutoTuneWhiteMinimum &&
                    sample.White <= AutoTuneWhiteCeiling;
                var stable = sample.DarkRange <= 6.0 && sample.WhiteRange <= 10.0;

                // The narrow dark/white bands are a preferred reference, not
                // the only usable exposure. A camera may have excellent,
                // stable black/white contrast without hitting both exact
                // brightness targets, especially with different lighting.
                var preferred = darkInRange && whiteInRange && stable;
                var usable = CameraExposureQuality.IsUsable(
                    sample.Dark, sample.White, sample.DarkRange, sample.WhiteRange);
                ExposureTuneProgress = new CameraExposureTuneProgress
                {
                    ObservedAtUtc = DateTimeOffset.UtcNow,
                    Iteration = iteration + 1,
                    SampleFrames = AutoTuneSampleFrames,
                    CandidateExposure = candidate,
                    DarkLevel = sample.Dark,
                    WhiteLevel = sample.White,
                    DarkRange = sample.DarkRange,
                    WhiteRange = sample.WhiteRange,
                    Preferred = preferred,
                    Usable = usable,
                    Decision = preferred ? "Preferred contrast" : usable ? "Usable contrast" :
                        !stable ? "Unstable samples" : "Searching for valid exposure"
                };
                if (preferred || usable)
                {
                    illumination?.ThrowIfInvalid();
                    Camera.Exposure = candidate;
                    _lastExposure = candidate;
                    Machine.AddStatusMessage(StatusMessageTypes.Info,
                        $"Camera Auto-Tune completed ({(preferred ? "preferred" : "usable contrast")}). " +
                        $"Exposure={candidate:F1}, dark={sample.Dark:F1}, white={sample.White:F1}, " +
                        $"contrast={sample.White - sample.Dark:F1}.");
                    return InvokeResult.Success;
                }

                if (darkInRange && whiteInRange && !stable)
                    continue;

                // Conflicting preferred targets do not prove the scene is
                // unusable. Continue the bounded exposure search rather than
                // aborting immediately; the broader contrast policy above
                // may still find a safe, stable exposure.

                var direction =
                    sample.White > AutoTuneWhiteCeiling || sample.Dark > darkHigh
                        ? -1
                        : 1;

                if (previousDirection != 0 && direction != previousDirection)
                    step = Math.Max(AutoTuneMinimumStep, step / 2.0);

                previousDirection = direction;
                var next = Math.Round(
                    Math.Max(AutoTuneExposureMinimum,
                        Math.Min(AutoTuneExposureMaximum, candidate + (direction * step))),
                    1);

                if (next == candidate)
                    break;

                candidate = next;
            }

            RestoreExposure(originalExposure);
            if (lastSample.HasValue)
            {
                var sample = lastSample.Value;
                return InvokeResult.FromError(
                    $"Camera Auto-Tune did not find stable high-contrast exposure after {AutoTuneMaximumIterations} sampling attempts. " +
                    $"Last exposure={candidate:F1}, dark={sample.Dark:F1}, white={sample.White:F1}, " +
                    $"contrast={sample.White - sample.Dark:F1}, darkRange={sample.DarkRange:F1}, " +
                    $"whiteRange={sample.WhiteRange:F1}. Check fiducial framing, lighting and camera manual-exposure support.");
            }

            return InvokeResult.FromError(
                $"Camera Auto-Tune did not capture a usable Machine Fiducial sample.");
        }

        private void RestoreExposure(double exposure)
        {
            Camera.Exposure = exposure;
            _capture.Set(Emgu.CV.CvEnum.CapProp.Exposure, exposure);
            _lastExposure = exposure;
        }

        private async Task<(double Dark, double White, double DarkRange, double WhiteRange)> MeasureReferenceTargetAsync(double exposure, bool disk = false, Action checkContext = null)
        {
            _capture.Set(Emgu.CV.CvEnum.CapProp.Exposure, exposure);
            _lastExposure = exposure;

            for (var idx = 0; idx < AutoTuneSettleFrames; idx++)
            {
                checkContext?.Invoke();
                using (var settleFrame = _capture.QueryFrame())
                {
                }

                await Task.Delay(50);
            }

            var darkSamples = new List<double>();
            var whiteSamples = new List<double>();

            for (var idx = 0; idx < AutoTuneSampleFrames; idx++)
            {
                checkContext?.Invoke();
                using (var originalFrame = _capture.QueryFrame())
                {
                    if (originalFrame == null)
                        continue;

                    using (var img = originalFrame.ToImage<Bgr, byte>())
                    {
                        img.ROI = new System.Drawing.Rectangle()
                        {
                            X = (img.Size.Width - img.Size.Height) / 2,
                            Width = img.Size.Height,
                            Y = 0,
                            Height = img.Size.Height
                        };

                        using (var cropped = img.Copy())
                        using (var gray = cropped.Convert<Gray, byte>())
                        {
                            // Auto-Tune owns frame capture while the normal preview loop is paused.
                            // Show a sampled frame so the camera view does not appear frozen.
                            if (idx == 0)
                                CaptureImage = Emgu.CV.WPF.BitmapSourceConvert.ToBitmapSource(cropped.ToUMat());

                            var levels = MeasureReferenceLevels(gray, disk);
                            darkSamples.Add(levels.Dark);
                            whiteSamples.Add(levels.White);
                        }
                    }
                }

                await Task.Delay(50);
            }

            if (darkSamples.Count < AutoTuneSampleFrames / 2)
                throw new InvalidOperationException("Camera Auto-Tune could not capture enough reference frames.");

            return (
                Median(darkSamples),
                Median(whiteSamples),
                darkSamples.Max() - darkSamples.Min(),
                whiteSamples.Max() - whiteSamples.Min());
        }

        private static (double Dark, double White) MeasureReferenceLevels(Image<Gray, byte> image, bool disk = false)
        {
            // The Machine Fiducial is a centered circular target with a dark field,
            // bright ring/cross, and metal center. Restrict sampling to an annulus inside
            // the fiducial so the black machine background cannot dominate the dark sample.
            const int stride = 8;
            var samples = new List<byte>();

            var centerX = image.Width / 2.0;
            var centerY = image.Height / 2.0;
            var radiusScale = Math.Min(image.Width, image.Height);
            var innerRadius = radiusScale * (disk ? CameraExposureQuality.DiskInnerFraction : 0.15);
            var outerRadius = radiusScale * (disk ? CameraExposureQuality.DiskOuterFraction : 0.35);
            var innerRadiusSquared = innerRadius * innerRadius;
            var outerRadiusSquared = outerRadius * outerRadius;

            for (var y = 0; y < image.Height; y += stride)
            {
                var deltaY = y - centerY;
                for (var x = 0; x < image.Width; x += stride)
                {
                    var deltaX = x - centerX;
                    var radiusSquared = (deltaX * deltaX) + (deltaY * deltaY);
                    if (radiusSquared < innerRadiusSquared ||
                        radiusSquared > outerRadiusSquared)
                        continue;

                    samples.Add(image.Data[y, x, 0]);
                }
            }

            if (samples.Count == 0)
                throw new InvalidOperationException("Camera Auto-Tune reference sampling region was empty.");

            samples.Sort();
            return (
                Percentile(samples, disk ? 0.50 : 0.20),
                Percentile(samples, 0.95));
        }

        private static double Percentile(IReadOnlyList<byte> sortedValues, double percentile)
        {
            var index = (int)Math.Round((sortedValues.Count - 1) * percentile);
            return sortedValues[Math.Max(0, Math.Min(sortedValues.Count - 1, index))];
        }

        private static double Median(List<double> values)
        {
            values.Sort();
            var middle = values.Count / 2;
            if (values.Count % 2 == 0)
                return (values[middle - 1] + values[middle]) / 2.0;

            return values[middle];
        }

        public void StopCapture()
        {
            try
            {
                _running = false;
                BeginPocketCalibrationObservation();
                _lastFrameUtc = default(DateTimeOffset);
                CaptureFrameSize = System.Drawing.Size.Empty;
                CaptureSourceFrameSize = System.Drawing.Size.Empty;
                CaptureDiagnostics = "Camera stopped.";

                _autoTuneExposureRequested = false;
                _autoTuneBoardProfile = null;
                _autoTuneExposureCompletion?.TrySetResult(
                    InvokeResult.FromError("Camera capture stopped before Auto-Tune completed."));
                _autoTuneExposureCompletion = null;
                _nozzleTuneRequested = false;
                _nozzleTuneCompletion?.TrySetResult(
                    InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                        "Camera capture stopped before nozzle tuning completed."));
                _nozzleTuneCompletion = null;

                lock (_captureLocker)
                {
                    _pendingBarcodeFrame?.TrySetResult(null);
                    _pendingBarcodeFrame = null;
                    _pendingRectangleTuningFrame?.TrySetResult(null);
                    _pendingRectangleTuningFrame = null;
                    if (_capture != null)
                    {
                        _capture.Stop();
                        _capture.Dispose();
                        _capture = null;
                    }
                }

                CaptureImage = new BitmapImage(new Uri("pack://application:,,/Imgs/TestPattern.jpg"));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error Shutting Down Video, please restart the application." + ex.Message);
            }
            finally
            {
            }
        }

        public async void Run()
        {
            _running = true;
            while (_running)
            {
                if (_capture != null)
                {
                    if (_autoTuneExposureRequested)
                    {
                        var completion = _autoTuneExposureCompletion;
                        var boardProfile = _autoTuneBoardProfile;
                        _autoTuneBoardProfile = null;
                        _autoTuneExposureRequested = false;
                        if (boardProfile != null)
                        {
                            try { completion?.TrySetResult(await RunBoardAutoTuneExposureAsync(boardProfile, _exposureIllumination)); }
                            catch (Exception ex) { completion?.TrySetResult(InvokeResult.FromError("Board exposure tuning stopped: " + ex.Message)); }
                            finally
                            {
                                _shapeDetectorService.Reset();
                                if (ReferenceEquals(_autoTuneExposureCompletion, completion)) _autoTuneExposureCompletion = null;
                            }
                            continue;
                        }

                        // A failed sample can throw after changing the USB camera's
                        // physical exposure. Restore the saved baseline on every
                        // exceptional path, not just on normal non-convergence.
                        var originalExposure = Camera?.Exposure ?? 0;
                        try
                        {
                            completion?.TrySetResult(CameraType == CameraTypes.PartInspection
                                ? await RunDiskAutoTuneExposureAsync()
                                : await RunAutoTuneExposureAsync(_exposureIllumination));
                        }
                        catch (Exception ex)
                        {
                            try
                            {
                                if (_capture != null && Camera != null)
                                    RestoreExposure(originalExposure);
                            }
                            catch (Exception restoreEx)
                            {
                                Machine.DebugWriteLine(
                                    $"[AutoTuneExposure] Could not restore exposure: {restoreEx.Message}");
                            }
                            completion?.TrySetResult(
                                InvokeResult.FromError($"Camera Auto-Tune failed: {ex.Message}. Previous exposure was preserved in machine settings."));
                        }
                        finally
                        {
                            // Exposure sampling bypasses the normal shape detector. Discard
                            // pre-tune circle history so origin centering uses fresh frames.
                            _shapeDetectorService.Reset();
                            _autoTuneExposureCompletion = null;
                        }

                        continue;
                    }

                    if (_nozzleTuneRequested)
                    {
                        var completion = _nozzleTuneCompletion;
                        _nozzleTuneRequested = false;
                        try
                        {
                            completion?.TrySetResult(await RunNozzleTuneAsync());
                        }
                        catch (Exception ex)
                        {
                            completion?.TrySetResult(
                                InvokeResult<DarkCircularOpeningLocator.TuneResult>.FromError(
                                    "Nozzle image tuning failed: " + ex.Message));
                        }
                        finally
                        {
                            _shapeDetectorService.Reset();
                            if (ReferenceEquals(_nozzleTuneCompletion, completion))
                                _nozzleTuneCompletion = null;
                        }
                        continue;
                    }

                    var brightness = Camera.EffectiveBrightness;
                    if (_lastBrightness != brightness)
                    {
                        _brightnessSetSupported = _capture.Set(Emgu.CV.CvEnum.CapProp.Brightness, brightness);
                        _lastBrightness = brightness;
                        _captureDiagnosticsDirty = true;
                    }

                    var focus = Camera.EffectiveFocus;
                    if (_lastFocus != focus)
                    {
                        _focusSetSupported = _capture.Set(Emgu.CV.CvEnum.CapProp.Focus, focus);
                        _lastFocus = focus;
                        _captureDiagnosticsDirty = true;
                    }

                    var contrast = Camera.EffectiveContrast;
                    if (_lastTopContrast != contrast)
                    {
                        _contrastSetSupported = _capture.Set(Emgu.CV.CvEnum.CapProp.Contrast, contrast);
                        _lastTopContrast = contrast;
                        _captureDiagnosticsDirty = true;
                    }

                    var exposure = Camera.EffectiveExposure;
                    if (_lastExposure != exposure)
                    {
                        _exposureSetSupported = _capture.Set(Emgu.CV.CvEnum.CapProp.Exposure, exposure);
                        _lastExposure = exposure;
                        _captureDiagnosticsDirty = true;
                    }

                    using (var originalFrame = _capture.QueryFrame())
                    {
                        if (originalFrame != null)
                        {
                            using (var img = originalFrame.ToImage<Bgr, byte>())
                            {
                                img.ROI = new System.Drawing.Rectangle() { X = (img.Size.Width - img.Size.Height) / 2, Width = img.Size.Height, Y = 0, Height = img.Size.Height };
                                using (var cropped = img.Copy())
                                {
                                    //using (var resized = cropped.Resize(Profile.ZoomLevel, Emgu.CV.CvEnum.Inter.LinearExact))
                                    using (var resized = cropped.Resize(1, Emgu.CV.CvEnum.Inter.LinearExact))
                                    {
                                        var sourceSizeChanged = CaptureSourceFrameSize != originalFrame.Size;
                                        CaptureSourceFrameSize = originalFrame.Size;
                                        CaptureFrameSize = resized.Size;
                                        if (_captureDiagnosticsDirty || sourceSizeChanged)
                                            UpdateCaptureDiagnostics();
                                        _lastFrameUtc = DateTimeOffset.UtcNow;
                                        TaskCompletionSource<byte[]> tuning;
                                        lock (_captureLocker)
                                        {
                                            tuning = _pendingRectangleTuningFrame;
                                            _pendingRectangleTuningFrame = null;
                                        }
                                        if (tuning != null)
                                        {
                                            try
                                            {
                                                if (Machine?.Busy != false) tuning.TrySetResult(null);
                                                else
                                                {
                                                    using (var buffer = new Emgu.CV.Util.VectorOfByte())
                                                    {
                                                        CvInvoke.Imencode(".png", resized, buffer);
                                                        tuning.TrySetResult(buffer.ToArray());
                                                    }
                                                }
                                            }
                                            catch (Exception ex) { tuning.TrySetException(ex); }
                                        }
                                        if (Profile.PerformShapeDetection || Profile.Key == VisionProfile.VisionProfile_FeederBarcode ||
                                            Profile.Key == VisionProfile.VisionProfile_FeederLandmark)
                                        {
                                            var componentExpectation = System.Threading.Volatile.Read(ref _componentRectangleExpectation);
                                            var pocketEpoch = System.Threading.Interlocked.Read(ref _pocketObservationEpoch);
                                            var capturedAt = _lastFrameUtc;
                                            var capturedProfile = Profile;
                                            var capturedCamera = Camera;
                                            var capturedScale = capturedCamera.EffectivePixelsPerMM;
                                            var idleAtCapture = Machine?.Busy == false;
                                            if (componentExpectation?.IsPocket == true && pocketEpoch != _appliedPocketObservationEpoch)
                                            {
                                                _shapeDetectorService.Reset();
                                                _appliedPocketObservationEpoch = pocketEpoch;
                                            }
                                            // Preserve raw pixels before the geometry pipeline can draw on them.
                                            using var whiteAppearanceSource=componentExpectation?.IsPocket==true &&
                                                idleAtCapture && capturedProfile.Key==VisionProfile.VisionProfile_PartInWhiteTape
                                                ? resized.Clone() : null;
                                            using (var results = _shapeDetectorService.PerformShapeDetection(new MVImage<Image<Bgr, byte>>(resized), Camera, resized.Size, FeederBarcodeVertical, componentExpectation))
                                            {
                                                if (Profile.Key == VisionProfile.VisionProfile_FeederBarcode && results != null)
                                                {
                                                    var signal = _shapeDetectorService.LatestFeederBarcodeSignal;
                                                    if (signal != null)
                                                    {
                                                        TaskCompletionSource<byte[]> pending;
                                                        lock (_captureLocker)
                                                        {
                                                            pending = _pendingBarcodeFrame;
                                                            _pendingBarcodeFrame = null;
                                                        }
                                                        pending?.TrySetResult((byte[])signal.Clone());
                                                    }
                                                }

                                                // Publish only geometry from the shared pocket detector, never
                                                // into the legacy presence channel used by strip feeders.
                                                if (componentExpectation?.IsPocket == true)
                                                {
                                                    PocketCalibrationObservation pocket = null;
                                                    if (results != null && CameraType == CameraTypes.Position && idleAtCapture &&
                                                        Machine?.Busy == false && ReferenceEquals(capturedCamera,Camera) &&
                                                        ReferenceEquals(capturedProfile,Profile) &&
                                                        ReferenceEquals(componentExpectation,System.Threading.Volatile.Read(ref _componentRectangleExpectation)) &&
                                                        pocketEpoch == System.Threading.Interlocked.Read(ref _pocketObservationEpoch) &&
                                                        capturedProfile.FindRectangles && capturedProfile.PerformShapeDetection &&
                                                        (capturedProfile.Key == VisionProfile.VisionProfile_PartInWhiteTape ||
                                                         capturedProfile.Key == VisionProfile.VisionProfile_PartInBlackTape ||
                                                         capturedProfile.Key == VisionProfile.VisionProfile_PartInClearTape))
                                                    {
                                                        var candidates = _shapeDetectorService.FoundRectangles.ToList();
                                                        if (candidates.Count == 1 && candidates[0].Stabilized)
                                                        {
                                                            var rect = candidates[0];
                                                            var offset = rect.OffsetPixels;
                                                            pocket = new PocketCalibrationObservation(pocketEpoch,capturedAt,capturedCamera.Id.ToString(),
                                                                capturedProfile.Key,capturedScale,offset.X,offset.Y,rect.FoundCount,componentExpectation,
                                                                SamplePocketAppearance(whiteAppearanceSource??resized,rect.RotatedRect,capturedCamera,whiteAppearanceSource!=null));
                                                        }
                                                    }
                                                    System.Threading.Volatile.Write(ref _latestPocketCalibration,pocket);
                                                }

                                                // Publish immutable per-frame rectangle statistics
                                                // only after real camera capture and successful
                                                // shape detection. This is the sole basis for
                                                // an automated EMPTY observation; no rectangles
                                                // in a stale frame cannot establish absence.
                                                if (results != null && componentExpectation == null && CameraType == CameraTypes.Position &&
                                                    Profile.FindRectangles)
                                                {
                                                    var frameId = System.Threading.Interlocked.Increment(
                                                        ref _processedRectangleFrameId);
                                                    var rectangles = _shapeDetectorService.FoundRectangles.ToList();
                                                    if (rectangles.Count > 0)
                                                        _lastRectangleDetectedFrameId = frameId;

                                                    var centered = rectangles.Where(r =>
                                                        r.CameraType == CameraTypes.Position &&
                                                        r.Stabilized && r.Centered)
                                                        .OrderByDescending(r => r.FoundCount)
                                                        .ToList();
                                                    var best = centered.FirstOrDefault();
                                                    var offset = best?.OffsetMM;
                                                    var shape = best?.SizeMM;
                                                    var observation = new PocketRectangleFrameObservation
                                                    {
                                                        FrameId = frameId,
                                                        LastRectangleFrameId = _lastRectangleDetectedFrameId,
                                                        CapturedAtUtc = DateTimeOffset.UtcNow,
                                                        CameraId = Camera.Id.ToString(),
                                                        VisionProfileKey = Profile.Key,
                                                        Width = resized.Width,
                                                        Height = resized.Height,
                                                        RectangleCount = rectangles.Count,
                                                        StableCenteredCount = centered.Count,
                                                        StableCenteredFoundCount = best?.FoundCount ?? 0,
                                                        CenteredWidthMm = Math.Abs(shape?.X ?? 0),
                                                        CenteredHeightMm = Math.Abs(shape?.Y ?? 0),
                                                        CenteredOffsetXmm = offset?.X ?? 0,
                                                        CenteredOffsetYmm = offset?.Y ?? 0
                                                    };
                                                    System.Threading.Volatile.Write(
                                                        ref _latestRectangleFrame, observation);
                                                }

                                                if (results == null)
                                                    CaptureImage = new BitmapImage(new Uri("pack://application:,,/Imgs/ComputerBugFunny.jpg"));
                                                else
                                                    CaptureImage = Emgu.CV.WPF.BitmapSourceConvert.ToBitmapSource(results.ToUMat());
                                            }
                                        }
                                        else
                                        {
                                            CaptureImage = Emgu.CV.WPF.BitmapSourceConvert.ToBitmapSource(resized.ToUMat());
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                else
                    CaptureImage = new BitmapImage(new Uri("/Imgs/TestPattern.jpg", UriKind.Relative));

                await Task.Delay(50 );
            }
        }

        private double ReadCaptureProperty(Emgu.CV.CvEnum.CapProp property)
        {
            try { return _capture?.Get(property) ?? double.NaN; }
            catch { return double.NaN; }
        }

        private static string FormatCaptureValue(double value)
            => double.IsNaN(value) || double.IsInfinity(value) ? "unavailable" : value.ToString("0.##");

        private static string FormatFourCc(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0) return "unreported";
            var code = unchecked((uint)Math.Round(value));
            var chars = new[]
            {
                (char)(code & 0xff),
                (char)((code >> 8) & 0xff),
                (char)((code >> 16) & 0xff),
                (char)((code >> 24) & 0xff)
            };
            var text = new string(chars).Trim('\0', ' ');
            return string.IsNullOrWhiteSpace(text) ? "unreported" : text;
        }

        private void UpdateCaptureDiagnostics()
        {
            if (_capture == null) return;
            string backend;
            try { backend = _capture.BackendName; }
            catch { backend = "unavailable"; }
            var driverWidth = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.FrameWidth);
            var driverHeight = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.FrameHeight);
            var fps = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.Fps);
            var fourCc = FormatFourCc(ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.FourCC));
            var autoExposure = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.AutoExposure);
            var brightness = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.Brightness);
            var contrast = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.Contrast);
            var exposure = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.Exposure);
            var focus = ReadCaptureProperty(Emgu.CV.CvEnum.CapProp.Focus);

            CaptureDiagnostics =
                $"Backend: {backend ?? "unknown"} | Device: {Camera?.CameraDevice?.Text ?? "unknown"}\n" +
                $"Requested: {_captureRequestedFrameSize.Width}x{_captureRequestedFrameSize.Height} " +
                $"(Set W/H: {_captureWidthSetSupported}/{_captureHeightSetSupported}) | " +
                $"Driver readback: {FormatCaptureValue(driverWidth)}x{FormatCaptureValue(driverHeight)} | " +
                $"First frame: {CaptureSourceFrameSize.Width}x{CaptureSourceFrameSize.Height} | " +
                $"App crop/output: {CaptureFrameSize.Width}x{CaptureFrameSize.Height}\n" +
                $"Stream: {fourCc} | {FormatCaptureValue(fps)} fps | " +
                $"AutoExposure Set/readback: {_autoExposureSetSupported}/{FormatCaptureValue(autoExposure)}\n" +
                $"Brightness requested/readback: {FormatCaptureValue(Camera?.EffectiveBrightness ?? double.NaN)}/{_brightnessSetSupported}/{FormatCaptureValue(brightness)} | " +
                $"Contrast requested/readback: {FormatCaptureValue(Camera?.EffectiveContrast ?? double.NaN)}/{_contrastSetSupported}/{FormatCaptureValue(contrast)}\n" +
                $"Exposure requested/readback: {FormatCaptureValue(Camera?.EffectiveExposure ?? double.NaN)}/{_exposureSetSupported}/{FormatCaptureValue(exposure)} | " +
                $"Focus requested/readback: {FormatCaptureValue(Camera?.EffectiveFocus ?? double.NaN)}/{_focusSetSupported}/{FormatCaptureValue(focus)}";
            _captureDiagnosticsDirty = false;
        }

        private BitmapSource _captureImage = new BitmapImage(new Uri("/Imgs/TestPattern.jpg", UriKind.Relative));

        public BitmapSource CaptureImage
        {
            get { return _captureImage; }
            set { Set(ref _captureImage, value); }
        }

        public RelayCommand StartCaptureCommand { get; }
        public RelayCommand StopCaptureCommand { get; }

        public RelayCommand CenterFoundItemCommand { get; }

        private bool _loadingMasking;
        public bool LoadingMask
        {
            get => _loadingMasking;
            set => Set(ref _loadingMasking, value);
        }

        public CameraTypes CameraType
        {
            get => _cameraType;
            set
            {
                Set(ref _cameraType, value);

                if (Machine != null)
                    BindCamera(Machine);
            }
        }

        MachineCamera _camera;
        public MachineCamera Camera
        {
            get => _camera;
            set
            {
                Set(ref _camera, value);

                if(value != null && value.CameraType.Value == CameraTypes.Position)
                    Machine.PositionImageCaptureService = this;
                else if (value != null && value.CameraType.Value == CameraTypes.PartInspection)
                    Machine.PartInspectionCaptureService = this;
            }
        }

        public IShapeDetectorService<Image<Bgr, byte>> ShapeDetector => _shapeDetectorService;
        public string LatestCalibrationDiscDiagnostic =>
            _shapeDetectorService.LatestCalibrationDiscDiagnostic;

        public VisionProfile Profile
        {
            get => Camera?.CurrentVisionProfile;
        }
    }
}
