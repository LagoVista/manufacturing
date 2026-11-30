// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: eee6e4a1304b0e007807b683c84fbf9a65f7706486088e550aaf9d3248ea6a00
// IndexVersion: 2
// --- END CODE INDEX META ---
using Emgu.CV.DepthAI;
using LagoVista.Client.Core;
using LagoVista.Core.Commanding;
using LagoVista.Core.Models;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using LagoVista.PickAndPlace.Models;
using LagoVista.UserAdmin.Models.Calendar;
using Newtonsoft.Json;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.ViewModels.Vision
{
    public class VisionProfileViewModel : MachineViewModelBase, IVisionProfileViewModel
    {
        IRestClient _restClient;

        public VisionProfileViewModel(IMachineRepo machineRepo, IRestClient restClient) : base(machineRepo)
        {
            VisionProfiles = new ObservableCollection<EntityHeader>(VisionProfile.DefaultVisionProfiles);
            SetPixelsPerMMCommand = new RelayCommand(SetPixelsPerMM,
                () => Profile != null && CameraPixelScaleCalibration.TryCalculateText(MeasuredMM, out _));
            ClearProfilePixelsPerMMCommand = new RelayCommand(ClearProfilePixelsPerMM,
                () => Profile?.PixelsPerMM.HasValue == true);
            ClearExposureOverrideCommand = new RelayCommand(() => { if (Profile != null) Profile.Exposure = null; },
                () => Profile?.Exposure.HasValue == true);
            EnableExposureOverrideCommand = new RelayCommand(() => { if (Profile != null && Camera != null) Profile.Exposure = Camera.Exposure; },
                () => Profile != null && Camera != null && !Profile.Exposure.HasValue);
            UseExposureAsCameraDefaultCommand = new RelayCommand(UseExposureAsCameraDefault,
                () => Camera?.ProfileSource == VisionProfileSource.Camera &&
                    Camera.CameraType?.Value == CameraTypes.PartInspection &&
                    Profile?.Key == VisionProfile.VisionProfile_PartInspection && Profile.Exposure.HasValue);
            SaveCommand = new RelayCommand(async () => await SaveAsync());
            AutoTuneNozzleCommand = new RelayCommand(async () => await AutoTuneNozzleAsync());
            PreviewTopLightCommand = CreateCommand(async () => await PreviewTopLightAsync(),
                () => Machine?.Connected == true && Camera?.CameraType?.Value == CameraTypes.Position);
            TurnOffTopLightCommand = CreateCommand(TurnOffTopLight,
                () => Machine?.Connected == true && Camera?.CameraType?.Value == CameraTypes.Position);
            SetInspectionHeight = new RelayCommand(() =>
            {
                Profile.DetectionHeight = Machine.MachinePosition.Z;
            });

            CopyVisionProfileFromDefaultCommand = new RelayCommand(CopyVisionProfile, () => Camera?.CurrentVisionProfile.Key != "default");

            _restClient = restClient ?? throw new ArgumentNullException(nameof(restClient));
        }

        private string _nozzleTuneStatus =
            "Nozzle: automatic tuning uses 24 fresh images without moving the machine.";
        public string NozzleTuneStatus
        {
            get => _nozzleTuneStatus;
            private set => Set(ref _nozzleTuneStatus, value);
        }

        public RelayCommand AutoTuneNozzleCommand { get; }
        public RelayCommand PreviewTopLightCommand { get; }
        public RelayCommand TurnOffTopLightCommand { get; }

        private string _topLightPreviewStatus = "Top light preview is independent of the saved profile preference.";
        public string TopLightPreviewStatus
        {
            get => _topLightPreviewStatus;
            private set => Set(ref _topLightPreviewStatus, value);
        }

        private async Task PreviewTopLightAsync()
        {
            var machine = Machine;
            var camera = Camera;
            if (machine?.Connected != true || camera?.CameraType?.Value != CameraTypes.Position)
            {
                TopLightPreviewStatus = "Connect the machine and select the position camera first.";
                return;
            }

            var capture = machine.PositionImageCaptureService;
            if (capture == null || !ReferenceEquals(capture.Camera, camera))
            {
                TopLightPreviewStatus = "The live position-camera capture service is unavailable.";
                return;
            }

            try
            {
                TopLightPreviewStatus = "Checking for a live camera frame...";
                var ready = await capture.EnsureCaptureReadyAsync();
                if (!ready.Successful)
                {
                    TopLightPreviewStatus = "Camera not ready: " + ready.ErrorMessage;
                    return;
                }

                // Existing explicit manual preview lease: ON now, automatic OFF
                // after 5 minutes of inactivity. Does not modify/save VisionProfile.LightOn.
                machine.TopLightOn = true;
                await Task.Delay(100);
                TopLightPreviewStatus = machine.TopLightOn
                    ? "TOP LIGHT ON — 5-minute inactivity timeout. Use Turn Light Off to stop sooner."
                    : "Top-light ON was not retained. Check machine status for a transport error.";
            }
            catch (Exception ex)
            {
                TopLightPreviewStatus = "Top-light preview failed: " + ex.Message;
                machine.AddStatusMessage(StatusMessageTypes.Warning, TopLightPreviewStatus);
            }
        }

        private void TurnOffTopLight()
        {
            try
            {
                Machine.TopLightOn = false;
                TopLightPreviewStatus = "Top light OFF.";
            }
            catch (Exception ex)
            {
                TopLightPreviewStatus = "Top-light OFF failed: " + ex.Message;
                Machine?.AddStatusMessage(StatusMessageTypes.Warning, TopLightPreviewStatus);
            }
        }

        private bool _nozzleTuneRunning;

        private async Task AutoTuneNozzleAsync()
        {
            if (_nozzleTuneRunning) return;
            var camera = Camera;
            var profile = Profile;
            if (camera?.CameraType?.Value != CameraTypes.PartInspection ||
                (profile?.Key != VisionProfile.VisionProfile_Nozzle &&
                 profile?.Key != VisionProfile.VisionProfile_NozzleCalibration) ||
                camera.ProfileSource != VisionProfileSource.Camera)
            {
                NozzleTuneStatus = "Select the bottom camera's camera-owned Nozzle profile.";
                return;
            }

            var capture = Machine?.PartInspectionCaptureService;
            if (capture == null || !ReferenceEquals(capture.Camera, camera))
            {
                NozzleTuneStatus = "Bottom camera service is unavailable. " +
                    "Open the bottom camera view and try again.";
                return;
            }

            _nozzleTuneRunning = true;
            NozzleTuneStatus = "Analyzing 24 fresh images; no machine movement.";
            try
            {
                var result = await capture.TuneNozzleOpeningAsync();
                if (!result.Successful)
                {
                    NozzleTuneStatus = result.ErrorMessage;
                    return;
                }
                if (!ReferenceEquals(Camera, camera) || !ReferenceEquals(Profile, profile))
                {
                    NozzleTuneStatus = "Profile changed during tuning; results discarded.";
                    return;
                }

                var tuned = result.Result;
                var oldEnabled = profile.UseAdaptiveDarkOpening;
                var oldDiameter = profile.ExpectedDarkOpeningDiameterMm;
                var oldScale = profile.DarkOpeningTunedPixelsPerMM;
                var oldFind = profile.FindCircles;
                var oldPerform = profile.PerformShapeDetection;
                profile.ExpectedDarkOpeningDiameterMm = tuned.DiameterMm;
                profile.DarkOpeningTunedPixelsPerMM = camera.EffectivePixelsPerMM;
                profile.UseAdaptiveDarkOpening = true;
                profile.FindCircles = true;
                profile.PerformShapeDetection = true;

                var saved = await MachineRepo.SaveCurrentMachineAsync();
                if (!saved.Successful)
                {
                    profile.UseAdaptiveDarkOpening = oldEnabled;
                    profile.ExpectedDarkOpeningDiameterMm = oldDiameter;
                    profile.DarkOpeningTunedPixelsPerMM = oldScale;
                    profile.FindCircles = oldFind;
                    profile.PerformShapeDetection = oldPerform;
                    NozzleTuneStatus = "Opening verified but could not save profile: " +
                        saved.ErrorMessage;
                    return;
                }

                capture.ResetDetections();
                NozzleTuneStatus = $"LOCKED: {tuned.GoodFrames}/{tuned.TotalFrames} images, " +
                    $"opening {tuned.DiameterMm:F3} mm, contrast {tuned.MedianContrast:F1}, " +
                    $"center deviation {tuned.MaxCenterDeviationMm:F3} mm. " +
                    "Adaptive detector enabled and saved.";
            }
            catch (Exception ex)
            {
                NozzleTuneStatus = "Nozzle tuning failed: " + ex.Message;
            }
            finally
            {
                _nozzleTuneRunning = false;
            }
        }

        void SetPixelsPerMM()
        {
            if (Profile == null || !CameraPixelScaleCalibration.TryCalculateText(MeasuredMM, out var pixelsPerMm))
                return;

            // This screen edits the active vision profile, not the camera default.
            CameraPixelScaleCalibration.ApplyToProfile(Profile, pixelsPerMm);
            NotifyCalibrationChanged();
        }

        void ClearProfilePixelsPerMM()
        {
            if (Profile == null)
                return;

            // Null means inherit the camera's calibrated PixelsPerMM.
            Profile.PixelsPerMM = null;
            NotifyCalibrationChanged();
        }

        public string EffectiveCalibrationSummary => Camera == null || Profile == null
            ? "Select a camera and vision profile."
            : $"Effective: {Camera.EffectivePixelsPerMM:F1} px/mm " +
              (Profile.PixelsPerMM.HasValue ? "(vision profile override)" : "(camera default)");

        public RelayCommand ClearExposureOverrideCommand { get; }
        public RelayCommand EnableExposureOverrideCommand { get; }
        public RelayCommand UseExposureAsCameraDefaultCommand { get; }

        public string EffectiveExposureSummary => Camera == null || Profile == null
            ? "Select a camera and profile."
            : $"{Camera.EffectiveExposure:F1} ({(Profile.Exposure.HasValue ? "profile override" : "camera default")})";

        private void UseExposureAsCameraDefault()
        {
            if (Camera?.ProfileSource != VisionProfileSource.Camera ||
                Camera.CameraType?.Value != CameraTypes.PartInspection ||
                Profile?.Key != VisionProfile.VisionProfile_PartInspection ||
                !Profile.Exposure.HasValue) return;
            Camera.Exposure = Profile.Exposure.Value;
            Profile.Exposure = null;
            NotifyCalibrationChanged();
        }

        private void NotifyCalibrationChanged()
        {
            RaisePropertyChanged(nameof(EffectiveExposureSummary));
            ClearExposureOverrideCommand.RaiseCanExecuteChanged();
            EnableExposureOverrideCommand.RaiseCanExecuteChanged();
            UseExposureAsCameraDefaultCommand.RaiseCanExecuteChanged();
            RaisePropertyChanged(nameof(EffectiveCalibrationSummary));
            SetPixelsPerMMCommand.RaiseCanExecuteChanged();
            ClearProfilePixelsPerMMCommand.RaiseCanExecuteChanged();
        }

        public string PolygonHelp { get { return "http://docs.opencv.org/2.4/doc/tutorials/imgproc/shapedescriptors/bounding_rects_circles/bounding_rects_circles.html?highlight=approxpolydp"; } }
        public string PolygonEpsilonHelp { get { return "Parameter specifying the approximation accuracy. This is the maximum distance between the original curve and its approximation"; } }

        public string HarrisCornerLink { get { return "http://docs.opencv.org/2.4/doc/tutorials/features2d/trackingmotion/harris_detector/harris_detector.html"; } }
        public string HarrisCornerApertureHelp { get { return "Apertur parameter for Sobel operation"; } }
        public string HarrisCornerBlockSizeString { get { return "Neighborhood Size"; } }
        public string HarrisCornerKHelp { get { return "Harris detector free parameter."; } }
        public string ContoursLink { get { return "https://docs.opencv.org/4.x/dc/dcf/tutorial_js_contour_features.html"; } }
        public string CannyLink { get { return "http://docs.opencv.org/2.4/modules/imgproc/doc/feature_detection.html"; } }
        public string CannyLink2 { get { return "https://en.wikipedia.org/wiki/Canny_edge_detector"; } }
        public string CannyLowThresholdHelp { get { return "Threshold for Line Detection"; } }
        public string CannyHighThresholdHelp { get { return "Recommended to be set to three times the lower threshold"; } }
        public string CannyHighThresholdTracksLowThresholdHelp { get { return "Force High Threshold to Map to 3x Low Threshold"; } }
        public string CannyApetureSizeHelp { get { return "The size of the Sobel kernel to be used internally"; } }
        public string CannyGradientHelp { get { return "a flag, indicating whether a more accurate  norm  should be used to calculate the image gradient magnitude ( L2gradient=true ), or whether the default  norm  is enough ( L2gradient=false )."; } }

        public string HoughLinesLink { get { return "http://docs.opencv.org/2.4/doc/tutorials/imgproc/imgtrans/hough_lines/hough_lines.html"; } }
        public string HoughLinesRHOHelp { get { return "The resolution of the parameter R in pixels."; } }
        public string HoughLinesThetaHelp { get { return "The resolution of the parameter Theta in Degrees."; } }
        public string HoughLinesThresholdHelp { get { return "The minimum number of intersections to detect a line."; } }
        public string HoughLinesMinLineHelp { get { return "The minimum number of points that can form a line. Lines with less than this number of points are disregarded."; } }
        public string HoughLinesMaxLineGapHelp { get { return "The maximum gap between two points to be considered in the same line."; } }

        public string HoughCirclesLink { get { return "http://docs.opencv.org/2.4/modules/imgproc/doc/feature_detection.html#houghcircles"; } }
        public string HoughCirclesDPHelp { get { return "Inverse ratio of the accumulator resolution to the image resolution. For example, if dp=1 , the accumulator has the same resolution as the input image. If dp=2 , the accumulator has half as big width and height"; } }
        public string HoughCirclesMinDistanceHelp { get { return "Minimum distance between the centers of the detected circles. If the parameter is too small, multiple neighbor circles may be falsely detected in addition to a true one. If it is too large, some circles may be missed."; } }
        public string HoughCirclesParam1Help { get { return "Higher threshold of the two passed to the Canny() edge detector (the lower one is twice smaller)."; } }
        public string HoughCirclesParam2Help { get { return " it is the accumulator threshold for the circle centers at the detection stage. The smaller it is, the more false circles may be detected. Circles, corresponding to the larger accumulator values, will be returned first."; } }
        public string HoughCirclesMinRadiusHelp { get { return "Minimum Radius"; } }
        public string HoughCirclesMaxRadiusHelp { get { return "Maximum Radius"; } }

        public string GaussianBlurLink { get { return "http://docs.opencv.org/2.4/modules/imgproc/doc/filtering.html?highlight=gaussianblur#cv2.GaussianBlur"; } }
        public string GaussianKSizeHelp { get { return "Gaussian kernel size.this is the supplied value for both X and Y.  This can be zero and it will be compueted from sigma."; } }
        public string GaussianSigmaHelp { get { return "Gaussian kernel standard deviation this is supplied for both the X and Y.."; } }

        public string CountourRetrievalModelHelp { get => "How should contours be returned, external works best when there are lots of small countours in a larger one.  List works best when there is one large countour that encloses your shape."; }
        public string CountourRetrievalModelLink { get => "https://docs.opencv.org/4.x/d9/d8b/tutorial_py_contours_hierarchy.html"; }


        void CopyVisionProfile()
        {
            var defaultProfile = Camera.VisionProfiles.FirstOrDefault(vp => vp.Key == VisionProfile.VisionProfile_Defauilt);
            var originalProfile = Camera.CurrentVisionProfile;
            Camera.CurrentVisionProfile = defaultProfile;
            Camera.CurrentVisionProfile.Key = originalProfile.Key;
            Camera.CurrentVisionProfile.Id = originalProfile.Id;
            Camera.CurrentVisionProfile.Name = originalProfile.Name;
        }

        ObservableCollection<EntityHeader> _visionProfiles;
        public ObservableCollection<EntityHeader> VisionProfiles
        {
            get => _visionProfiles;
            set => Set(ref _visionProfiles, value);
        }

        public RelayCommand SaveCommand { get; }

        private string _selectedCameraDevicePath;
        public string SelectedCameraDevicePath
        {
            get { return _selectedCameraDevicePath; }
            set
            {
                if (value != "-1" && value != Camera?.CameraDevice?.Id)
                {
                    Camera.CameraDevice = CameraList.FirstOrDefault(x => x.Id == value);
                }

                Set(ref _selectedCameraDevicePath, value);
            }
        }

        ObservableCollection<EntityHeader> _cameraList;
        public ObservableCollection<EntityHeader> CameraList
        {
            get => _cameraList;
            set => Set(ref _cameraList, value);
        }

        public string SelectedProfile
        {
            get
            {
                if (Camera != null && Camera.ProfileSource == VisionProfileSource.Camera)
                {
                    return Camera.CurrentVisionProfile.Key;
                }
                else
                {
                    return VisionProfile.VisionProfile_Custom;
                }
            }
            set
            {
                if (Camera.CurrentVisionProfile != null)
                {
                    Camera.CurrentVisionProfile.PropertyChanged -= CurrentVisionProfile_PropertyChanged;
                }

                if (value == VisionProfile.VisionProfile_Custom)
                {
                    Camera.CurrentVisionProfile.PropertyChanged += CurrentVisionProfile_PropertyChanged;
                    return;
                }

                if (Camera.CurrentVisionProfile.Key != value || Camera.ProfileSource != VisionProfileSource.Camera)
                {
                    Camera.ProfileSource = VisionProfileSource.Camera;
                    Camera.ProfileSourceId = null;
                    var profile = Camera.VisionProfiles.Where(pf => pf.Key == value).SingleOrDefault();
                    if (profile == null)
                    {
                        var defaultProfile = Camera.VisionProfiles.FirstOrDefault(vp => vp.Key == VisionProfile.VisionProfile_Defauilt);
                        // Tray-specific black-tape profiles inherit existing black-tape
                        // tuning when present, then remain independently editable.
                        var blackTapeTrayProfile =
                            value == VisionProfile.VisionProfile_TapeHoleBlackTapeWhiteTray ||
                            value == VisionProfile.VisionProfile_TapeHoleBlackTapeBlackTray;
                        var sourceProfile = value == VisionProfile.VisionProfile_FeederBarcode
                            ? Camera.VisionProfiles.FirstOrDefault(vp => vp.Key == VisionProfile.VisionProfile_FeederOrigin) ?? defaultProfile
                            : blackTapeTrayProfile
                                ? Camera.VisionProfiles.FirstOrDefault(vp => vp.Key == VisionProfile.VisionProfile_TapeHoleBlackTape) ?? defaultProfile
                                : defaultProfile;
                        var newProfile = JsonConvert.DeserializeObject<VisionProfile>(JsonConvert.SerializeObject(sourceProfile));
                        var ehProfile = VisionProfiles.FirstOrDefault(pf => pf.Key == value);
                        newProfile.Key = ehProfile.Key;
                        newProfile.Id = ehProfile.Id;
                        newProfile.Name = ehProfile.Text;
                        if (newProfile.Key == VisionProfile.VisionProfile_FeederLandmark)
                            FeederLandmarkGeometry.InitializeProfile(newProfile);
                        Camera.VisionProfiles.Add(newProfile);
                        Camera.CurrentVisionProfile = newProfile;
                    }
                    else
                        Camera.CurrentVisionProfile = profile;

                    if (Camera.CameraType.Value == CameraTypes.Position)
                    {
                        Machine.ConfigureTopLight(Camera.CurrentVisionProfile.LightOn, Camera.EffectiveLightPower,
                            Camera.EffectiveLightRed, Camera.EffectiveLightGreen, Camera.EffectiveLightBlue);
                    }
                    else if (Camera.CameraType.Value == CameraTypes.PartInspection)
                    {
                        Machine.ConfigureBottomLight(Camera.CurrentVisionProfile.LightOn, Camera.EffectiveLightPower,
                            Camera.EffectiveLightRed, Camera.EffectiveLightGreen, Camera.EffectiveLightBlue);
                    }

                    Camera.CurrentVisionProfile.PropertyChanged -= CurrentVisionProfile_PropertyChanged;
                    Camera.CurrentVisionProfile.PropertyChanged += CurrentVisionProfile_PropertyChanged;
                }

                if (Camera?.CurrentVisionProfile != null)
                {
                    // Keep listening even when the user reselects the same profile.
                    Camera.CurrentVisionProfile.PropertyChanged -= CurrentVisionProfile_PropertyChanged;
                    Camera.CurrentVisionProfile.PropertyChanged += CurrentVisionProfile_PropertyChanged;
                }
                CopyVisionProfileFromDefaultCommand.RaiseCanExecuteChanged();
                NotifyCalibrationChanged();
            }
        }

        private void CurrentVisionProfile_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(VisionProfile.PixelsPerMM) || e.PropertyName == nameof(VisionProfile.Exposure))
                NotifyCalibrationChanged();

            if (e.PropertyName == nameof(VisionProfile.LightRed) ||
                e.PropertyName == nameof(VisionProfile.LightGreen) ||
                e.PropertyName == nameof(VisionProfile.LightBlue) ||
                e.PropertyName == nameof(VisionProfile.LightOn) ||
                e.PropertyName == nameof(VisionProfile.LightPower))
            {

                if (Camera.CameraType.Value == CameraTypes.Position)
                {
                    Machine.ConfigureTopLight(Camera.CurrentVisionProfile.LightOn, Camera.EffectiveLightPower, Camera.EffectiveLightRed, Camera.EffectiveLightGreen, Camera.EffectiveLightBlue);
                }
                else if (Camera.CameraType.Value == CameraTypes.PartInspection)
                {
                    Machine.ConfigureBottomLight(Camera.CurrentVisionProfile.LightOn, Camera.EffectiveLightPower, Camera.EffectiveLightRed, Camera.EffectiveLightGreen, Camera.EffectiveLightBlue);
                }
            }
        }

        public VisionProfile Profile { get => Camera?.CurrentVisionProfile; }

        MachineCamera _camera;
        public MachineCamera Camera
        {
            get => _camera;
            set
            {
                if (_camera != null)
                    _camera.PropertyChanged -= _camera_PropertyChanged;

                Set(ref _camera, value);

                if (_camera != null)
                {
                    _camera.PropertyChanged += _camera_PropertyChanged;

                    if (_camera.CurrentVisionProfile != null)
                    {
                        Camera.CurrentVisionProfile.PropertyChanged -= CurrentVisionProfile_PropertyChanged;
                        Camera.CurrentVisionProfile.PropertyChanged += CurrentVisionProfile_PropertyChanged;
                    }
                }

                NotifyCalibrationChanged();
            }
        }

        private void _camera_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Camera.CurrentVisionProfile))
            {
                Camera.CurrentVisionProfile.PropertyChanged -= CurrentVisionProfile_PropertyChanged;
                Camera.CurrentVisionProfile.PropertyChanged += CurrentVisionProfile_PropertyChanged;

                var profile = Camera.VisionProfiles.FirstOrDefault(prf => prf.Id == Camera.CurrentVisionProfile.Id);
                if (profile != null)
                {
                    CustomProfile = null;
                }
                else
                {
                    CustomProfile = EntityHeader.Create(Camera.CurrentVisionProfile.Id, Camera.CurrentVisionProfile.Key, Camera.CurrentVisionProfile.Name);
                }
             
                RaisePropertyChanged(nameof(SelectedProfile));
                RaisePropertyChanged(nameof(Profile));
                NotifyCalibrationChanged();
            }
            else if (e.PropertyName == nameof(Camera.PixelsPerMM) || e.PropertyName == nameof(Camera.Exposure))
            {
                NotifyCalibrationChanged();
            }
            else if (e.PropertyName == nameof(Camera.LightPower) ||
                     e.PropertyName == nameof(Camera.LightRed) ||
                     e.PropertyName == nameof(Camera.LightGreen) ||
                     e.PropertyName == nameof(Camera.LightBlue))
            {
                if (Camera.CameraType.Value == CameraTypes.Position)
                {
                    Machine.ConfigureTopLight(Camera.CurrentVisionProfile.LightOn, Camera.EffectiveLightPower, Camera.EffectiveLightRed, Camera.EffectiveLightGreen, Camera.EffectiveLightBlue);
                }
                else if (Camera.CameraType.Value == CameraTypes.PartInspection)
                {
                    Machine.ConfigureBottomLight(Camera.CurrentVisionProfile.LightOn, Camera.EffectiveLightPower, Camera.EffectiveLightRed, Camera.EffectiveLightGreen, Camera.EffectiveLightBlue);
                }
            }
        }

        EntityHeader _customProfile;
        public EntityHeader CustomProfile
        {
            get => _customProfile;
            set => Set(ref _customProfile, value);
        }

        public async Task SaveAsync()
        {
            if (Camera != null)
            {
                switch (Camera.ProfileSource)
                {
                    case VisionProfileSource.Component:
                        if (CustomProfile != null)
                            Profile.Name = CustomProfile.Text;

                        if (Camera.CameraType.Value == CameraTypes.PartInspection)
                        {
                            await _restClient.PutAsync($"/api/mfg/component/{Camera.ProfileSourceId}/visionprofile/inspection", Profile);
                        }
                        else if (Profile.Name.ToLower().Contains("tape"))
                        {
                            await _restClient.PutAsync($"/api/mfg/component/{Camera.ProfileSourceId}/visionprofile/partintape", Profile);
                        }
                        else if (Profile.Name.ToLower().Contains("board"))
                        {
                            await _restClient.PutAsync($"/api/mfg/component/{Camera.ProfileSourceId}/visionprofile/partonboard", Profile);
                        }
                        break;
                    case VisionProfileSource.ComponentPackage:
                        if (CustomProfile != null)
                            Profile.Name = CustomProfile.Text;

                        if (Camera.CameraType.Value == CameraTypes.PartInspection)
                        {
                            await _restClient.PutAsync($"/api/mfg/component/package/{Camera.ProfileSourceId}/visionprofile/inspection", Profile);
                        }
                        else if (Profile.Name.ToLower().Contains("tape"))
                        {
                            await _restClient.PutAsync($"/api/mfg/component/package/{Camera.ProfileSourceId}/visionprofile/partintape", Profile);
                        }
                        else if (Profile.Name.ToLower().Contains("board"))
                        {
                            await _restClient.PutAsync($"/api/mfg/component/package/{Camera.ProfileSourceId}/visionprofile/partonboard", Profile);
                        }
                        break;
                    case VisionProfileSource.Camera:
                        await MachineRepo.SaveCurrentMachineAsync();
                        break;
                }
            }
            else
                await MachineRepo.SaveCurrentMachineAsync();

        }

        // Do not bind the TextBox directly to double?: that normalizes "2."
        // before the user can finish typing "2.2".
        private string _measuedMM;
        public string MeasuredMM
        {
            get => _measuedMM;
            set
            {
                Set(ref _measuedMM, value);
                SetPixelsPerMMCommand.RaiseCanExecuteChanged();
            }
        }

        public RelayCommand ClearProfilePixelsPerMMCommand { get; }
        public RelayCommand SetPixelsPerMMCommand { get; }
        public RelayCommand SetInspectionHeight { get; }
        public RelayCommand CopyVisionProfileFromDefaultCommand { get; }
    }
}
