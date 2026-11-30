// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 124360ea49658ba55ce8dde97fef563a8d326e2feb4f1c28d495a669e72273da
// IndexVersion: 2
// --- END CODE INDEX META ---
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Emgu.CV;
using LagoVista.Manufacturing.Models;
using System;
using LagoVista.Core.ViewModels;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Machine;
using LagoVista.PickAndPlace.Interfaces.Services;
using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.App.MachineVision;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;

namespace LagoVista.PickAndPlace.App.Services
{
    internal class ShapeDetectionService : ViewModelBase, IShapeDetectorService<Image<Bgr, byte>>
    {
        IMachineRepo _machineRepo;
    
        IImageHelper<IInputOutputArray> _imageHelper;
        IRectangleDetector<IInputOutputArray> _rectangleDetector;
        ICircleDetector<IInputOutputArray> _circleDetector;
        ICornerDetector<IInputOutputArray> _cornerDetector;
        ILineDetector<IInputOutputArray> _lineDetector;
        FeederBarcodeDetector.Observation _feederBarcode;
        bool? _feederBarcodeVertical;
        private readonly FeederBarcodeTemporalMonitor _feederBarcodeTemporal = new FeederBarcodeTemporalMonitor();
        private readonly NozzleOpeningHeadContext _nozzleOpeningHeadContext =
            new NozzleOpeningHeadContext();
        private double? _activeNozzleExpectedDiameterMm;
        private int? _activeNozzleHeadIndex;
        private readonly KnownLocationAutoThresholdGate _autoThresholdGate = new KnownLocationAutoThresholdGate();
        private readonly AsymmetricPinInspection _pinInspection = new AsymmetricPinInspection();
        private HeldPartPose _latestHeldPartPose;
        public HeldPartPose LatestHeldPartPose => System.Threading.Volatile.Read(ref _latestHeldPartPose);
        private VisionProfile _autoProfile;
        private object _autoGeometry;

        public byte[] LatestFeederBarcodeSignal => _feederBarcode?.Signal;
        private string _latestCalibrationDiscDiagnostic =
            "No calibration-disc frame processed.";
        public string LatestCalibrationDiscDiagnostic => _latestCalibrationDiscDiagnostic;

        public void RegisterVerifiedNozzleOpening(string nozzleIdentity,
            double diameterMm, double pixelsPerMm)
        {
            _nozzleOpeningHeadContext.RegisterVerifiedTune(
                nozzleIdentity, diameterMm, pixelsPerMm);
            _circleDetector.Reset();
        }

        public ShapeDetectionService(IMachineRepo machineRepo,
            IImageHelper<IInputOutputArray> imageHelper, IRectangleDetector<IInputOutputArray> rectLocator,
            ICircleDetector<IInputOutputArray> circleLocator, ICornerDetector<IInputOutputArray> cornerDetector,
            ILineDetector<IInputOutputArray> lineDetector)
        {
            _machineRepo = machineRepo ?? throw new ArgumentNullException(nameof(machineRepo));
            _imageHelper = imageHelper ?? throw new ArgumentNullException(nameof(imageHelper));
            _rectangleDetector = rectLocator ?? throw new ArgumentNullException(nameof(rectLocator));
            _circleDetector = circleLocator ?? throw new ArgumentNullException(nameof(circleLocator));
            _lineDetector = lineDetector ?? throw new ArgumentNullException(nameof(lineDetector));
            _cornerDetector = cornerDetector ?? throw new ArgumentNullException(nameof(cornerDetector));
        }

        private static void DrawFeederCornerLabel(IInputOutputArray image,
            System.Drawing.Size size, string message, int line,
            MCvScalar foreground, bool prominent = false)
        {
            if (String.IsNullOrWhiteSpace(message))
                return;

            // The camera frame is often 1920px wide but is displayed in a
            // roughly 400px window. Proportional text remains legible after
            // WPF scales the image down. Keep a dark stroke for white-image
            // backgrounds, without adding a filled box over the fiducial.
            // Give the first line a little more top clearance after WPF
            // shrinks the 1920px frame into the camera preview. Slightly
            // smaller font and increased line spacing avoid clipping.
            var fontScale = Math.Max(0.72, Math.Min(2.8,
                size.Width / (prominent ? 680.0 : 760.0)));
            var thickness = Math.Max(1, (int)Math.Round(size.Width / 620.0));
            var x = Math.Max(8, (int)Math.Round(size.Width * 0.016));
            var y = Math.Max(34, (int)Math.Round(size.Width * 0.083)) +
                line * Math.Max(25, (int)Math.Round(size.Width * 0.052));
            var position = new Point(x, y);
            CvInvoke.PutText(image, message, position,
                FontFace.HersheySimplex, fontScale, new MCvScalar(0, 0, 0),
                thickness + 4, LineType.AntiAlias);
            CvInvoke.PutText(image, message, position,
                FontFace.HersheySimplex, fontScale, foreground,
                thickness, LineType.AntiAlias);
        }

        private static void DrawPocketLabel(IInputOutputArray image, System.Drawing.Size size,
            string message, int line, MCvScalar foreground)
        {
            if(String.IsNullOrWhiteSpace(message)) return;
            var fontScale=Math.Max(0.42,Math.Min(1.5,size.Width/1450.0));
            var thickness=Math.Max(1,(int)Math.Round(size.Width/1100.0));
            var position=new Point(Math.Max(8,(int)(size.Width*.016)),
                Math.Max(28,(int)(size.Width*.045))+line*Math.Max(19,(int)(size.Width*.028)));
            CvInvoke.PutText(image,message,position,FontFace.HersheySimplex,fontScale,
                new MCvScalar(0,0,0),thickness+2,LineType.AntiAlias);
            CvInvoke.PutText(image,message,position,FontFace.HersheySimplex,fontScale,
                foreground,thickness,LineType.AntiAlias);
        }

        // Held-part inspection only: draw the actual rotated vertices with
        // a single-pixel line so the overlay doesn't obscure small terminals.
        private static void DrawHeldPartOverlay(IInputOutputArray image, Size size,
            MVLocatedRectangle part, double scale, System.Drawing.Color color)
        {
            var rect = part.RotatedRect;
            var vertices = rect.GetVertices();
            var ink = new Bgr(color).MCvScalar;
            for (int j = 0; j < vertices.Length; j++)
                CvInvoke.Line(image, Point.Round(vertices[j]), Point.Round(vertices[(j + 1) % vertices.Length]),
                    ink, 1, LineType.AntiAlias);

            if (!double.IsFinite(scale) || scale <= 0) return;
            var label = $"{Math.Max(rect.Size.Width, rect.Size.Height) / scale:F2} x {Math.Min(rect.Size.Width, rect.Size.Height) / scale:F2} mm";
            if (part.IsHeldPreview) label += " (hold)";
            var font = Math.Max(0.38, Math.Min(0.85, size.Width / 1800.0));
            const int thickness = 1;
            var gap = Math.Max(7, size.Width / 120);
            var baseline = 0;
            var extent = CvInvoke.GetTextSize(label, FontFace.HersheySimplex, font, thickness, ref baseline);
            var right = (int)Math.Ceiling(vertices.Max(p => p.X));
            var left = (int)Math.Floor(vertices.Min(p => p.X));
            var top = (int)Math.Floor(vertices.Min(p => p.Y));
            var bottom = (int)Math.Ceiling(vertices.Max(p => p.Y));
            var x = right + gap;
            var y = top + extent.Height;
            if (x + extent.Width + gap >= size.Width)
            {
                x = left - extent.Width - gap;
                if (x < gap)
                {
                    x = (int)rect.Center.X - extent.Width / 2;
                    y = bottom + gap + extent.Height;
                    if (y + baseline + gap >= size.Height) y = top - gap;
                }
            }
            x = Math.Max(2, Math.Min(x, size.Width - extent.Width - 2));
            y = Math.Max(extent.Height + 2, Math.Min(y, size.Height - baseline - 2));
            var at = new Point(x, y);
            CvInvoke.PutText(image, label, at, FontFace.HersheySimplex, font,
                new MCvScalar(0, 0, 0), thickness + 2, LineType.AntiAlias);
            CvInvoke.PutText(image, label, at, FontFace.HersheySimplex, font,
                ink, thickness, LineType.AntiAlias);
        }

        private void RenderOutput(IMVImage<IInputOutputArray> img, MachineCamera camera, System.Drawing.Size size)
        {
            // During final stationary disc proof, the WPF overlay is the only
            // source of the acceptance outline and crosshair. The detector
            // still runs on every frame; only these raw annotations are hidden.
            if (camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_CalibrationDisc &&
                camera.CurrentVisionProfile.HideCalibrationDiscCandidateOverlay)
                return;
            if (camera.CurrentVisionProfile.ShowCrossHairs) _imageHelper.DrawCrossHairs(img, camera, size);
            if (camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_FeederBarcode)
            {
                // Barcode decoding is separate from Feeder Origin corner alignment.
                // Only show the fixed sampling band and measured barcode runs.
                FeederBarcodeDetector.Draw(img.Image, _feederBarcode, size, _feederBarcodeVertical);
                return;
            }
            if (camera.CurrentVisionProfile.Show200PixelSquare) _imageHelper.ShowCalibrationSquare(img, size);

            if (camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_FeederOrigin)
            {
                var corner = _cornerDetector.FoundCorners.FirstOrDefault();
                if (corner?.Position != null)
                {
                    // Draw exactly the two line segments accepted by
                    // FeederWhiteCornerFinder. Their extrapolated intersection
                    // is the orange/green crosshair; the physical cut tip may
                    // be slightly rounded and need not contain a white pixel.
                    if (corner.TopEdgeStart != null && corner.TopEdgeEnd != null)
                    {
                        CvInvoke.Line(img.Image,
                            new Point((int)Math.Round(corner.TopEdgeStart.X),
                                (int)Math.Round(corner.TopEdgeStart.Y)),
                            new Point((int)Math.Round(corner.TopEdgeEnd.X),
                                (int)Math.Round(corner.TopEdgeEnd.Y)),
                            new MCvScalar(255, 230, 0), 2);
                    }
                    if (corner.LeftEdgeStart != null && corner.LeftEdgeEnd != null)
                    {
                        CvInvoke.Line(img.Image,
                            new Point((int)Math.Round(corner.LeftEdgeStart.X),
                                (int)Math.Round(corner.LeftEdgeStart.Y)),
                            new Point((int)Math.Round(corner.LeftEdgeEnd.X),
                                (int)Math.Round(corner.LeftEdgeEnd.Y)),
                            new MCvScalar(255, 0, 255), 2);
                    }

                    var point = new Point((int)Math.Round(corner.Position.X),
                        (int)Math.Round(corner.Position.Y));
                    // A stable corner is not necessarily centered. Only the
                    // profile's existing Centered check earns a green marker.
                    // Amber means locked but the operator must still jog.
                    var color = corner.Centered
                        ? new MCvScalar(0, 255, 0)
                        : corner.PositionStable
                            ? new MCvScalar(0, 255, 255)
                            : new MCvScalar(0, 180, 255);
                    CvInvoke.Circle(img.Image, point, 12, color, 2);
                    CvInvoke.Line(img.Image, new Point(point.X - 18, point.Y),
                        new Point(point.X + 18, point.Y), color, 1);
                    CvInvoke.Line(img.Image, new Point(point.X, point.Y - 18),
                        new Point(point.X, point.Y + 18), color, 1);
                    // The 1920px position-camera image is displayed much
                    // smaller in WPF. The old fixed font scales (0.42-0.49)
                    // became practically unreadable. Draw fewer, large lines
                    // sized to the source frame and put them at the top-left
                    // away from the camera Play controls at the bottom.
                    // State comes from the detector's existing per-profile
                    // centering tolerance; no second threshold or gate.
                    var headline = corner.Centered
                        ? $"CORNER CENTERED ({point.X},{point.Y})"
                        : corner.PositionStable
                            ? "CORNER LOCKED - JOG TO CENTER"
                            : $"CORNER ACQUIRING ({point.X},{point.Y})";
                    var offsets = corner.OffsetMM;
                    var measurements = $"X {offsets.X:+0.00;-0.00;0.00}  " +
                        $"Y {offsets.Y:+0.00;-0.00;0.00} mm";
                    var scale = $"CAMERA SCALE {corner.PixelsPerMm:F1} px/mm";
                    DrawFeederCornerLabel(img.Image, size, headline, 0, color, true);
                    DrawFeederCornerLabel(img.Image, size, measurements, 1, color);
                    DrawFeederCornerLabel(img.Image, size, scale, 2, color);
                    DrawFeederCornerLabel(img.Image, size, corner.EdgeSummary, 3, color);
                }
                else
                {
                    var detail = _cornerDetector.LatestStatus ?? String.Empty;
                    var ambiguous = detail.StartsWith("WHITE CORNER AMBIGUOUS",
                        StringComparison.Ordinal);
                    var warning = new MCvScalar(0, 180, 255);
                    DrawFeederCornerLabel(img.Image, size,
                        ambiguous ? "MULTIPLE CORNERS" : "CORNER NOT FOUND",
                        0, warning, true);
                    DrawFeederCornerLabel(img.Image, size,
                        ambiguous ? "REDUCE SEARCH RADIUS" : "CHECK THRESHOLD / RADIUS",
                        1, warning);
                }
                return;
            }

            if (camera.CurrentVisionProfile.FindLines)
            {
                foreach (var line in _lineDetector.FoundLines)
                {
                    CvInvoke.Line(img.Image,
                        new Point((int)Math.Round(line.Start.X), (int)Math.Round(line.Start.Y)),
                        new Point((int)Math.Round(line.End.X), (int)Math.Round(line.End.Y)),
                        new MCvScalar(0, 255, 0), 2);
                }
            }

            var stagingHole = camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_StagingPlateHole;
            var circles = _circleDetector.FoundCircles.ToList();
            foreach (var foundCircle in circles)
            {
                if (stagingHole)
                {
                    // Preserve the staging-hole rendering and its guided calibration display.
                    _imageHelper.Circle(img, camera.CurrentVisionProfile.ZoomLevel, foundCircle, size);
                    DrawStagingHoleOutline(img, foundCircle);
                }
                else if (camera.CurrentVisionProfile.FindCircles)
                {
                    // Keep the observed nozzle visible instead of drawing full-frame
                    // candidate crosshairs and labels through its concentric features.
                    DrawCircleCandidateMarker(img, foundCircle,
                        camera.CurrentVisionProfile.Key != VisionProfile.VisionProfile_CalibrationDisc);
                }
            }
            if (stagingHole && camera.CurrentVisionProfile.FindCircles)
                DrawStagingHoleMeasurements(img, camera, size);
            else if (camera.CurrentVisionProfile.FindCircles &&
                camera.CurrentVisionProfile.Key != VisionProfile.VisionProfile_FeederLandmark)
            {
                // Render all candidate measurements at a fixed top position.
                // Draw text after candidate markers so no crosshair covers it.
                for (var index = 0; index < circles.Count; index++)
                    DrawCircleCandidateAnnotation(img, camera, circles[index], size, index + 1);
            }

            // A failed nozzle acquisition must still tell the operator which
            // calibration is actually active. No measurements are drawn near
            // the opening itself. This is diagnostic UI only, not input.
            var activeProfile = camera.CurrentVisionProfile;
            var nozzleProfile = activeProfile.Key == VisionProfile.VisionProfile_Nozzle ||
                                activeProfile.Key == VisionProfile.VisionProfile_NozzleCalibration;
            if (nozzleProfile && circles.Count == 0 && size.Width >= 260)
            {
                var scale = camera.EffectivePixelsPerMM;
                var source = activeProfile.PixelsPerMM.HasValue ? "PROFILE" : "CAMERA";
                var enabled = activeProfile.PerformShapeDetection && activeProfile.FindCircles;
                var state = !enabled ? "DETECTION OFF" :
                    activeProfile.UseAdaptiveDarkOpening ? "NO OPENING LOCK" : "NO HOUGH CIRCLE";
                var expected = _activeNozzleExpectedDiameterMm ??
                    DarkOpeningScaleGuard.EffectiveExpectedDiameterMm(
                        activeProfile.ExpectedDarkOpeningDiameterMm,
                        activeProfile.DarkOpeningTunedPixelsPerMM, scale);
                var headLabel = _activeNozzleHeadIndex.HasValue
                    ? $"HEAD {_activeNozzleHeadIndex.Value}" : "NO HEAD";
                var mode = expected > 0
                    ? $"{headLabel} DIA {expected:F2} MM"
                    : $"{headLabel} DIA REACQUIRE";
                var acquisitionPx = activeProfile.UseAdaptiveDarkOpening
                    ? DarkCircularOpeningLocator.EffectiveAcquisitionRadiusPixels(
                        size.Width, size.Height, scale, activeProfile.TargetImageRadius)
                    : activeProfile.TargetImageRadius * scale;
                DrawOutlinedCircleText(img.Image,
                    $"{state}  {scale:F1} PX/MM ({source})",
                    new Point(10, 22), 0.46, 1, new MCvScalar(0, 255, 255));
                DrawOutlinedCircleText(img.Image,
                    $"ROI {acquisitionPx:F0} PX  BASE {activeProfile.TargetImageRadius:F1} MM  {mode}",
                    new Point(10, 43), 0.43, 1, new MCvScalar(0, 255, 255));
                // These counts come from raw grayscale candidates, not the
                // thresholded display. Diagnostic-only: never influences lock.
                if (activeProfile.UseAdaptiveDarkOpening &&
                    !String.IsNullOrWhiteSpace(_circleDetector.LatestNozzleRejection))
                    DrawOutlinedCircleText(img.Image,
                        _circleDetector.LatestNozzleRejection,
                        new Point(10, 64), 0.36, 1, new MCvScalar(0, 255, 255));
            }

            if (camera.CurrentVisionProfile.LocateByPads)
            {
                foreach(var rect in _rectangleDetector.FoundRectangles)
                {
                    _imageHelper.DrawRect(img, camera.CurrentVisionProfile.ZoomLevel, rect,
                        rect.Centered ? System.Drawing.Color.Lime : System.Drawing.Color.Red);
                }
            }
            else
            {
                var rect = _rectangleDetector.FoundRectangles.OrderByDescending(rect => rect.FoundCount).FirstOrDefault();
                if (rect != null)
                {
                    _imageHelper.DrawRect(img, camera.CurrentVisionProfile.ZoomLevel, rect,
                        rect.Centered ? System.Drawing.Color.Lime : System.Drawing.Color.Red);
                }
             
            }
        }

        // Diagnostic annotations are applied only to the displayed staging-hole image.
        // They do not affect the input used by the circle detector or its calibration result.
        private static void DrawStagingHoleOutline(IMVImage<IInputOutputArray> image, MVLocatedCircle circle)
        {
            var center = new Point((int)Math.Round(circle.CenterPixels.X), (int)Math.Round(circle.CenterPixels.Y));
            var radius = Math.Max(1, (int)Math.Round(circle.RadiusPixels));
            var color = circle.Centered ? new MCvScalar(0, 255, 0)
                      : circle.PositionStable ? new MCvScalar(0, 255, 255)
                      : new MCvScalar(0, 0, 255);

            CvInvoke.Circle(image.Image, center, radius, color, 2, LineType.AntiAlias);
        }

        // Non-staging circle profiles draw only the candidate outline and a short
        // center marker. No candidate line spans the entire frame.
        private static void DrawCircleCandidateMarker(
            IMVImage<IInputOutputArray> image, MVLocatedCircle circle,
            bool permitImageCenteredGreen)
        {
            var center = new Point((int)Math.Round(circle.CenterPixels.X), (int)Math.Round(circle.CenterPixels.Y));
            var radius = Math.Max(1, (int)Math.Round(circle.RadiusPixels));
            // The calibration disc may be centered in the IMAGE yet still be
            // off-center relative to the NOZZLE. Only the saved-offset third
            // pickup overlay may turn that disc green.
            var color = permitImageCenteredGreen && circle.Centered
                ? new MCvScalar(0, 255, 0)
                : new MCvScalar(0, 255, 255);

            CvInvoke.Circle(image.Image, center, radius, color, 2, LineType.AntiAlias);
            var cross = Math.Max(5, Math.Min(12, radius / 4));
            CvInvoke.Line(image.Image, new Point(center.X - cross, center.Y),
                new Point(center.X + cross, center.Y), color, 2, LineType.AntiAlias);
            CvInvoke.Line(image.Image, new Point(center.X, center.Y - cross),
                new Point(center.X, center.Y + cross), color, 2, LineType.AntiAlias);
        }

        // Keep the diagnostics at the top of the camera preview, away from the
        // centered nozzle. Multiple tracked circles get distinct rows. The
        // existing diagnostics list below the video remains available as well.
        private static void DrawCircleCandidateAnnotation(
            IMVImage<IInputOutputArray> image, MachineCamera camera,
            MVLocatedCircle circle, Size size, int number)
        {
            if (camera.EffectivePixelsPerMM <= 0 || size.Width < 260 || size.Height < 90)
                return;

            var fontScale = Math.Max(0.5, Math.Min(2.2, size.Width / 1000.0));
            var thickness = Math.Max(1, (int)Math.Round(fontScale));
            var lineHeight = Math.Max(20, (int)Math.Round(27 * fontScale));
            var rowHeight = lineHeight * 2 + 10;
            var firstBaseline = 8 + (number - 1) * rowHeight + lineHeight;
            // Cap annotations to the top third of the preview. Additional
            // candidates still appear in the existing diagnostic list.
            if (firstBaseline + lineHeight > size.Height / 3)
                return;

            var scale = camera.EffectivePixelsPerMM;
            var offsetX = circle.OffsetPixels.X / scale;
            var offsetY = -circle.OffsetPixels.Y / scale;
            var diameter = circle.RadiusPixels * 2 / scale;
            var disc = camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_CalibrationDisc;
            var status = !circle.Stabilized ? "TRACKING"
                       : !disc && circle.Centered ? "CENTERED"
                       : circle.PositionStable ? "STABLE" : "DETECTED";
            var color = !disc && circle.Centered ? new MCvScalar(0, 255, 0)
                                                : new MCvScalar(0, 255, 255);
            var first = $"#{number} {status}  X {offsetX:+0.00;-0.00;0.00}  Y {offsetY:+0.00;-0.00;0.00} mm";
            var jitter = circle.PositionSpreadMM.HasValue
                ? $"{circle.PositionSpreadMM.Value:0.00} mm" : "--";
            var second = $"D {diameter:0.00} mm   JIT {jitter}   N={circle.FoundCount}";

            // Black stroke keeps colored text legible on both grayscale and
            // thresholded images without a solid box obscuring the camera.
            DrawOutlinedCircleText(image.Image, first, new Point(12, firstBaseline),
                fontScale, thickness, color);
            DrawOutlinedCircleText(image.Image, second, new Point(12, firstBaseline + lineHeight),
                fontScale, thickness, color);
        }

        private static void DrawOutlinedCircleText(IInputOutputArray image, string text,
            Point position, double fontScale, int thickness, MCvScalar color)
        {
            CvInvoke.PutText(image, text, position, FontFace.HersheySimplex,
                fontScale, new MCvScalar(0, 0, 0), thickness + 4, LineType.AntiAlias);
            CvInvoke.PutText(image, text, position, FontFace.HersheySimplex,
                fontScale, color, thickness, LineType.AntiAlias);
        }

        private void DrawStagingHoleMeasurements(IMVImage<IInputOutputArray> image, MachineCamera camera, Size size)
        {
            var tracked = _circleDetector.FoundCircles
                .OrderBy(circle => circle.OffsetPixels.X * circle.OffsetPixels.X +
                                   circle.OffsetPixels.Y * circle.OffsetPixels.Y)
                .FirstOrDefault();

            var status = tracked == null ? "NO HOLE DETECTED"
                       : tracked.Centered ? "CENTERED"
                       : tracked.PositionStable ? "STABLE - CORRECTION NEEDED"
                       : "TRACKING";

            // Keep the text readable on both the raw and thresholded camera views.
            var width = Math.Min(size.Width - 8, 460);
            if (width <= 0 || size.Height < 48)
                return;

            CvInvoke.Rectangle(image.Image, new Rectangle(4, 4, width, 44),
                new MCvScalar(0, 0, 0), -1);

            string measurement;
            if (tracked != null && camera.EffectivePixelsPerMM > 0)
            {
                var scale = camera.EffectivePixelsPerMM;
                // Match the sign convention used by MVLocatedCircle.OffsetMM.
                var offsetX = tracked.OffsetPixels.X / scale;
                var offsetY = -tracked.OffsetPixels.Y / scale;
                var diameter = tracked.RadiusPixels * 2 / scale;
                measurement = $"X {offsetX:+0.00;-0.00;0.00}  Y {offsetY:+0.00;-0.00;0.00} mm  D {diameter:0.00} mm";
            }
            else
                measurement = "Offset / diameter unavailable";

            CvInvoke.PutText(image.Image, status, new Point(10, 20),
                FontFace.HersheySimplex, 0.43, new MCvScalar(255, 255, 255), 1, LineType.AntiAlias);
            CvInvoke.PutText(image.Image, measurement, new Point(10, 40),
                FontFace.HersheySimplex, 0.42, new MCvScalar(255, 255, 255), 1, LineType.AntiAlias);
        }

        private void FindShapes(IMVImage<IInputOutputArray> input, IInputOutputArray output,
            MachineCamera camera, System.Drawing.Size size, double? expectedOpeningDiameterOverrideMm, ComponentRectangleExpectation componentExpectation, bool skipRectangles = false)
        {
            if (!_machineRepo.CurrentMachine.Busy)
            {
                if (camera.CurrentVisionProfile.FindCircles)
                {
                    _circleDetector.FindCircles(input, camera, size, expectedOpeningDiameterOverrideMm);
                    if (camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_CalibrationDisc)
                        _latestCalibrationDiscDiagnostic = _circleDetector.LatestCalibrationDiscDiagnostic;
                }
                else
                {
                    _circleDetector.Reset();
                    if (camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_CalibrationDisc)
                        _latestCalibrationDiscDiagnostic = "Circle detection disabled in active profile.";
                }
                if (camera.CurrentVisionProfile.FindCorners) _cornerDetector.FindCorners(input, camera, size); else _cornerDetector.Reset();
                if (!skipRectangles)
                {
                    if (camera.CurrentVisionProfile.FindRectangles) _rectangleDetector.FindRectangles(input, camera, size, componentExpectation);
                    else _rectangleDetector.Reset();
                }
                if (camera.CurrentVisionProfile.FindLines) _lineDetector.FindLines(input, camera, size); else _lineDetector.Reset();
                //if(camera.CurrentVisionProfile.FindLines) _line
            }
            else
            {
                if (componentExpectation != null) _rectangleDetector.Reset();
                if (camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_CalibrationDisc)
                    _latestCalibrationDiscDiagnostic = "Detector paused: machine Busy.";
            //    _cornerDetector.Reset();
            //    _circleDetector.Reset();
            //    _rectangleDetector.Reset();
            //    _lineDetector.Reset();
            //
            }
        }

        public Image<Bgr, byte> PerformShapeDetection(IMVImage<Image<Bgr, byte>> source, MachineCamera camera, Size size, bool? feederBarcodeVertical = null, ComponentRectangleExpectation componentExpectation = null)
        {
            if (source == null || source.Image == null)
            {
                return null;
            }

            System.Threading.Volatile.Write(ref _latestHeldPartPose, null);
            var img = source.Image;
            _feederBarcodeVertical = feederBarcodeVertical;
            var feederBarcodeMode = camera.CurrentVisionProfile.Key ==
                VisionProfile.VisionProfile_FeederBarcode;
            var adaptiveNozzle = camera.CurrentVisionProfile.UseAdaptiveDarkOpening &&
                (camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_Nozzle ||
                 camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_NozzleCalibration);

            // The camera's saved Nozzle profile is shared across both installed
            // heads. Never enforce Head 1's diameter against Head 2 on selection.
            // A new head acquires without an expected diameter until fresh tuning
            // associates a dimension with that nozzle in this session.
            double? expectedOpeningDiameterOverrideMm = null;
            _activeNozzleExpectedDiameterMm = null;
            _activeNozzleHeadIndex = null;
            if (adaptiveNozzle && camera.CameraType?.Value == CameraTypes.PartInspection)
            {
                var head = _machineRepo.CurrentMachine?.CurrentMachineToolHead;
                var nozzleId = head?.CurrentNozzle == null ? null
                    : Convert.ToString(head.CurrentNozzle.Id);
                var identity = String.IsNullOrWhiteSpace(nozzleId) ? null
                    : $"{head.HeadIndex}:{nozzleId}";
                var effectiveDiameter = _nozzleOpeningHeadContext.Resolve(
                    identity, camera.CurrentVisionProfile,
                    camera.EffectivePixelsPerMM, out var headChanged);
                if (headChanged)
                    _circleDetector.Reset();
                expectedOpeningDiameterOverrideMm = effectiveDiameter;
                _activeNozzleExpectedDiameterMm = effectiveDiameter;
                _activeNozzleHeadIndex = head?.HeadIndex;
            }

            try
            {
                using (var rotated = new Image<Bgr, byte>(size))
                {
                    if (camera.MirrorXAxis)
                    {
                        CvInvoke.Flip(img, rotated, FlipType.Horizontal);
                        img = rotated;
                    }

                    if (camera.MirrorYAxis)
                    {
                        CvInvoke.Flip(img, rotated, FlipType.Vertical);
                        img = rotated;
                    }

                    var raw = img;
                    var profile = camera.CurrentVisionProfile;
                    var partInTape = camera.CameraType?.Value == CameraTypes.Position &&
                        (profile.Key == VisionProfile.VisionProfile_PartInBlackTape ||
                         profile.Key == VisionProfile.VisionProfile_PartInWhiteTape ||
                         profile.Key == VisionProfile.VisionProfile_PartInClearTape);
                    var heldPartPreview = camera.CameraType?.Value == CameraTypes.PartInspection &&
                        componentExpectation != null && !componentExpectation.IsPocket;
                    if (!partInTape && !heldPartPreview) componentExpectation = null;
                    // Some circle/ROI profiles have a dedicated photometric and geometry gate.
                    // This is a detector-routing choice, not a restriction on AutoThreshold.
                    var dedicatedCircleAutoThreshold = camera.CameraType?.Value == CameraTypes.Position &&
                        CircleAutoThresholdProfiles.UsesDedicatedCirclePipeline(profile.Key) && profile.AutoThreshold;
                    if (camera.CameraType?.Value == CameraTypes.Position &&
                        profile.Key == VisionProfile.VisionProfile_FeederLandmark)
                        return PerformFeederLandmark(img, camera, size);
                    if (dedicatedCircleAutoThreshold)
                        return PerformKnownLocationAutoThreshold(img, camera, size);
                    if (_autoProfile != null)
                    {
                        _autoProfile = null;
                        _autoThresholdGate.Reset();
                        _circleDetector.Reset();
                    }

                    // The adaptive nozzle detector must see the REAL camera
                    // pixels, before any profile mask/threshold/inversion.
                    // With a newly calibrated px/mm value, the old circular
                    // mask can otherwise clip the off-center nozzle completely.
                    // Preserve all legacy display processing and other detectors.
                    using (var unmaskedNozzleGray = adaptiveNozzle
                        ? img.Convert<Gray, byte>() : null)
                    using (var masked = new Image<Bgr, byte>(size))
                    {

                        // The circular mask used for holes can truncate a long
                        // feeder barcode. Leave the entire camera image available
                        // to the independent rectangular barcode sampler.
                        if (camera.CurrentVisionProfile.ApplyMask && !feederBarcodeMode &&
                            camera.CurrentVisionProfile.Key != VisionProfile.VisionProfile_BoardFiducial)
                        {
                            using (var mask = new Image<Gray, byte>(size))
                            {
                                var isStagingHole = camera.CurrentVisionProfile.Key ==
                                    VisionProfile.VisionProfile_StagingPlateHole;
                                var searchCenter = isStagingHole
                                    ? StagingHoleSearchRegion.Center(size.Width, size.Height,
                                        camera.EffectivePixelsPerMM,
                                        camera.CurrentVisionProfile.StagingSearchOffsetXmm,
                                        camera.CurrentVisionProfile.StagingSearchOffsetYmm)
                                    : new LagoVista.Core.Models.Drawing.Point2D<double>(
                                        size.Width / 2, size.Height / 2);
                                CvInvoke.Circle(mask, new System.Drawing.Point(
                                        (int)Math.Round(searchCenter.X),
                                        (int)Math.Round(searchCenter.Y)),
                                Convert.ToInt32(camera.CurrentVisionProfile.TargetImageRadius * camera.EffectivePixelsPerMM),
                                 new Bgr(System.Drawing.Color.White).MCvScalar,
                                    -1, LineType.AntiAlias);
                                CvInvoke.BitwiseAnd(img, img, masked, mask);
                                raw = masked;
                            }
                        }

                        using (var gray = raw.Convert<Gray, byte>())
                        using (var blurredGray = new Image<Gray, byte>(gray.Size))
                        using (var thresholdGray = new Image<Gray, byte>(gray.Size))
                        using (var inverted = new Image<Gray, byte>(gray.Size))
                        using (var invertedMasked = new Image<Gray, byte>(gray.Size))
                        {
                            var input = gray;

                            if (camera.CurrentVisionProfile.Invert)
                            {
                                CvInvoke.BitwiseNot(input, inverted);
                                input = inverted;
                            }

                            var thresholdSource = input;
                            var autoPocket = partInTape && componentExpectation?.IsPocket == true &&
                                profile.AutoThreshold && profile.PerformShapeDetection && profile.FindRectangles;
                            double? effectiveThreshold = null;
                            if (camera.CurrentVisionProfile.ApplyThreshold || profile.AutoThreshold)
                            {
                                // Otsu is a generic preprocessing option. It does not enable
                                // circles or rectangles; each profile's existing detector toggles
                                // and any dedicated raw-image detector remain authoritative.
                                var auto = profile.AutoThreshold;
                                effectiveThreshold = CvInvoke.Threshold(input, thresholdGray,
                                    auto ? 0 : profile.PrimaryThreshold / 100.0 * 255, 255,
                                    auto ? ThresholdType.Binary | ThresholdType.Otsu : ThresholdType.Binary);
                                input = thresholdGray;
                            }

                            if (camera.CurrentVisionProfile.UseBlurredImage)
                            {
                                if (camera.CurrentVisionProfile.GausianKernellSize == 0)
                                    camera.CurrentVisionProfile.GausianKernellSize = 1;
                                if (camera.CurrentVisionProfile.GausianKernellSize % 2 == 0)
                                    camera.CurrentVisionProfile.GausianKernellSize = camera.CurrentVisionProfile.GausianKernellSize - 1;

                                CvInvoke.GaussianBlur(input, blurredGray, new Size(camera.CurrentVisionProfile.GausianKernellSize,camera.CurrentVisionProfile.GausianKernellSize), camera.CurrentVisionProfile.GaussianSigma);
                                input = blurredGray;
                            }

                            // ApplyMask runs before Invert above. Inverting also turns the
                            // masked-out (black) exterior white, which causes external-contour
                            // detection to select the mask background instead of the hole.
                            // Restore a black exterior after all image processing, without
                            // changing the proven centroid detector or the mask-off path.
                            if (camera.CurrentVisionProfile.ApplyMask && camera.CurrentVisionProfile.Invert && !feederBarcodeMode &&
                                camera.CurrentVisionProfile.Key != VisionProfile.VisionProfile_BoardFiducial)
                            {
                                using (var finalMask = new Image<Gray, byte>(size))
                                {
                                    var isStagingHole = camera.CurrentVisionProfile.Key ==
                                        VisionProfile.VisionProfile_StagingPlateHole;
                                    var searchCenter = isStagingHole
                                        ? StagingHoleSearchRegion.Center(size.Width, size.Height,
                                            camera.EffectivePixelsPerMM,
                                            camera.CurrentVisionProfile.StagingSearchOffsetXmm,
                                            camera.CurrentVisionProfile.StagingSearchOffsetYmm)
                                        : new LagoVista.Core.Models.Drawing.Point2D<double>(
                                            size.Width / 2, size.Height / 2);
                                    CvInvoke.Circle(finalMask, new Point(
                                        (int)Math.Round(searchCenter.X),
                                        (int)Math.Round(searchCenter.Y)),
                                        Convert.ToInt32(camera.CurrentVisionProfile.TargetImageRadius * camera.EffectivePixelsPerMM),
                                        new MCvScalar(255), -1, LineType.AntiAlias);
                                    CvInvoke.BitwiseAnd(input, input, invertedMasked, finalMask);
                                    input = invertedMasked;
                                }
                            }

                            // Prototype feeder-marker measurements use raw grayscale so
                            // profile invert/mask settings do not reverse the black-on-white bars.
                            _feederBarcode = feederBarcodeMode
                                ? FeederBarcodeDetector.FindBars(gray, camera.EffectivePixelsPerMM,
                                    camera.CurrentVisionProfile.ApplyThreshold
                                        ? (byte)Math.Round(camera.CurrentVisionProfile.PrimaryThreshold / 100.0 * 255)
                                        : (byte)128,
                                    feederBarcodeVertical, _feederBarcodeTemporal)
                                : null;

                            // Only the supervised held-part SOT23 strategies use pin geometry.
                            // All other shapes, feeder pipelines and placement callbacks are unchanged.
                            if (heldPartPreview && componentExpectation.AsymmetricPinCount > 0 &&
                                profile.PerformShapeDetection)
                            {
                                using (var pinBinary = new Image<Gray,byte>(size))
                                using (var display = img.Clone())
                                {
                                    if (profile.ApplyThreshold || profile.AutoThreshold)
                                        CvInvoke.Threshold(input,pinBinary,127,255,ThresholdType.Binary);
                                    else
                                        CvInvoke.Threshold(input,pinBinary,profile.PrimaryThreshold/100.0*255,255,ThresholdType.Binary);
                                    var scale=camera.EffectivePixelsPerMM;
                                    var pose=_pinInspection.Observe(pinBinary,scale,profile.TargetImageRadius,
                                        componentExpectation,profile.StabilizationCount,_machineRepo.CurrentMachine.Busy,out var diagnostic);
                                    if (pose != null && _pinInspection.Stable(profile.StabilizationCount))
                                        System.Threading.Volatile.Write(ref _latestHeldPartPose,
                                            new HeldPartPose(componentExpectation,pose.X,pose.Y,pose.Angle,DateTimeOffset.UtcNow));
                                    if (!profile.ShowOriginalImage)
                                        CvInvoke.CvtColor(pinBinary,display,ColorConversion.Gray2Bgr);
                                    if(profile.ShowCrossHairs)
                                        _imageHelper.DrawCrossHairs(new MVImage<IInputOutputArray>(display),camera,size);
                                    DrawPocketLabel(display,size,$"SOT23-{componentExpectation.AsymmetricPinCount} | PIN PATTERN | IMAGE REFERENCE",0,new MCvScalar(255,255,255));
                                    DrawPocketLabel(display,size,diagnostic,1,new MCvScalar(0,255,255));
                                    if(pose!=null)
                                    {
                                        var ink=_pinInspection.Stable(profile.StabilizationCount) ? new MCvScalar(0,255,0) : new MCvScalar(0,255,255);
                                        Point Pixel(double x,double y) => new Point((int)Math.Round(size.Width/2.0+x*scale),(int)Math.Round(size.Height/2.0+y*scale));
                                        foreach(var pin in pose.Pins)
                                            CvInvoke.Circle(display,Pixel(pin.X,pin.Y),Math.Max(3,(int)Math.Round(scale*0.23)),ink,1,LineType.AntiAlias);
                                        var center=Pixel(pose.X,pose.Y);
                                        var rad=pose.Angle*Math.PI/180;
                                        var tip=Pixel(pose.X+Math.Cos(rad)*pose.Across*0.85,pose.Y+Math.Sin(rad)*pose.Across*0.85);
                                        CvInvoke.Line(display,new Point(center.X-5,center.Y),new Point(center.X+5,center.Y),ink,1,LineType.AntiAlias);
                                        CvInvoke.Line(display,new Point(center.X,center.Y-5),new Point(center.X,center.Y+5),ink,1,LineType.AntiAlias);
                                        CvInvoke.Line(display,center,tip,ink,1,LineType.AntiAlias);
                                        CvInvoke.Circle(display,tip,3,ink,-1,LineType.AntiAlias);
                                        DrawPocketLabel(display,size,$"IMAGE DX {pose.X:+0.000;-0.000;0.000} DY {pose.Y:+0.000;-0.000;0.000} mm",2,ink);
                                        DrawPocketLabel(display,size,$"DIRECTION {pose.Angle:F1} deg (2-pin to {componentExpectation.AsymmetricPinCount-2}-pin side)",3,ink);
                                        DrawPocketLabel(display,size,$"PIN CENTERS {pose.Span:F2} x {pose.Across:F2} mm",4,ink);
                                    }
                                    return display.Clone();
                                }
                            }
                            _pinInspection.Reset();
                            var output = camera.CurrentVisionProfile.ShowOriginalImage ? raw : (IInputOutputArray)input;

                            if (camera.CurrentVisionProfile.PerformShapeDetection && !feederBarcodeMode)
                            {
                                // The white cut edge must be measured against
                                // actual black/white pixels. Do not pass the
                                // feeder-origin profile's inverted/blurred/masked
                                // display image to the corner detector.
                                // A white calibration disc must be segmented
                                // from original grayscale, regardless of the
                                // selected profile's display threshold or mask.
                                var shapeInput = adaptiveNozzle
                                    ? (IInputOutputArray)unmaskedNozzleGray
                                    : camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_FeederOrigin ||
                                      camera.CurrentVisionProfile.Key == VisionProfile.VisionProfile_CalibrationDisc
                                        ? (IInputOutputArray)gray
                                        : input;
                                FindShapes(new MVImage<IInputOutputArray>(shapeInput),
                                    output, camera, size, expectedOpeningDiameterOverrideMm, componentExpectation, autoPocket);
                                if (autoPocket && !_machineRepo.CurrentMachine.Busy)
                                {
                                    var seed = effectiveThreshold ?? 128;
                                    // Estimate contrast from the central pocket neighborhood,
                                    // rather than the full tape/feeder/background histogram.
                                    var scale = camera.EffectivePixelsPerMM;
                                    if (!double.IsNaN(scale) && !double.IsInfinity(scale) && scale > 0)
                                    {
                                        var radius = (int)Math.Min(Math.Min(size.Width,size.Height)/2.0,
                                            Math.Ceiling(Math.Max(componentExpectation.LongMm,componentExpectation.ShortMm) * 0.8 * scale));
                                        if (radius >= 4)
                                        {
                                            var roi = new Rectangle(size.Width/2-radius,size.Height/2-radius,2*radius,2*radius);
                                            using (var region = thresholdSource.GetSubRect(roi))
                                            using (var regionBinary = new Image<Gray,byte>(roi.Size))
                                                seed = CvInvoke.Threshold(region,regionBinary,0,255,ThresholdType.Binary | ThresholdType.Otsu);
                                        }
                                    }
                                    effectiveThreshold = _rectangleDetector.FindAutoPocket(new MVImage<IInputOutputArray>(thresholdSource),
                                        camera,size,componentExpectation,seed);
                                }
                            }

                            // Visualize the very same Otsu binary segmentation
                            // consumed by CalibrationDisc contour detection.
                            // This changes display only, never detection input.
                            if (camera.CurrentVisionProfile.Key ==
                                    VisionProfile.VisionProfile_CalibrationDisc &&
                                !camera.CurrentVisionProfile.ShowOriginalImage)
                            {
                                using (var smoothedDisc = new Image<Gray, byte>(gray.Size))
                                using (var binaryDisc = new Image<Gray, byte>(gray.Size))
                                {
                                    // Match the CalibrationDisc detector precisely.
                                    // Blur reduces single-pixel edge noise before
                                    // thresholding without changing acceptance gates.
                                    CvInvoke.GaussianBlur(gray, smoothedDisc,
                                        new Size(5, 5), 0);
                                    CvInvoke.Threshold(smoothedDisc, binaryDisc, 0, 255,
                                        ThresholdType.Binary | ThresholdType.Otsu);
                                    using (var displayDisc = binaryDisc.Convert<Bgr, byte>())
                                    {
                                        RenderOutput(new MVImage<IInputOutputArray>(displayDisc),
                                            camera, size);
                                        return displayDisc.Clone();
                                    }
                                }
                            }

                            // Manual held-part preview only. Image-relative measurements are
                            // not nozzle-relative placement corrections; no locator event or motion.
                            if (heldPartPreview && profile.PerformShapeDetection && profile.FindRectangles)
                            {
                                using (var display = img.Clone())
                                {
                                    var busy = _machineRepo.CurrentMachine.Busy;
                                    if (!profile.ShowOriginalImage && !busy)
                                        CvInvoke.CvtColor(_rectangleDetector.Image, display, ColorConversion.Gray2Bgr);
                                    else if (!profile.ShowOriginalImage)
                                        CvInvoke.CvtColor(input, display, ColorConversion.Gray2Bgr);
                                    if (profile.ShowCrossHairs)
                                        _imageHelper.DrawCrossHairs(new MVImage<IInputOutputArray>(display), camera, size);
                                    var best = busy ? null : _rectangleDetector.FoundRectangles.FirstOrDefault();
                                    DrawPocketLabel(display, size,
                                        $"BODY {componentExpectation.LongMm:F2} x {componentExpectation.ShortMm:F2} mm | IMAGE REFERENCE", 0, new MCvScalar(255,255,255));
                                    var status = busy ? "PAUSED" : _rectangleDetector.LatestComponentDiagnostic ?? "NO GEOMETRY CANDIDATE";
                                    DrawPocketLabel(display, size, status, 1, new MCvScalar(0,255,255));
                                    if (best != null)
                                    {
                                        var color = best.Stabilized && !best.IsHeldPreview ? System.Drawing.Color.Lime : System.Drawing.Color.Yellow;
                                        DrawHeldPartOverlay(display, size, best, camera.EffectivePixelsPerMM, color);
                                        var offset = best.OffsetPixels;
                                        var scale = camera.EffectivePixelsPerMM;
                                        if (double.IsFinite(scale) && scale > 0)
                                        {
                                            DrawPocketLabel(display, size,
                                                $"IMAGE DX {offset.X/scale:+0.000;-0.000;0.000} DY {offset.Y/scale:+0.000;-0.000;0.000} mm", 2, new MCvScalar(0,255,255));
                                            DrawPocketLabel(display, size,
                                                $"AXIS {best.Angle:F1} deg (not polarity) | {(best.IsHeldPreview ? "LAST GOOD" : best.Stabilized ? "STABLE" : "ACQUIRING")}", 3, new MCvScalar(0,255,255));
                                        }
                                    }
                                    return display.Clone();
                                }
                            }

                            // Show the actual binary/edge image passed to FindContours,
                            // not a separate display threshold. Leave every other profile unchanged.
                            if (partInTape && profile.PerformShapeDetection && profile.FindRectangles)
                            {
                                using (var display = img.Clone())
                                {
                                    var busy = _machineRepo.CurrentMachine.Busy;
                                    if (!profile.ShowOriginalImage && !busy)
                                        CvInvoke.CvtColor(_rectangleDetector.Image, display, ColorConversion.Gray2Bgr);
                                    else if (!profile.ShowOriginalImage)
                                        CvInvoke.CvtColor(input, display, ColorConversion.Gray2Bgr);
                                    if (!busy) RenderOutput(new MVImage<IInputOutputArray>(display), camera, size);
                                    var mode = effectiveThreshold.HasValue
                                        ? $"{(autoPocket ? "AUTO POCKET" : profile.AutoThreshold ? "OTSU" : "MANUAL")} {effectiveThreshold.Value:F0}/255 ({effectiveThreshold.Value * 100 / 255:F0}/100)"
                                        : "PRE-THRESHOLD OFF";
                                    DrawOutlinedCircleText(display,
                                        $"{(profile.ShowOriginalImage ? "RAW" : busy ? "PREPROCESSING" : "CONTOUR INPUT")} | {mode}",
                                        new Point(10, 22), 0.46, 1, new MCvScalar(0, 255, 255));
                                    var rects = _rectangleDetector.FoundRectangles.ToList();
                                    var best = rects.OrderByDescending(r => r.FoundCount).FirstOrDefault();
                                    if (componentExpectation != null)
                                    {
                                        DrawPocketLabel(display, size,
                                            $"{componentExpectation.TargetLabel} {componentExpectation.PackageId} {componentExpectation.LongMm:F2} x {componentExpectation.ShortMm:F2} mm", 0, new MCvScalar(255,255,255));
                                        DrawPocketLabel(display, size, busy ? "PAUSED" :
                                            _rectangleDetector.LatestComponentDiagnostic ?? "NO GEOMETRY CANDIDATE", 1, new MCvScalar(0,255,255));
                                        if(!busy && best!=null)
                                            DrawPocketLabel(display,size,
                                                $"XY {best.OffsetMM.X:+0.00;-0.00;0.00} {best.OffsetMM.Y:+0.00;-0.00;0.00} mm | {(best.Stabilized ? "STABLE" : "ACQUIRING")} N={best.FoundCount}",
                                                2,best.Centered && best.Stabilized ? new MCvScalar(0,255,0) : new MCvScalar(0,255,255));
                                    }
                                    else
                                        DrawOutlinedCircleText(display, busy ? "DETECTION PAUSED: MACHINE BUSY" :
                                            best == null ? "NO RECTANGLE - PRESENCE UNKNOWN" :
                                            $"{rects.Count} CANDIDATE(S) | {(best.Stabilized ? "STABLE" : "ACQUIRING")} | {best.Summary}",
                                            new Point(10, 43), 0.40, 1, new MCvScalar(0, 255, 255));
                                    return display.Clone();
                                }
                            }

                            if(camera.CurrentVisionProfile.ShowRectLocatorImage)
                            {
                                var mat = _rectangleDetector.Image as Mat;
                                CvInvoke.CvtColor(_rectangleDetector.Image, raw, ColorConversion.Gray2Bgr);
                                RenderOutput(new MVImage<IInputOutputArray>(img), camera, size);
                                return raw.Clone();

                            }
                            if (camera.CurrentVisionProfile.ShowOriginalImage)
                            {
                                RenderOutput(new MVImage<IInputOutputArray>(img), camera, size);
                                DrawKnownLocationManualThreshold(img, camera, size);
                                return raw.Clone();
                            }
                            else
                            {
                                using (Image<Bgr, byte> final = input.Convert<Bgr, byte>())
                                {
                                    RenderOutput(new MVImage<IInputOutputArray>(final), camera, size);
                                    DrawKnownLocationManualThreshold(final, camera, size);
                                    return final.Clone();
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (camera?.CurrentVisionProfile?.Key ==
                    VisionProfile.VisionProfile_CalibrationDisc)
                    _latestCalibrationDiscDiagnostic = "Disc detector threw: " + ex.Message;
                if (_autoProfile != null)
                {
                    _autoThresholdGate.Reset();
                    _circleDetector.Reset();
                }
                Debug.WriteLine(ex.Message);
                Debug.WriteLine(ex.StackTrace);
                if (componentExpectation?.AsymmetricPinCount > 0) _pinInspection.Reset();
                // Keep the held-part workbench live on a failed processing
                // frame instead of flashing the generic error placeholder.
                if (camera?.CameraType?.Value == CameraTypes.PartInspection &&
                    componentExpectation != null && !componentExpectation.IsPocket)
                {
                    if (_machineRepo.CurrentMachine?.Busy != false)
                        _rectangleDetector.Reset();
                    else
                        _rectangleDetector.ReportHeldPartFrameMiss(componentExpectation, "FRAME PROCESSING ERROR");
                    var fallback = source.Image.Clone();
                    DrawPocketLabel(fallback, size,
                        _rectangleDetector.LatestComponentDiagnostic ?? "FRAME PROCESSING ERROR", 0, new MCvScalar(0,255,255));
                    return fallback;
                }
                /*NOP, sometimes OpenCV acts a little funny. */
                return null;
            }
        }

        private void DrawKnownLocationManualThreshold(IInputOutputArray image, MachineCamera camera, Size size)
        {
            var p = camera.CurrentVisionProfile;
            if (camera.CameraType?.Value != CameraTypes.Position || !CircleAutoThresholdProfiles.UsesDedicatedCirclePipeline(p.Key))
                return;
            var label = p.ApplyThreshold
                ? $"MANUAL THRESHOLD {p.PrimaryThreshold / 100.0 * 255:F0}/255 ({p.PrimaryThreshold}/100)"
                : "MANUAL THRESHOLD OFF";
            DrawFeederCornerLabel(image, size, label, 0, new MCvScalar(255, 255, 255));
        }

        private Image<Bgr, byte> PerformFeederLandmark(Image<Bgr, byte> raw, MachineCamera camera, Size size)
        {
            var p=camera.CurrentVisionProfile;
            var geometry=(camera.EffectivePixelsPerMM,p.TargetImageRadius,p.HoughCirclesMinRadius,
                p.HoughCirclesMaxRadius,p.ErrorToleranceMM,p.StabilizationCount,
                p.AutoThreshold, p.AutoThreshold ? (byte)0 : p.PrimaryThreshold, p.Invert);
            if(!ReferenceEquals(_autoProfile,p) || !Equals(_autoGeometry, geometry))
            {
                _autoProfile=p; _autoGeometry=geometry; _autoThresholdGate.Reset();
                _circleDetector.Reset(); _cornerDetector.Reset(); _rectangleDetector.Reset(); _lineDetector.Reset();
            }
            using(var gray=raw.Convert<Gray,byte>())
            using(var smoothed=new Image<Gray,byte>(gray.Size))
            using(var binary=new Image<Gray,byte>(gray.Size))
            {
                CvInvoke.GaussianBlur(gray,smoothed,new Size(3,3),0);
                var type=p.Invert ? ThresholdType.BinaryInv : ThresholdType.Binary;
                var threshold=CvInvoke.Threshold(smoothed,binary,p.AutoThreshold ? 0 : p.PrimaryThreshold*255.0/100.0,
                    255,p.AutoThreshold ? type | ThresholdType.Otsu : type);
                var status="DETECTION PAUSED";
                var scale=camera.EffectivePixelsPerMM;
                if(_machineRepo.CurrentMachine.Busy || !p.PerformShapeDetection || !p.FindCircles ||
                    double.IsNaN(scale) || double.IsInfinity(scale) || scale<=0 ||
                    double.IsNaN(p.TargetImageRadius) || double.IsInfinity(p.TargetImageRadius) || p.TargetImageRadius<=0 ||
                    p.TargetImageRadius*scale>int.MaxValue)
                {
                    _circleDetector.Reset(); _autoThresholdGate.Reset();
                }
                else
                {
                    if(!_autoThresholdGate.ObserveThreshold(threshold)) _circleDetector.Reset();
                    _circleDetector.FindCircles(new MVImage<IInputOutputArray>(binary),camera,size);
                    var tracked=_circleDetector.FoundCircles.FirstOrDefault();
                    status=tracked==null ? "NO UNIQUE THREE-DOT LANDMARK" :
                        tracked.Stabilized && tracked.PositionStable ? "STABLE THREE-DOT LANDMARK" : "ACQUIRING THREE-DOT LANDMARK";
                }
                using(var display=p.ShowOriginalImage ? raw.Clone() : binary.Convert<Bgr,byte>())
                {
                    RenderOutput(new MVImage<IInputOutputArray>(display),camera,size);
                    var searchRadius = (int)Math.Round(p.TargetImageRadius * scale);
                    var searchCenter = new Point(size.Width / 2, size.Height / 2);
                    CvInvoke.Circle(display, searchCenter, searchRadius, new MCvScalar(0,255,255), 2, LineType.AntiAlias);
                    DrawFeederLandmarkDiagnostics(display, size, p, scale, threshold,
                        status == "DETECTION PAUSED" ? "Detector paused; preview remains live." : _circleDetector.LatestFeederLandmarkDiagnostic,
                        _circleDetector.FoundCircles.FirstOrDefault(), status);
                    return display.Clone();
                }
            }
        }

        private static void DrawFeederLandmarkDiagnostics(Image<Bgr, byte> image, Size size,
            VisionProfile profile, double scale, double threshold, string diagnostic,
            MVLocatedCircle tracked, string state)
        {
            if (size.Width < 260 || size.Height < 80) return;
            const double font = 0.82;
            const int lineHeight = 27;
            const int left = 14;
            var panelWidth = Math.Min(size.Width - 12, 1450);
            var panelHeight = tracked == null ? 88 : 115;
            CvInvoke.Rectangle(image, new Rectangle(6, 6, panelWidth, panelHeight),
                new MCvScalar(10, 16, 25), -1);
            var mode = profile.AutoThreshold ? $"OTSU {threshold:F0}/255" :
                $"MANUAL {profile.PrimaryThreshold:F0}/100 ({threshold:F0}/255)";
            DrawOutlinedCircleText(image,
                $"{(profile.ShowOriginalImage ? "RAW" : "BINARY INPUT")} | FEEDER | {mode}",
                new Point(left, 29), font, 1, new MCvScalar(255,255,255));
            var stateColor = state.StartsWith("STABLE", StringComparison.Ordinal)
                ? new MCvScalar(0,255,0) : new MCvScalar(0,220,255);
            DrawOutlinedCircleText(image, state,
                new Point(left, 29 + lineHeight), font, 1, stateColor);
            DrawOutlinedCircleText(image, diagnostic ?? "No detector diagnostic yet.",
                new Point(left, 29 + lineHeight * 2), font, 1, new MCvScalar(255,255,255));
            if (tracked != null && scale > 0)
            {
                var x = tracked.OffsetPixels.X / scale;
                var y = -tracked.OffsetPixels.Y / scale;
                var jitter = tracked.PositionSpreadMM.HasValue
                    ? tracked.PositionSpreadMM.Value.ToString("F2") : "--";
                var measurement = $"CENTER X {x:+0.00;-0.00;0.00} Y {y:+0.00;-0.00;0.00} mm | JITTER {jitter} mm | FRAMES {tracked.FoundCount}";
                DrawOutlinedCircleText(image, measurement,
                    new Point(left, 29 + lineHeight * 3), font, 1,
                    tracked.PositionStable ? new MCvScalar(0,255,0) : new MCvScalar(0,220,255));
            }
        }

        private Image<Bgr, byte> PerformKnownLocationAutoThreshold(Image<Bgr, byte> raw,
            MachineCamera camera, Size size)
        {
            var p = camera.CurrentVisionProfile;
            var scale = camera.EffectivePixelsPerMM;
            var boardFiducial = p.Key == VisionProfile.VisionProfile_BoardFiducial;
            var additional = CircleAutoThresholdProfiles.IsAdditional(p.Key);
            var geometry = (scale, p.TargetImageRadius, p.HoughCirclesMinRadius,
                p.HoughCirclesMaxRadius, p.ErrorToleranceMM, p.StabilizationCount,
                p.Key, p.Invert, p.ApplyMask, p.UseBlurredImage, p.GausianKernellSize,
                p.GaussianSigma, p.HoughCirclesDP, p.HoughCirclesMinDistance,
                p.HoughCirclesParam1, p.HoughCirclesParam2, camera.EffectiveExposure,
                camera.MirrorXAxis, camera.MirrorYAxis, size.Width, size.Height,
                p.FindCircles, p.PerformShapeDetection);
            if (!ReferenceEquals(_autoProfile, p) || !Equals(_autoGeometry, geometry))
            {
                _autoProfile = p;
                _autoGeometry = geometry;
                _autoThresholdGate.Reset();
                _circleDetector.Reset();
                _cornerDetector.Reset();
                _rectangleDetector.Reset();
                _lineDetector.Reset();
            }

            using (var gray = raw.Convert<Gray, byte>())
            using (var smoothed = new Image<Gray, byte>(gray.Size))
            using (var binary = new Image<Gray, byte>(gray.Size))
            {
                string status = "INVALID CALIBRATED SEARCH REGION";
                double? threshold = null;
                var separation = 0.0;
                // The center gate is unchanged. Include room for the complete
                // largest accepted target so the histogram never cuts a valid edge.
                var extent = (p.TargetImageRadius + (boardFiducial ? p.HoughCirclesMaxRadius : Math.Min(p.HoughCirclesMaxRadius,
                    KnownLocationCylinderCenteringMath.MaximumDiameterMm / 2))) * scale;
                int boardSamplingRadius = 0;
                var valid = boardFiducial || additional
                    ? BoardFiducialImageGeometry.TrySamplingRadius(size.Width, size.Height, scale,
                        p.TargetImageRadius, p.HoughCirclesMaxRadius, out boardSamplingRadius)
                    : !Double.IsNaN(extent) && !Double.IsInfinity(extent) &&
                        extent >= 3 && scale > 0 && p.TargetImageRadius > 0 &&
                        extent < Math.Min(size.Width, size.Height) / 2.0;
                if (valid)
                {
                    var radius = boardFiducial || additional ? boardSamplingRadius : (int)Math.Ceiling(extent);
                    var roi = new Rectangle(size.Width / 2 - radius, size.Height / 2 - radius,
                        radius * 2, radius * 2);
                    if (additional)
                    {
                        // Use configured blur on grayscale without modifying saved settings.
                        var kernel = p.UseBlurredImage
                            ? CircleAutoThresholdProfiles.BlurKernel(p.GausianKernellSize) : 1;
                        if (kernel > 1)
                            CvInvoke.GaussianBlur(gray, smoothed, new Size(kernel, kernel), Math.Max(0, p.GaussianSigma));
                        else
                            gray.CopyTo(smoothed);
                    }
                    else
                        CvInvoke.GaussianBlur(gray, smoothed, boardFiducial ? new Size(3, 3) : new Size(5, 5), 0);
                    using (var region = smoothed.GetSubRect(roi))
                    using (var rawRegion = gray.GetSubRect(roi))
                    using (var regionBinary = new Image<Gray, byte>(roi.Size))
                    {
                        threshold = CvInvoke.Threshold(region, regionBinary, 0, 255,
                            ThresholdType.Binary | ThresholdType.Otsu);
                        // Same thresholded pixels feed the preview and centroid detector.
                        CvInvoke.Threshold(smoothed, binary, threshold.Value, 255,
                            (boardFiducial || additional) && p.Invert ? ThresholdType.BinaryInv : ThresholdType.Binary);
                        var fraction = additional
                            ? CircleAutoThresholdProfiles.MinimumClassFraction(p.HoughCirclesMinRadius, scale, radius)
                            : boardFiducial ? 0.005 : 0.05;
                        valid = KnownLocationAutoThresholdGate.Assess(region.Data, rawRegion.Data,
                            (int)threshold.Value, out separation, out status, fraction);
                        if (additional && p.ApplyMask)
                        {
                            using (var mask = new Image<Gray, byte>(size))
                            {
                                CvInvoke.Circle(mask, new Point(size.Width / 2, size.Height / 2),
                                    Convert.ToInt32(p.TargetImageRadius * scale), new MCvScalar(255), -1);
                                CvInvoke.BitwiseAnd(binary, binary, binary, mask);
                            }
                        }
                    }
                }

                if (!valid || _machineRepo.CurrentMachine.Busy ||
                    !p.PerformShapeDetection || !p.FindCircles)
                {
                    _autoThresholdGate.Reset();
                    _circleDetector.Reset();
                    if (valid) status = "DETECTION PAUSED";
                }
                else
                {
                    if (!_autoThresholdGate.ObserveThreshold(threshold.Value))
                        _circleDetector.Reset();
                    _circleDetector.FindCircles(new MVImage<IInputOutputArray>(binary), camera, size);
                    var tracked = _circleDetector.FoundCircles.FirstOrDefault();
                    var targetName = additional ? p.Key.ToUpperInvariant() : boardFiducial ? "PCB FIDUCIAL" : "DISC";
                    status = tracked == null ? "NO UNIQUE VALID " + targetName :
                        tracked.Stabilized && tracked.PositionStable ? "STABLE " + targetName : "ACQUIRING FRESH " + targetName;
                }

                using (var display = p.ShowOriginalImage ? raw.Clone() : binary.Convert<Bgr, byte>())
                {
                    RenderOutput(new MVImage<IInputOutputArray>(display), camera, size);
                    var label = threshold.HasValue
                        ? $"AUTO OTSU {threshold.Value:F0}/255 ({threshold.Value * 100 / 255:F1}/100)"
                        : "AUTO OTSU UNAVAILABLE";
                    DrawFeederCornerLabel(display, size, label, 0, new MCvScalar(255, 255, 255));
                    var tapeHole = p.Key == VisionProfile.VisionProfile_TapeHole ||
                        p.Key == VisionProfile.VisionProfile_TapeHoleWhiteTape ||
                        p.Key == VisionProfile.VisionProfile_TapeHoleBlackTape ||
                        p.Key == VisionProfile.VisionProfile_TapeHoleBlackTapeWhiteTray ||
                        p.Key == VisionProfile.VisionProfile_TapeHoleBlackTapeBlackTray ||
                        p.Key == VisionProfile.VisionProfile_TapeHoleClearTape;
                    var statusText = tapeHole
                        ? $"{(status.StartsWith("STABLE ") ? "STABLE" : status.StartsWith("ACQUIRING") ? "ACQUIRING" : status.StartsWith("NO UNIQUE") ? "NO LOCK" : status)} / C {separation:F0}"
                        : $"{status} / CONTRAST {separation:F0}";
                    DrawFeederCornerLabel(display, size, statusText, 1,
                        status.StartsWith("STABLE ") ? new MCvScalar(0, 255, 0) : new MCvScalar(0, 255, 255));
                    if (tapeHole && valid && !_machineRepo.CurrentMachine.Busy && p.PerformShapeDetection && p.FindCircles)
                        DrawFeederCornerLabel(display, size, _circleDetector.LatestTapeHoleDiagnostic ?? "NO CIRCLE DIAGNOSTIC",
                            2, new MCvScalar(255, 255, 255));
                    if (boardFiducial && valid)
                        DrawFeederCornerLabel(display, size,
                            _circleDetector.LatestBoardFiducialDiagnostic ?? $"ROI {boardSamplingRadius * 2}px",
                            2, new MCvScalar(255, 255, 255));
                    return display.Clone();
                }
            }
        }

        public IEnumerable<MVLocatedCircle> FoundCircles => _circleDetector.FoundCircles;

        public IEnumerable<MVLocatedRectangle> FoundRectangles => _rectangleDetector.FoundRectangles;

        public IEnumerable<MVLocatedCorner> FoundCorners => _cornerDetector.FoundCorners;

        public void Reset()
        {
            System.Threading.Volatile.Write(ref _latestHeldPartPose, null);
            _pinInspection.Reset();
            _feederBarcode = null;
            _feederBarcodeVertical = null;
            _feederBarcodeTemporal.Reset();
            _latestCalibrationDiscDiagnostic = "No calibration-disc frame processed since reset.";
            _autoThresholdGate.Reset();
            _autoProfile = null;
            _circleDetector.Reset();
            _rectangleDetector.Reset();
            _cornerDetector.FoundCorners.Clear();
            _lineDetector.Reset();
        }
    }
}
