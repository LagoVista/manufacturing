// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 11be4e2f7de70a5cf24cabbca59c98c002921f341ed71080f317da6523f0c2ea
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Attributes;
using LagoVista.Core.Models;
using LagoVista.Manufacturing.Models.Resources;
using System;
using System.Collections.Generic;
using System.Threading;

namespace LagoVista.PickAndPlace.Models
{
    public enum ContourRetrieveModes
    {
        [EnumLabel("external", ManufacturingResources.Names.ContourRetrieveMode_External, typeof(ManufacturingResources))]
        External = 0,
        [EnumLabel("list", ManufacturingResources.Names.ContourRetrieveMode_List, typeof(ManufacturingResources))]
        List = 1,
        [EnumLabel("twolevel", ManufacturingResources.Names.ContourRetrieveMode_TwoLevelHierarchy, typeof(ManufacturingResources))]
        TwoLevelHierarchy = 2,
        [EnumLabel("tree", ManufacturingResources.Names.ContourRetrieveMode_Tree, typeof(ManufacturingResources))]
        Tree = 3,
        [EnumLabel("floodfill", ManufacturingResources.Names.ContourRetrieveMode_FloodFill, typeof(ManufacturingResources))]
        FloodFill = 4,
        
    }

    public class VisionProfile : ModelBase
    {
        public static List<EntityHeader> DefaultVisionProfiles
        {
            get
            {
                return new List<EntityHeader>()
                {
                    EntityHeader.Create(VisionProfile_Defauilt,VisionProfile_Defauilt, ManufacturingResources.VisionProfile_Defauilt),
                    EntityHeader.Create(VisionProfile_BoardFiducial,VisionProfile_BoardFiducial, ManufacturingResources.VisionProfile_BoardFiducial),
                    EntityHeader.Create(VisionProfile_CameraLocator, VisionProfile_CameraLocator, ManufacturingResources.VisionProfile_CameraLocator),
                    EntityHeader.Create(VisionProfile_MachineFiducual, VisionProfile_MachineFiducual, ManufacturingResources.VisionProfile_MachineFiducual),
                    EntityHeader.Create(VisionProfile_MachineFiducual, VisionProfile_KnownLocation, ManufacturingResources.VisionProfile_KnownLocation),
                    EntityHeader.Create(VisionProfile_Nozzle,VisionProfile_Nozzle, ManufacturingResources.VisionProfile_Nozzle),
                    EntityHeader.Create(VisionProfile_NozzleCalibration, VisionProfile_NozzleCalibration, ManufacturingResources.VisionProfile_NozzleCalibration),
                    EntityHeader.Create(VisionProfile_PartInspection, VisionProfile_PartInspection, ManufacturingResources.VisionProfile_PartInspection),
                    EntityHeader.Create(VisionProfile_CalibrationDisc, VisionProfile_CalibrationDisc, "Calibration Disc"),
                    EntityHeader.Create(VisionProfile_SquarePart,VisionProfile_SquarePart, ManufacturingResources.VisionProfile_SquarePart),
                    EntityHeader.Create(VisionProfile_StagingPlateHole,VisionProfile_StagingPlateHole, ManufacturingResources.VisionProfile_StagingPlateHole),
                    EntityHeader.Create(VisionProfile_TapeHole,VisionProfile_TapeHole, ManufacturingResources.VisionProfile_TapeHole),
                    EntityHeader.Create(VisionProfile_TapeHoleBlackTape,VisionProfile_TapeHoleBlackTape, ManufacturingResources.VisionProfile_TapeHoleBlackTape),
                    EntityHeader.Create(VisionProfile_TapeHoleBlackTapeWhiteTray, VisionProfile_TapeHoleBlackTapeWhiteTray, ManufacturingResources.VisionProfile_TapeHoleBlackTapeWhiteTray),
                    EntityHeader.Create(VisionProfile_TapeHoleBlackTapeBlackTray, VisionProfile_TapeHoleBlackTapeBlackTray, ManufacturingResources.VisionProfile_TapeHoleBlackTapeBlackTray),
                    EntityHeader.Create(VisionProfile_TapeHoleClearTape, VisionProfile_TapeHoleClearTape, ManufacturingResources.VisionProfile_TapeHoleClearTape),
                    EntityHeader.Create(VisionProfile_TapeHoleWhiteTape, VisionProfile_TapeHoleWhiteTape, ManufacturingResources.VisionProfile_TapeHoleWhiteTape),
                    EntityHeader.Create(VisionProfile_TapeHoleWhiteTape, VisionProfile_FeederOrigin, ManufacturingResources.VisionProfile_FeederOrigin),
                    EntityHeader.Create(VisionProfile_FeederBarcode, VisionProfile_FeederBarcode, ManufacturingResources.VisionProfile_FeederBarcode),
                    EntityHeader.Create(VisionProfile_PartInWhiteTape, VisionProfile_PartInWhiteTape, ManufacturingResources.VisionProfile_PartInWhiteTape),
                    EntityHeader.Create(VisionProfile_PartInBlackTape, VisionProfile_PartInBlackTape, ManufacturingResources.VisionProfile_PartInBlackTape),
                    EntityHeader.Create(VisionProfile_PartInClearTape, VisionProfile_PartInClearTape, ManufacturingResources.VisionProfile_PartInClearTape),
                    EntityHeader.Create(VisionProfile_PartOnBoard, VisionProfile_PartOnBoard, ManufacturingResources.VisionProfile_PartOnBoard),
                    EntityHeader.Create(VisionProfile_FeederFiducial, VisionProfile_FeederFiducial, ManufacturingResources.VisionProfile_FeederFiducial),
                    EntityHeader.Create(VisionProfile_FeederLandmark, VisionProfile_FeederLandmark, ManufacturingResources.VisionProfile_FeederLandmark),
                    EntityHeader.Create(VisionProfile_Custom, VisionProfile_Custom, ManufacturingResources.VisionProfile_Custom),
                };
            }
        }

        public const string VisionProfile_Defauilt = "default";
        public const string VisionProfile_BoardFiducial = "brdfiducial";
        public const string VisionProfile_CameraLocator = "cameralocator";
        public const string VisionProfile_MachineFiducual = "macfiducial";
        public const string VisionProfile_KnownLocation = "knownlocation";
        public const string VisionProfile_TapeHole = "tapehole";
        public const string VisionProfile_TapeHoleWhiteTape= "tapeholewhite";
        public const string VisionProfile_TapeHoleBlackTape = "tapeholeblack";
        public const string VisionProfile_TapeHoleBlackTapeWhiteTray = "tapeholeblackwhitetray";
        public const string VisionProfile_TapeHoleBlackTapeBlackTray = "tapeholeblackblacktray";
        public const string VisionProfile_TapeHoleClearTape = "tapeholeclear";
        public const string VisionProfile_SquarePart = "squarepart";
        public const string VisionProfile_Nozzle = "nozzle";
        public const string VisionProfile_NozzleCalibration = "nozzlecalibration";
        public const string VisionProfile_PartInspection = "partinspection";
        public const string VisionProfile_CalibrationDisc = "calibrationdisc";
        public const string VisionProfile_PartOnBoard = "partonboard";
        public const string VisionProfile_FeederFiducial = "feederfiducial";
        public const string VisionProfile_FeederLandmark = "feederlandmark";
        public const string VisionProfile_StagingPlateHole = "stagingplatehole";
        public const string VisionProfile_FeederOrigin = "feederorigin";
        public const string VisionProfile_FeederBarcode = "feederbarcode";
        public const string VisionProfile_PartInWhiteTape = "partinwhitetape";
        public const string VisionProfile_PartInBlackTape = "partinblacktape";
        public const string VisionProfile_PartInClearTape = "partincleartape";
        public const string VisionProfile_Custom = "custom";


        private string _name;
        public string Name
        {
            get { return _name; }
            set { _name = value; RaisePropertyChanged(); }
        }

        public string Id { get; set; }

        public string Key { get; set; }

        private bool _showOriginalImage;
        public bool ShowOriginalImage
        {
            get => _showOriginalImage;
            set => Set(ref _showOriginalImage, value);
        }

        private bool _show200PixelSquare;
        public bool Show200PixelSquare
        {
            get => _show200PixelSquare;
            set => Set(ref _show200PixelSquare, value);
        }


        private EntityHeader<ContourRetrieveModes> _contourRetrievalModes = EntityHeader<ContourRetrieveModes>.Create(ContourRetrieveModes.External);
        [FormField(LabelResource:ManufacturingResources.Names.VisionProfile_CountourRetrievealMode, WaterMark:ManufacturingResources.Names.VisionProfile_CountourRetrievealMode_Select, EnumType:typeof(ContourRetrieveModes), ResourceType:typeof(ManufacturingResources))]
        public EntityHeader<ContourRetrieveModes> ContourRetrieveMode
        {
            get => _contourRetrievalModes;
            set => Set(ref _contourRetrievalModes, value);
        }


        private bool _useBlurredImage;
        public bool UseBlurredImage
        {
            get => _useBlurredImage;
            set => Set(ref _useBlurredImage, value);
        }

        private bool _showFoundObjectsList = true;
        public bool ShowFoundObjectsList
        {
            get => _showFoundObjectsList;
            set => Set(ref _showFoundObjectsList, value);
        }

        // Display-only arbitration while the stationary T001 acceptance proof
        // is on screen. Never persisted, never used by the detector.
        private volatile bool _hideCalibrationDiscCandidateOverlay;
        [Newtonsoft.Json.JsonIgnore]
        public bool HideCalibrationDiscCandidateOverlay
        {
            get => _hideCalibrationDiscCandidateOverlay;
            set => _hideCalibrationDiscCandidateOverlay = value;
        }

        private bool _showCrosshairs = true;
        public bool ShowCrossHairs
        {
            get => _showCrosshairs;
            set => Set(ref _showCrosshairs, value);
        }

        /* Null means inherit the camera baseline. */
        private double? _brightness;
        public double? Brightness
        {
            get { return _brightness; }
            set
            {
                _brightness = value.HasValue ? Math.Round(value.Value, 1) : (double?)null;
                RaisePropertyChanged();
            }
        }

        private double? _contrast;
        public double? Contrast
        {
            get { return _contrast; }
            set
            {
                _contrast = value.HasValue ? Math.Round(value.Value, 1) : (double?)null;
                RaisePropertyChanged();
            }
        }

        private double _targetImageRadius = 2;
        public double TargetImageRadius
        {
            get { return _targetImageRadius; }
            set { _targetImageRadius = Math.Round(value, 1); RaisePropertyChanged(); }
        }

        // Staging-hole search acquisition offset from the optical image
        // center, in millimeters. This never changes machine origin.
        // Older persisted profiles default to optical-center search (0,0).
        private double _stagingSearchOffsetXmm;
        public double StagingSearchOffsetXmm
        {
            get => _stagingSearchOffsetXmm;
            set => Set(ref _stagingSearchOffsetXmm, Math.Round(value, 3));
        }

        private double _stagingSearchOffsetYmm;
        public double StagingSearchOffsetYmm
        {
            get => _stagingSearchOffsetYmm;
            set => Set(ref _stagingSearchOffsetYmm, Math.Round(value, 3));
        }

        private double? _focus;
        public double? Focus
        {
            get { return _focus; }
            set
            {
                _focus = value.HasValue ? Math.Round(value.Value, 1) : (double?)null;
                RaisePropertyChanged();
            }
        }

        private bool _invert;
        public bool Invert
        {
            get => _invert;
            set => Set(ref _invert, value);
        }


        private double? _exposure;
        public double? Exposure
        {
            get { return _exposure; }
            set
            {
                _exposure = value.HasValue ? Math.Round(value.Value, 1) : (double?)null;
                RaisePropertyChanged();
            }
        }

        private bool _findRectangles;
        public bool FindRectangles
        {
            get => _findRectangles;
            set { Set(ref _findRectangles, value); }
        }

        // Enabled only by a successful, repeatable image-tuning pass.
        private bool _useAdaptiveDarkOpening;
        public bool UseAdaptiveDarkOpening
        {
            get => _useAdaptiveDarkOpening;
            set => Set(ref _useAdaptiveDarkOpening, value);
        }

        private double _expectedDarkOpeningDiameterMm;
        public double ExpectedDarkOpeningDiameterMm
        {
            get => _expectedDarkOpeningDiameterMm;
            set => Set(ref _expectedDarkOpeningDiameterMm, Math.Round(value, 3));
        }

        // The px/mm in effect when the nozzle opening's physical diameter
        // was measured. Older profiles do not contain this field: their
        // saved diameters must be treated as unverified after calibration.
        private double? _darkOpeningTunedPixelsPerMM;
        public double? DarkOpeningTunedPixelsPerMM
        {
            get => _darkOpeningTunedPixelsPerMM;
            set => Set(ref _darkOpeningTunedPixelsPerMM,
                value.HasValue ? Math.Round(value.Value, 3) : (double?)null);
        }

        // Physical dimensions of the fixed three-dot feeder landmark, in mm.
        // Null means not yet measured. These fields do not authorize detection
        // or movement; a future landmark detector must validate its geometry.
        // Existing profiles retain their settings and default to null.
        private double? _feederLandmarkCenterDotDiameterMm;
        public double? FeederLandmarkCenterDotDiameterMm
        {
            get => _feederLandmarkCenterDotDiameterMm;
            set => Set(ref _feederLandmarkCenterDotDiameterMm, value);
        }

        private double? _feederLandmarkSideDotDiameterMm;
        public double? FeederLandmarkSideDotDiameterMm
        {
            get => _feederLandmarkSideDotDiameterMm;
            set => Set(ref _feederLandmarkSideDotDiameterMm, value);
        }

        private double? _feederLandmarkCenterToSideSpacingMm;
        public double? FeederLandmarkCenterToSideSpacingMm
        {
            get => _feederLandmarkCenterToSideSpacingMm;
            set => Set(ref _feederLandmarkCenterToSideSpacingMm, value);
        }

        private bool _findCircles;
        public bool FindCircles
        {
            get => _findCircles;
            set { Set(ref _findCircles, value); }
        }

        private bool _findLines;
        public bool FindLines
        {
            get => _findLines;
            set { Set(ref _findLines, value); }
        }

        private bool _findCorners;
        public bool FindCorners
        {
            get => _findCorners;
            set { Set(ref _findCorners, value); }
        }

        private double _polygonEpsilonFactor = 0.05;
        public double PolygonEpsilonFactor
        {
            get { return _polygonEpsilonFactor; }
            set { _polygonEpsilonFactor = Math.Round(value, 3); RaisePropertyChanged(); }
        }

        private bool _findIrregularPolygons = true;
        public bool FindIrregularPolygons
        {
            get { return _findIrregularPolygons; }
            set { _findIrregularPolygons = value; RaisePropertyChanged(); }
        }

        private bool _locateByPads;
        public bool LocateByPads
        {
            get => _locateByPads;
            set => Set(ref _locateByPads, value);
        }


        private double? _detectionHeight;
        public double? DetectionHeight
        {
            get => _detectionHeight;
            set => Set(ref _detectionHeight, value);
        }


        private bool _findLandScape = true;
        public bool FindLandScape
        {
            get { return _findLandScape; }
            set { _findLandScape = value; RaisePropertyChanged(); }
        }

        private bool _findPortrait = true;
        public bool FindPortrait
        {
            get { return _findPortrait; }
            set { _findPortrait = value; RaisePropertyChanged(); }
        }


        private bool _contourFindOnlyClosed = true;
        public bool ContourFindOnlyClosed
        {
            get { return _contourFindOnlyClosed; }
            set { _contourFindOnlyClosed = value; RaisePropertyChanged(); }
        }


        private double _contourMinArea = 100;
        public double ContourMinArea
        {
            get { return _contourMinArea; }
            set { _contourMinArea = value; RaisePropertyChanged(); }
        }
        

        double? _pixelsPerMM;
        public double? PixelsPerMM
        {
            get { return _pixelsPerMM; }
            set { Set(ref _pixelsPerMM, value.HasValue ? Math.Round(value.Value, 1) : (double?)null); }
        }

        private double _contourMaxArea = 800;
        public double CountourMaxArea
        {
            get { return _contourMaxArea; }
            set { _contourMaxArea = value; RaisePropertyChanged(); }
        }

        private int _harrisCornerApeture = 3;
        public int HarrisCornerAperture
        {
            get { return _harrisCornerApeture; }
            set { _harrisCornerApeture = value; RaisePropertyChanged(); }
        }

        private int _harrisCornerBlockSize = 2;
        public int HarrisCornerBlockSize
        {
            get { return _harrisCornerBlockSize; }
            set { _harrisCornerBlockSize = value; RaisePropertyChanged(); }
        }

        private double _harrisCornerK = 0.04;
        public double HarrisCornerK
        {
            get { return _harrisCornerK; }
            set { _harrisCornerK = value; RaisePropertyChanged(); }
        }

        private int _harrisCornerThreshold = 200;
        public int HarrisCornerThreshold
        {
            get { return _harrisCornerThreshold; }
            set { _harrisCornerThreshold = value; RaisePropertyChanged(); }
        }

        private double _guassianSigma = 2;
        public double GaussianSigma
        {
            get { return _guassianSigma; }
            set { _guassianSigma = Math.Round(value, 2); RaisePropertyChanged(); }
        }


        private int _guassianKernelSize = 2;
        public int GausianKernellSize
        {
            get { return _guassianKernelSize; }
            set { _guassianKernelSize = value; RaisePropertyChanged(); }
        }

        private double _thresholdEdgeDetection = 5;
        public double ThresholdEdgeDetection
        {
            get { return _thresholdEdgeDetection; }
            set
            {
                _thresholdEdgeDetection = value;
                RaisePropertyChanged();
            }
        }

        private bool _useCannyEdgeDetection;
        public bool UseCannyEdgeDetection
        {
            get { return _useCannyEdgeDetection; }
            set { Set(ref _useCannyEdgeDetection, value); }
        }

        private double _cannyLowThreshold = 5;
        public double CannyLowThreshold
        {
            get { return _cannyLowThreshold; }
            set
            {
                _cannyLowThreshold = value;
                RaisePropertyChanged();
                RaisePropertyChanged(nameof(CannyHighThreshold));
            }
        }

        private bool _forTopCamera;
        public bool ForTopCamera
        {
            set { Set(ref _forTopCamera, value); }
            get { return _forTopCamera; }
        }

        private double _zoomLevel = 1;
        public double ZoomLevel
        {
            set { Set(ref _zoomLevel, value); }
            get { return _zoomLevel; }
        }

        public double CannyHighThreshold { get { return CannyLowThreshold * 3; } set { } }
        private int _cannyApetureSize = 3;
        public int CannyApetureSize
        {
            get { return _cannyApetureSize; }
            set
            {
                if (value % 2 == 0)
                {
                    value += 1;
                }

                value = Math.Min(value, 7);
                value = Math.Max(value, 3);

                _cannyApetureSize = value;
                RaisePropertyChanged();
            }
        }

        private bool _cannyGradiant = true;
        public bool CannyGradient
        {
            get { return _cannyGradiant; }
            set { _cannyGradiant = value; RaisePropertyChanged(); }
        }

        double _errorToleranceMM = 0.1;
        public double ErrorToleranceMM
        {
            get => _errorToleranceMM;
            set => Set(ref _errorToleranceMM, Math.Round(value, 2));
        }

        int _stabilizationCount = 5;
        public int StabilizationCount
        {
            get => _stabilizationCount;
            set => Set(ref _stabilizationCount, value);
        }

        private double _houghLinesRHO = 1;
        public double HoughLinesRHO
        {
            get { return _houghLinesRHO; }
            set { _houghLinesRHO = value; RaisePropertyChanged(); }
        }
        private double _houghLinesTheta = Math.PI / 180;
        public double HoughLinesTheta
        {
            get { return _houghLinesTheta; }
            set { _houghLinesTheta = value; RaisePropertyChanged(); }
        }
        private int _houghLinesThreshold = 80;
        public int HoughLinesThreshold
        {
            get { return _houghLinesThreshold; }
            set { _houghLinesThreshold = value; RaisePropertyChanged(); }
        }
        private double _houghLinesMinLength = 30;
        public double HoughLinesMinLineLength
        {
            get { return _houghLinesMinLength; }
            set { _houghLinesMinLength = value; RaisePropertyChanged(); }
        }
        private double _houghLinesMaxLineGap = 10;
        public double HoughLinesMaxLineGap
        {
            get { return _houghLinesMaxLineGap; }
            set { _houghLinesMaxLineGap = value; RaisePropertyChanged(); }
        }

        private double _houghCirclesDP = 2;
        public double HoughCirclesDP
        {
            get { return _houghCirclesDP; }
            set { _houghCirclesDP = Math.Round(value, 3); RaisePropertyChanged(); }
        }
        private double _houghLinesCircleMinDistance = 32;
        public double HoughCirclesMinDistance
        {
            get { return _houghLinesCircleMinDistance; }
            set { _houghLinesCircleMinDistance = Math.Round(value, 1); RaisePropertyChanged(); }
        }

        //Canny Threshold
        private double _houghCirclesParam1 = 30;
        public double HoughCirclesParam1
        {
            get { return _houghCirclesParam1; }
            set { _houghCirclesParam1 = Math.Round(value, 1); RaisePropertyChanged(); }
        }

        //Circle Accumulator Threshold
        private double _houghCirclesParam2 = 550;
        public double HoughCirclesParam2
        {
            get { return _houghCirclesParam2; }
            set { _houghCirclesParam2 = Math.Round(value, 1); RaisePropertyChanged(); }
        }
        private double _houghCirclesMinRadius = 1;
        public double HoughCirclesMinRadius
        {
            get { return _houghCirclesMinRadius; }
            set { _houghCirclesMinRadius = Math.Round(value, 1); RaisePropertyChanged(); }
        }
        private double _houghCirclesMaxRadius = 10;
        public double HoughCirclesMaxRadius
        {
            get { return _houghCirclesMaxRadius; }
            set { _houghCirclesMaxRadius = Math.Round(value, 1); RaisePropertyChanged(); }
        }

        private bool _applyMask = false;
        public bool ApplyMask
        {
            get { return _applyMask; }
            set { _applyMask = value; RaisePropertyChanged(); }
        }

        // Opt-in pilot; absent in older persisted profiles means manual mode.
        private bool _autoThreshold;
        public bool AutoThreshold
        {
            get => _autoThreshold;
            set => Set(ref _autoThreshold, value);
        }

        private bool _applyThreshold = false;
        public bool ApplyThreshold
        {
            get { return _applyThreshold; }
            set { _applyThreshold = value; RaisePropertyChanged(); }
        }

        public byte _primaryThreshold = 80;
        public byte PrimaryThreshold
        {
            get { return _primaryThreshold; }
            set { _primaryThreshold = value; RaisePropertyChanged(); }
        }

        private bool _lightOn = false;
        public bool LightOn
        {
            get { return _lightOn; }
            set { Set(ref _lightOn, value); }
        }

        private byte? _red;
        public byte? LightRed
        {
            get { return _red; }
            set { Set(ref _red, value); }
        }

        private byte? _green;
        public byte? LightGreen
        {
            get { return _green; }
            set { Set(ref _green, value); }
        }

        private byte? _blue;
        public byte? LightBlue
        {
            get { return _blue; }
            set { Set(ref _blue, value); }
        }

        private byte? _power;
        public byte? LightPower
        {
            get { return _power; }
            set { Set(ref _power, value); }
        }

        private bool _performShapeDetection;
        public bool PerformShapeDetection
        {
            get { return _performShapeDetection; }
            set { Set(ref _performShapeDetection, value); }
        }

        private bool _showRectLocatorImage;
        public bool ShowRectLocatorImage
        {
            get => _showRectLocatorImage;
            set => Set(ref _showRectLocatorImage, value);
        }

        public override string ToString()
        {
            return Name;
        }
    }
}
