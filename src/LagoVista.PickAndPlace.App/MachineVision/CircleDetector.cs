// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: b1455b029fe86d3df1f67aa03aff42940f6bb30f0d3b677cdfaaf22e49a5ab92
// IndexVersion: 2
// --- END CODE INDEX META ---
using Emgu.CV.CvEnum;
using Emgu.CV;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using System;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.Interfaces.Services;
using LagoVista.PickAndPlace.Interfaces;
using Emgu.CV.Structure;
using Emgu.CV.Util;
using System.Collections.ObjectModel;
using System.Linq;

namespace LagoVista.PickAndPlace.App.MachineVision
{
    public class CircleDetector : ICircleDetector<IInputOutputArray>
    {
        private ObservableCollection<MVLocatedCircle> _foundCircles = new ObservableCollection<MVLocatedCircle>();
        private readonly ILocatorViewModel _locatorViewModel;

        int _iteration = 0;
        private bool _autoKnownLocation;
        private bool _feederLandmark;
        private readonly KnownLocationAutoThresholdGate _autoCircleGate = new KnownLocationAutoThresholdGate();

        public string LatestNozzleRejection { get; private set; }
        public string LatestBoardFiducialDiagnostic { get; private set; }
        public string LatestTapeHoleDiagnostic { get; private set; }
        public string LatestFeederLandmarkDiagnostic { get; private set; } = "No feeder-landmark frame processed.";
        public string LatestCalibrationDiscDiagnostic { get; private set; } =
            "No calibration-disc frame processed yet.";

        public CircleDetector(ILocatorViewModel locatorViewModel)
        {
            _locatorViewModel = locatorViewModel;
        }

        public void FindCircles(IMVImage<IInputOutputArray> input, MachineCamera camera,
            System.Drawing.Size size, double? expectedOpeningDiameterOverrideMm = null)
        {
            _iteration++;
            LatestNozzleRejection = null;
            LatestBoardFiducialDiagnostic = null;
            LatestTapeHoleDiagnostic = null;

            var profile = camera.CurrentVisionProfile;
            var center = size.Center();

            var adaptiveNozzle = profile.UseAdaptiveDarkOpening &&
                (profile.Key == VisionProfile.VisionProfile_Nozzle ||
                 profile.Key == VisionProfile.VisionProfile_NozzleCalibration);
            var scaledTarget = adaptiveNozzle
                ? (int)Math.Round(DarkCircularOpeningLocator.EffectiveAcquisitionRadiusPixels(
                    size.Width, size.Height, camera.EffectivePixelsPerMM, profile.TargetImageRadius))
                : Convert.ToInt32(profile.TargetImageRadius * camera.EffectivePixelsPerMM);
            var stagingPlateHole = profile.Key == VisionProfile.VisionProfile_StagingPlateHole;
            // Search-region position is profile-controlled for staging holes.
            // The MVLocatedCircle optical center stays at frame center, so
            // moving the ROI does NOT change the target machine alignment.
            var searchCenter = stagingPlateHole
                ? StagingHoleSearchRegion.Center(size.Width, size.Height,
                    camera.EffectivePixelsPerMM, profile.StagingSearchOffsetXmm,
                    profile.StagingSearchOffsetYmm)
                : new LagoVista.Core.Models.Drawing.Point2D<double>(center.X, center.Y);
            var search = new CircleF(new System.Drawing.PointF(
                (float)searchCenter.X, (float)searchCenter.Y), scaledTarget);
            var calibrationDisc = profile.Key == VisionProfile.VisionProfile_CalibrationDisc;
            var boardFiducial = camera.CameraType?.Value == CameraTypes.Position &&
                profile.Key == VisionProfile.VisionProfile_BoardFiducial;
            var feederFiducial = camera.CameraType?.Value == CameraTypes.Position &&
                profile.Key == VisionProfile.VisionProfile_FeederFiducial;
            var feederLandmark = camera.CameraType?.Value == CameraTypes.Position &&
                profile.Key == VisionProfile.VisionProfile_FeederLandmark;
            var autoAdditional = camera.CameraType?.Value == CameraTypes.Position &&
                CircleAutoThresholdProfiles.IsAdditional(profile.Key) && profile.AutoThreshold;
            var tapeHole = profile.Key == VisionProfile.VisionProfile_TapeHole ||
                profile.Key == VisionProfile.VisionProfile_TapeHoleWhiteTape ||
                profile.Key == VisionProfile.VisionProfile_TapeHoleBlackTape ||
                profile.Key == VisionProfile.VisionProfile_TapeHoleBlackTapeWhiteTray ||
                profile.Key == VisionProfile.VisionProfile_TapeHoleBlackTapeBlackTray ||
                profile.Key == VisionProfile.VisionProfile_TapeHoleClearTape;
            var uniqueFiducial = boardFiducial || feederFiducial || feederLandmark || autoAdditional;
            if (feederLandmark != _feederLandmark)
            {
                _foundCircles.Clear();
                _feederLandmark = feederLandmark;
            }
            var autoKnownLocation = camera.CameraType?.Value == CameraTypes.Position &&
                (profile.Key == VisionProfile.VisionProfile_KnownLocation || boardFiducial) && profile.AutoThreshold;
            if (_autoKnownLocation != autoKnownLocation)
            {
                _foundCircles.Clear();
                _autoCircleGate.Reset();
                _autoKnownLocation = autoKnownLocation;
            }

            CircleF[] circles;
            if (feederLandmark)
            {
                var located = FindFeederLandmark(input, camera, profile, search, size, out var landmarkDiagnostic);
                LatestFeederLandmarkDiagnostic = landmarkDiagnostic;
                circles = located.HasValue ? new[] { located.Value } : Array.Empty<CircleF>();
            }
            else if (autoKnownLocation)
            {
                // ShapeDetectionService supplies the exact ROI-derived binary
                // preview. Reuse the bright-disc centroid and geometry gates.
                var located = FindStagingPlateHole(input, camera, profile, search,
                    center, true, out var contourDiagnostic, presegmentedKnownLocation: true, boardFiducial: boardFiducial);
                if (boardFiducial) LatestBoardFiducialDiagnostic = contourDiagnostic;
                if (!located.HasValue)
                {
                    _foundCircles.Clear();
                    _autoCircleGate.Reset();
                    circles = Array.Empty<CircleF>();
                }
                else
                {
                    var c = located.Value;
                    if (!_autoCircleGate.ObserveCircle(c.Center.X, c.Center.Y,
                        c.Radius * 2, camera.EffectivePixelsPerMM))
                        _foundCircles.Clear();
                    circles = new[] { c };
                }
            }
            else if (stagingPlateHole || calibrationDisc)
            {
                // Both are bright filled targets on dark backgrounds. Reuse
                // Otsu/contour-area centroids instead of a jittery Hough edge.
                // Calibration Disc additionally verifies shape circularity.
                var located = FindStagingPlateHole(input, camera, profile, search,
                    center, calibrationDisc, out var contourDiagnostics);
                if (calibrationDisc)
                    LatestCalibrationDiscDiagnostic = contourDiagnostics;
                circles = located.HasValue ? new[] { located.Value } : Array.Empty<CircleF>();
            }
            else if (adaptiveNozzle)
            {
                // Match the verified dark core in raw grayscale, independently
                // of the profile's legacy Hough and manual threshold settings.
                var gray = input.Image as Image<Gray, byte>;
                var rejection = new DarkCircularOpeningLocator.RejectionDiagnostics();
                var opening = gray == null ? null : DarkCircularOpeningLocator.Find(
                    gray.Data, gray.Width, gray.Height, camera.EffectivePixelsPerMM,
                    profile.TargetImageRadius,
                    expectedOpeningDiameterOverrideMm ??
                        DarkOpeningScaleGuard.EffectiveExpectedDiameterMm(
                            profile.ExpectedDarkOpeningDiameterMm,
                            profile.DarkOpeningTunedPixelsPerMM,
                            camera.EffectivePixelsPerMM), rejection);
                LatestNozzleRejection = opening == null
                    ? gray == null ? "INPUT IS NOT GRAYSCALE" :
                        rejection.PrimaryReason + " / " + rejection.ShortSummary
                    : rejection.TinyRingGapRepairUsed
                        ? "LOCKED OPENING: TINY RING GAP REPAIRED / RAW RING VERIFIED"
                        : null;
                circles = opening == null ? Array.Empty<CircleF>() :
                    new[] { new CircleF(new System.Drawing.PointF(
                        (float)opening.X, (float)opening.Y), (float)opening.RadiusPixels) };
            }
            else
            {
                // Keep the existing Hough behavior for machine, board and feeder profiles.
                circles = CvInvoke.HoughCircles(input.Image, HoughModes.Gradient,
                    profile.HoughCirclesDP, profile.HoughCirclesMinDistance * camera.EffectivePixelsPerMM,
                    profile.HoughCirclesParam1, profile.HoughCirclesParam2,
                    Convert.ToInt32(profile.HoughCirclesMinRadius * camera.EffectivePixelsPerMM),
                    Convert.ToInt32(profile.HoughCirclesMaxRadius * camera.EffectivePixelsPerMM));
            }

            var candidates = circles.Where(circle => uniqueFiducial
                ? BoardFiducialImageGeometry.IsCandidate(circle.Center.X, circle.Center.Y, circle.Radius,
                    size.Width, size.Height, search.Center.X, search.Center.Y, search.Radius) &&
                    (!autoAdditional || (feederFiducial && !profile.ApplyMask) || search.WithinRadius(circle))
                : search.WithinRadius(circle)).ToArray();
            if (tapeHole)
                LatestTapeHoleDiagnostic = $"HOUGH {circles.Length} / ROI {candidates.Length}";
            if (uniqueFiducial)
            {
                if (!autoKnownLocation && !feederLandmark)
                {
                    var edges = candidates.Length;
                    // Inner and outer edges of the same plated ring do not
                    // constitute two different fiducials. Retain the outer
                    // circle only when every other edge is tightly concentric.
                    if (candidates.Length > 1)
                    {
                        var outer = candidates.OrderByDescending(c => c.Radius).First();
                        if (candidates.All(c => BoardFiducialImageGeometry.SameRing(
                            outer.Center.X, outer.Center.Y, outer.Radius,
                            c.Center.X, c.Center.Y, c.Radius, camera.EffectivePixelsPerMM)))
                            candidates = new[] { outer };
                    }
                    if (boardFiducial) LatestBoardFiducialDiagnostic = $"HOUGH: {edges} edges / {candidates.Length} targets";
                }
                // No first/nearest candidate wins. Require exactly one
                // eligible physical target and consecutive frames of the same track.
                if (candidates.Length != 1)
                {
                    if (tapeHole)
                        LatestTapeHoleDiagnostic += candidates.Length == 0 ? " / NO TARGET" : " / AMBIGUOUS";
                    _foundCircles.Clear();
                    if (autoAdditional) _autoCircleGate.Reset();
                    return;
                }
                if (autoAdditional &&
                    !_autoCircleGate.ObserveCircle(candidates[0].Center.X, candidates[0].Center.Y,
                        candidates[0].Radius * 2, camera.EffectivePixelsPerMM))
                {
                    if (tapeHole) LatestTapeHoleDiagnostic += " / GEOMETRY RESET";
                    _foundCircles.Clear();
                }
                if (_foundCircles.Any(track => track.Iteration != _iteration - 1) ||
                    (_foundCircles.Count > 0 && _foundCircles.FindPrevious(candidates[0], 10) == null))
                {
                    if (tapeHole) LatestTapeHoleDiagnostic += " / TRACK RESET";
                    _foundCircles.Clear();
                }
            }

            foreach (var circle in candidates)
            {
                // Match by physical center, not fluctuating Hough radius.
                // Otherwise one hole appears as two overlapping tracks for
                // a couple of frames despite Hough minDist working correctly.
                var previous = _foundCircles.FindPrevious(circle,
                    stagingPlateHole || calibrationDisc || autoKnownLocation ? 20 : 10);
                if (previous != null)
                {
                    previous.Iteration = _iteration;
                    previous.Add(circle.Center, circle.Radius);
                    _locatorViewModel.CircleLocated(previous);
                }
                else if (!(stagingPlateHole || calibrationDisc || autoKnownLocation) || _foundCircles.Count == 0)
                {
                    var foundCircle = new MVLocatedCircle(
                        camera.CameraType.Value, center, camera.EffectivePixelsPerMM,
                        profile.ErrorToleranceMM, profile.StabilizationCount,
                        stagingPlateHole || calibrationDisc || autoKnownLocation || uniqueFiducial,
                        positionStabilityToleranceMm: adaptiveNozzle ? 0.20 : uniqueFiducial ? Math.Min(0.10, profile.ErrorToleranceMM) : 0.10);
                    foundCircle.Add(circle.Center, circle.Radius);
                    foundCircle.Iteration = _iteration;
                    _foundCircles.Add(foundCircle);
                    _locatorViewModel.CircleLocated(foundCircle);
                }
            }

            // Adaptive nozzle openings may be only 7-8 pixels across at the
            // calibrated camera scale. A few missed frames must not discard
            // a valid history before the next fresh observation; missing
            // frames NEVER count as successful measurements. Runout resets
            // all histories for each new angular sample.
            var maxMissedFrames = adaptiveNozzle ? 6 : 2;
            var staleRects = FoundCircles.Where(itr =>
                itr.Iteration < _iteration - maxMissedFrames).ToList();
            foreach (var rect in staleRects)
            {
                FoundCircles.Remove(rect);
            }
        }

        private CircleF? FindFeederLandmark(IMVImage<IInputOutputArray> input, MachineCamera camera,
            VisionProfile profile, CircleF search, System.Drawing.Size size, out string diagnostic)
        {
            var dots = new System.Collections.Generic.List<FeederLandmarkGeometry.Dot>();
            var contourCount = 0;
            using (var contours = new VectorOfVectorOfPoint())
            {
                CvInvoke.FindContours(input.Image, contours, null, RetrType.External, ChainApproxMethod.ChainApproxSimple);
                contourCount = contours.Size;
                for (var i=0;i<contours.Size;i++)
                {
                    using (var contour=contours[i])
                    using (var moments=CvInvoke.Moments(contour))
                    {
                        if (moments.M00<12) continue;
                        var bounds=CvInvoke.BoundingRectangle(contour);
                        if (bounds.Left<=0 || bounds.Top<=0 || bounds.Right>=size.Width ||
                            bounds.Bottom>=size.Height || bounds.Height<=0) continue;
                        var aspect=(double)bounds.Width/bounds.Height;
                        var perimeter=CvInvoke.ArcLength(contour,true);
                        if (aspect<0.75 || aspect>1.33 || perimeter<=0 ||
                            4*Math.PI*moments.M00/(perimeter*perimeter)<0.72) continue;
                        dots.Add(new FeederLandmarkGeometry.Dot(moments.M10/moments.M00,
                            moments.M01/moments.M00,Math.Sqrt(moments.M00/Math.PI)));
                    }
                }
            }
            var center=FeederLandmarkGeometry.Find(dots,search.Center.X,search.Center.Y,search.Radius,
                camera.EffectivePixelsPerMM,profile.HoughCirclesMinRadius,profile.HoughCirclesMaxRadius,
                out diagnostic, profile.FeederLandmarkCenterDotDiameterMm,profile.FeederLandmarkSideDotDiameterMm,
                profile.FeederLandmarkCenterToSideSpacingMm);
            diagnostic = $"ROI {search.Radius:F0}px; {contourCount} contours / {dots.Count} round; {diagnostic}";
            return center==null ? (CircleF?)null : new CircleF(
                new System.Drawing.PointF((float)center.X,(float)center.Y),(float)center.Radius);
        }

        private CircleF? FindStagingPlateHole(IMVImage<IInputOutputArray> input, MachineCamera camera,
            VisionProfile profile, CircleF search, LagoVista.Core.Models.Drawing.Point2D<int> frameCenter,
            bool requireCircularity, out string diagnostics, bool presegmentedKnownLocation = false, bool boardFiducial = false)
        {
            var pixelsPerMM = camera.EffectivePixelsPerMM;
            var minimumRadius = profile.HoughCirclesMinRadius * pixelsPerMM;
            var maximumRadius = profile.HoughCirclesMaxRadius * pixelsPerMM;
            if (presegmentedKnownLocation && !boardFiducial)
            {
                minimumRadius = Math.Max(minimumRadius, KnownLocationCylinderCenteringMath.MinimumDiameterMm * pixelsPerMM / 2);
                maximumRadius = Math.Min(maximumRadius, KnownLocationCylinderCenteringMath.MaximumDiameterMm * pixelsPerMM / 2);
            }
            var previous = _foundCircles.FirstOrDefault();
            var expectedX = previous == null ? frameCenter.X : previous.CenterPixels.X;
            var expectedY = previous == null ? frameCenter.Y : previous.CenterPixels.Y;

            using (var smoothed = new Mat())
            using (var binary = new Mat())
            using (var contours = new VectorOfVectorOfPoint())
            {
                // The white-disc boundary is pixel-jagged on actual camera
                // frames. At 12.5 px/mm, even a visually round disc can score
                // below our strict circularity gate with raw Otsu contours.
                // Smooth only CalibrationDisc before Otsu (NOT staging holes,
                // nozzle runout, or any other shape detector). The displayed
                // CalibrationDisc preview uses the identical 5x5 pipeline.
                if (requireCircularity && !presegmentedKnownLocation)
                    CvInvoke.GaussianBlur(input.Image, smoothed,
                        new System.Drawing.Size(5, 5), 0);
                var otsu = presegmentedKnownLocation
                    ? CvInvoke.Threshold(input.Image, binary, 127, 255, ThresholdType.Binary)
                    : requireCircularity
                        ? CvInvoke.Threshold(smoothed, binary, 0, 255,
                            ThresholdType.Binary | ThresholdType.Otsu)
                        : CvInvoke.Threshold(input.Image, binary, 0, 255,
                            ThresholdType.Binary | ThresholdType.Otsu);
                CvInvoke.FindContours(binary, contours, null, RetrType.External,
                    ChainApproxMethod.ChainApproxSimple);

                var sizeAccepted = 0;
                var roundAccepted = 0;
                var aspectAccepted = 0;
                var roiAccepted = 0;
                // Diagnostic only; retain at most four physical-radius matches.
                // A contour may be bright and the right size but have a low
                // roundness score because the dark nozzle occludes its edge.
                var radiusMatchDetails = new System.Collections.Generic.List<string>();
                double nearestOutsideMm = double.MaxValue;
                CircleF? best = null;
                var bestDistanceSquared = double.MaxValue;
                for (var i = 0; i < contours.Size; i++)
                {
                    using (var contour = contours[i])
                    using (var moments = CvInvoke.Moments(contour))
                    {
                        if (moments.M00 <= 0)
                            continue;
                        var radius = Math.Sqrt(moments.M00 / Math.PI);
                        if (radius < minimumRadius || radius > maximumRadius)
                            continue;
                        sizeAccepted++;

                        if (requireCircularity)
                        {
                            var perimeter = CvInvoke.ArcLength(contour, true);
                            var circularity = perimeter > 0
                                ? 4 * Math.PI * moments.M00 / (perimeter * perimeter)
                                : 0;
                            var bounds = CvInvoke.BoundingRectangle(contour);
                            if (presegmentedKnownLocation &&
                                (bounds.Left <= 0 || bounds.Top <= 0 ||
                                 bounds.Right >= binary.Width || bounds.Bottom >= binary.Height))
                                continue;
                            var aspect = bounds.Height > 0
                                ? (double)bounds.Width / bounds.Height : 0;
                            if (radiusMatchDetails.Count < 4)
                            {
                                var cx = moments.M10 / moments.M00;
                                var cy = moments.M01 / moments.M00;
                                var centerDistanceMm = Math.Sqrt(
                                    (cx - search.Center.X) * (cx - search.Center.X) +
                                    (cy - search.Center.Y) * (cy - search.Center.Y)) / pixelsPerMM;
                                radiusMatchDetails.Add(
                                    $"D={2 * radius / pixelsPerMM:F2}mm " +
                                    $"round={circularity:F3} (min .780) " +
                                    $"aspect={aspect:F3} (0.85-1.15) " +
                                    $"center=({cx:F0},{cy:F0})px " +
                                    $"dist={centerDistanceMm:F2}mm");
                            }
                            if (perimeter <= 0 || circularity < 0.78)
                                continue;
                            roundAccepted++;
                            if (aspect < 0.85 || aspect > 1.15)
                                continue;
                            aspectAccepted++;
                        }
                        else
                        {
                            roundAccepted++;
                            aspectAccepted++;
                        }

                        var candidate = new CircleF(
                            new System.Drawing.PointF((float)(moments.M10 / moments.M00),
                                (float)(moments.M01 / moments.M00)), (float)radius);
                        var inside = boardFiducial
                            ? BoardFiducialImageGeometry.IsCandidate(candidate.Center.X, candidate.Center.Y,
                                candidate.Radius, binary.Width, binary.Height,
                                search.Center.X, search.Center.Y, search.Radius)
                            : search.WithinRadius(candidate);
                        if (!inside)
                        {
                            var deltaX = candidate.Center.X - search.Center.X;
                            var deltaY = candidate.Center.Y - search.Center.Y;
                            nearestOutsideMm = Math.Min(nearestOutsideMm,
                                Math.Sqrt(deltaX * deltaX + deltaY * deltaY) / pixelsPerMM);
                            continue;
                        }
                        roiAccepted++;

                        var dx = candidate.Center.X - expectedX;
                        var dy = candidate.Center.Y - expectedY;
                        var distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared < bestDistanceSquared)
                        {
                            bestDistanceSquared = distanceSquared;
                            best = candidate;
                        }
                    }
                }

                var outside = nearestOutsideMm < double.MaxValue
                    ? $"; nearest excluded center {nearestOutsideMm:F1} mm from image center"
                    : String.Empty;
                diagnostics = $"segmentation={(requireCircularity ? "Gaussian5+Otsu" : "Otsu")}; " +
                    $"Otsu={otsu:F0}; bright contours={contours.Size}; " +
                    $"radius-pass={sizeAccepted}, circularity-pass={roundAccepted}, " +
                    $"aspect-pass={aspectAccepted}, search-pass={roiAccepted}; " +
                    $"diameter range {2 * profile.HoughCirclesMinRadius:F1}-" +
                    $"{2 * profile.HoughCirclesMaxRadius:F1} mm, center ROI " +
                    $"{profile.TargetImageRadius:F1} mm, scale {pixelsPerMM:F1} px/mm" +
                    outside +
                    (radiusMatchDetails.Count > 0
                        ? "; size-matched contours: " +
                          String.Join(" | ", radiusMatchDetails)
                        : "; no size-matched contour") +
                    (best.HasValue ? "; centroid accepted" : "; no accepted centroid");
                if (boardFiducial)
                    diagnostics = $"CONTOURS {contours.Size} / SIZE {sizeAccepted} / ROUND {roundAccepted} / TARGETS {roiAccepted}";
                // Never choose the nearest of multiple plausible pilot targets.
                return presegmentedKnownLocation && roiAccepted != 1 ? null : best;
            }
        }

        public MVLocatedCircle FoundCircle { get; private set; }

        public ObservableCollection<MVLocatedCircle> FoundCircles => _foundCircles;

        public void Reset()
        {
            _foundCircles.Clear();
            _autoCircleGate.Reset();
            _autoKnownLocation = false;
            _feederLandmark = false;
            FoundCircle = null;
            LatestNozzleRejection = null;
            LatestBoardFiducialDiagnostic = null;
            LatestTapeHoleDiagnostic = null;
            LatestCalibrationDiscDiagnostic = "No calibration-disc frame processed since reset.";
        }
    }
}
 
