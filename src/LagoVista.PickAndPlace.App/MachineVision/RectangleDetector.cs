// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: d99f2d1076dac0367fc4d9bbe07611ce8e20995dbf6b36b81bc4bdcd0451e784
// IndexVersion: 2
// --- END CODE INDEX META ---
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Emgu.CV.Util;
using Emgu.CV;
using LagoVista.Core.Models.Drawing;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using System;
using System.Collections.Generic;
using LagoVista.PickAndPlace.Interfaces.ViewModels.Vision;
using System.Drawing.Drawing2D;
using LagoVista.PickAndPlace.Interfaces;
using LagoVista.PickAndPlace.Interfaces.Services;
using System.Collections.ObjectModel;
using System.Windows.Controls;
using System.Linq;
using System.Diagnostics;
using LagoVista.UserAdmin.Models.Contacts;

namespace LagoVista.PickAndPlace.App.MachineVision
{
    internal class RectangleDetector : IRectangleDetector<IInputOutputArray>
    {
        private readonly ILocatorViewModel _locatorViewModel;
        private UMat _edges;

        private int _iteration = 0;
        private ObservableCollection<MVLocatedRectangle> _foundRectangles = new ObservableCollection<MVLocatedRectangle>();

        public RectangleDetector(ILocatorViewModel locatorViewModel)
        {
            _locatorViewModel = locatorViewModel;
            _edges = new UMat();
        }

        private ComponentRectangleExpectation _activeExpectation;
        private int? _lastPocketThreshold;
        private RectangleThresholdRange _lastPocketRange;
        private RectangleThresholdSample _pocketTrackAnchor;
        private long _nextPocketSweepTicks;
        private readonly HeldPartTrackGrace _heldPartGrace = new HeldPartTrackGrace();
        public string LatestComponentDiagnostic { get; private set; }

        public void FindRectangles(IMVImage<IInputOutputArray> input, MachineCamera camera, System.Drawing.Size size, ComponentRectangleExpectation componentExpectation = null)
        {
            BeginFrame(componentExpectation);
            // Manual processing invalidates any previous automatic acquisition.
            _lastPocketThreshold = null;
            _lastPocketRange = null;
            _nextPocketSweepTicks = 0;
            var profile = camera.CurrentVisionProfile;
            PrepareEdges(input.Image, _edges, camera.CurrentVisionProfile, camera.EffectivePixelsPerMM, componentExpectation);

           
            using (var contours = new VectorOfVectorOfPoint())
            {
                var center = size.Center();
                var scaledTarget = Convert.ToInt32(profile.TargetImageRadius * camera.EffectivePixelsPerMM);
                var searchBounds = new CircleF(new System.Drawing.PointF(center.X, center.Y), scaledTarget);

                var retrType = RetrType.List;

                switch (profile.ContourRetrieveMode.Value)
                {
                    case ContourRetrieveModes.List: retrType = RetrType.List; break;
                    case ContourRetrieveModes.External: retrType = RetrType.External; break;
                    case ContourRetrieveModes.Tree: retrType = RetrType.Tree; break;
                    case ContourRetrieveModes.FloodFill: retrType = RetrType.Floodfill; break;
                    case ContourRetrieveModes.TwoLevelHierarchy: retrType = RetrType.Ccomp; break;
                }

                CvInvoke.FindContours(_edges, contours, null, retrType, ChainApproxMethod.ChainApproxSimple);
                int count = contours.Size;
                if (componentExpectation != null)
                {
                    var chosen = EvaluateComponentRectangle(contours, camera.CurrentVisionProfile, camera.EffectivePixelsPerMM, size, componentExpectation, out var diagnostic);
                    PublishComponentRectangle(chosen, camera, size, componentExpectation, diagnostic);
                    return;
                }
           
                for (int i = 0; i < count; i++)
                {
                    using (var contour = contours[i])
                    using (var approxContour = new VectorOfPoint())
                    {
                        //var epsilon = CvInvoke.ArcLength(contour, true) * profile.PolygonEpsilonFactor;

                        //var mar = CvInvoke.MinAreaRect(contour);

                        //CvInvoke.ApproxPolyDP(contour, approxContour, epsilon, profile.ContourFindOnlyClosed);
                        var area = CvInvoke.ContourArea(contour, false);
                        if(area < profile.ContourMinArea)
                        {
                           
                        }
                        else if (area > profile.CountourMaxArea)
                        {
                           
                        }
                        else
                        {
                            var pts = approxContour.ToArray();

                             if (approxContour.Size == 4 || true) //The contour has 4 vertices.
                            {
                                bool isRectangle = true;
                                var rectEdges = PointCollection.PolyLine(pts, true);

                                if (!profile.FindIrregularPolygons)
                                {
                                    for (var j = 0; j < rectEdges.Length; j++)
                                    {
                                        var angle = Math.Abs(rectEdges[(j + 1) % rectEdges.Length].GetExteriorAngleDegree(rectEdges[j]));
                                        if (angle < 80 || angle > 100)
                                        {
                                            isRectangle = false;
                                            break;
                                        }
                                    }
                                }

                                if (isRectangle || true)
                                {
                                    var rect = CvInvoke.MinAreaRect(contour);
                                    if (searchBounds.WithinRadius(rect))
                                    {
                                        if ((rect.Size.Width > rect.Size.Height && profile.FindLandScape) || ( rect.Size.Height > rect.Size.Width && profile.FindPortrait))
                                        {
                                            var previous = _foundRectangles.FindPrevious(rect, 20);
                                            if (previous != null)
                                            {
                                                previous.Iteration = _iteration;
                                                previous.Add(rect);
                                                _locatorViewModel.RectLocated(previous);
                                            }
                                            else
                                            {
                                                var foundRect = new MVLocatedRectangle(camera.CameraType.Value, center, camera.EffectivePixelsPerMM, profile.ErrorToleranceMM, profile.StabilizationCount);
                                                foundRect.Iteration = _iteration;
                                                foundRect.Add(rect);
                                                _locatorViewModel.RectLocated(foundRect);
                                                FoundRectangles.Add(foundRect);
                                            }
                                        }
                                    }
                                }
                            }
                            else if (profile.FindIrregularPolygons)
                            {
                                var rectEdges = PointCollection.PolyLine(pts, true);
                                //for (var idx = 0; idx < rectEdges.Length - 1; ++idx)
                                //{
                                //    CvInvoke.Line(output, rectEdges[idx].P1, rectEdges[idx].P2, new Bgr(System.Drawing.Color.LightBlue).MCvScalar);
                                //}

                            }
                        }
                    }
                    

                }
            }

            // Get a list of stale ones, run the query so they can be removed..w/o ToList it will run the query when trying to delete.
            var staleRects = FoundRectangles.Where(itr => itr.Iteration < _iteration -4).ToList();
            foreach (var rect in staleRects)
            {
                _foundRectangles.Remove(rect);
            }
        }

        // Dedicated package-aware selection, sharing the existing contour input.
        // No legacy locator event or motion: this is supervised geometry preview.
        private void BeginFrame(ComponentRectangleExpectation expectation)
        {
            _iteration++;
            if (!ReferenceEquals(_activeExpectation, expectation))
            {
                Reset();
                _activeExpectation = expectation;
            }
            LatestComponentDiagnostic = null;
        }

        private static void PrepareEdges(IInputOutputArray input, UMat _edges, VisionProfile profile, double scale, ComponentRectangleExpectation expectation)
        {
            if (profile.UseCannyEdgeDetection)
            {
                CvInvoke.Canny(input, _edges, profile.CannyLowThreshold, profile.CannyHighThreshold,
                    profile.CannyApetureSize, profile.CannyGradient);
                // Repair tiny breaks in the pocket perimeter. Keep the same
                // dimension and fill gates; never substitute a convex hull.
                if (expectation?.IsPocket == true)
                {
                    var k = scale >= 80 ? 5 : 3;
                    using (var kernel = CvInvoke.GetStructuringElement(ElementShape.Rectangle,
                        new System.Drawing.Size(k,k), new System.Drawing.Point(-1,-1)))
                    {
                        CvInvoke.MorphologyEx(_edges, _edges, MorphOp.Close, kernel,
                            new System.Drawing.Point(-1,-1), 1, BorderType.Constant, new MCvScalar());
                    }
                }
            }
            else
                CvInvoke.Threshold(input, _edges, profile.ThresholdEdgeDetection, 255, ThresholdType.Binary);
        }

        // Shared, stateless threshold evaluation for runtime and in-app tuning.
        // Source has already been mirrored, converted to gray, masked and inverted.
        internal static RotatedRect? EvaluateThreshold(IInputOutputArray grayscale, UMat edges,
            VisionProfile profile,double scale,System.Drawing.Size size,ComponentRectangleExpectation expectation,
            int threshold,out string diagnostic)
        {
            if(!double.IsFinite(scale)||scale<=0||!double.IsFinite(profile.TargetImageRadius)||profile.TargetImageRadius<=0)
            { diagnostic="INVALID CAMERA SCALE OR ROI"; return null; }
            using(var binary=new UMat())
            using(var blurred=new UMat())
            {
                CvInvoke.Threshold(grayscale,binary,threshold,255,ThresholdType.Binary);
                IInputOutputArray input=binary;
                if(profile.UseBlurredImage)
                {
                    var k=Math.Max(1,profile.GausianKernellSize);
                    if(k%2==0) k--;
                    CvInvoke.GaussianBlur(binary,blurred,new System.Drawing.Size(k,k),profile.GaussianSigma);
                    input=blurred;
                }
                if(profile.ApplyMask && profile.Invert)
                {
                    using(var mask=new UMat(size.Height,size.Width,DepthType.Cv8U,1))
                    {
                        mask.SetTo(new MCvScalar(0));
                        CvInvoke.Circle(mask,new System.Drawing.Point(size.Width/2,size.Height/2),
                            Convert.ToInt32(profile.TargetImageRadius*scale),new MCvScalar(255),-1,LineType.AntiAlias);
                        CvInvoke.BitwiseAnd(input,input,input,mask);
                    }
                }
                PrepareEdges(input,edges,profile,scale,expectation);
                using(var contours=new VectorOfVectorOfPoint())
                {
                    CvInvoke.FindContours(edges,contours,null,RetrType.List,ChainApproxMethod.ChainApproxSimple);
                    return EvaluateComponentRectangle(contours,profile,scale,size,expectation,out diagnostic);
                }
            }
        }

        internal static RectangleThresholdSample ToSample(int threshold,RotatedRect rect,double scale,System.Drawing.Size size)
        {
            var angle=rect.Angle+(rect.Size.Width<rect.Size.Height?90:0);
            return new RectangleThresholdSample(threshold,(rect.Center.X-size.Width/2.0)/scale,
                (rect.Center.Y-size.Height/2.0)/scale,Math.Max(rect.Size.Width,rect.Size.Height)/scale,
                Math.Min(rect.Size.Width,rect.Size.Height)/scale,angle);
        }

        public double FindAutoPocket(IMVImage<IInputOutputArray> grayscale,MachineCamera camera,
            System.Drawing.Size size,ComponentRectangleExpectation expectation,double otsu)
        {
            BeginFrame(expectation);
            var profile=camera.CurrentVisionProfile;
            var scale=camera.EffectivePixelsPerMM;
            RotatedRect? Evaluate(int threshold,out string diagnostic)
                =>EvaluateThreshold(grayscale.Image,_edges,profile,scale,size,expectation,threshold,out diagnostic);
            if(_lastPocketThreshold.HasValue)
            {
                var candidate=Evaluate(_lastPocketThreshold.Value,out var diagnostic);
                if(candidate.HasValue && _lastPocketRange != null &&
                    _pocketTrackAnchor != null &&
                    ToSample(_lastPocketThreshold.Value,candidate.Value,scale,size)
                        .IsConsistentWith(_pocketTrackAnchor,!expectation.IsPocket))
                {
                    PublishComponentRectangle(candidate,camera,size,expectation,diagnostic);
                    LatestComponentDiagnostic+=$" / TRACK RANGE {_lastPocketRange.Minimum}-{_lastPocketRange.Maximum}";
                    return _lastPocketThreshold.Value;
                }
                // Never keep a track after a missing or shifted target.
                Reset();
            }
            var seed=double.IsFinite(otsu) ? (int)Math.Round(Math.Max(8,Math.Min(248,otsu))/8)*8 : 128;
            // Acquisition uses exactly the same thresholds as the in-app tool.
            // Limit failed full sweeps to avoid saturating the live capture loop.
            if (Stopwatch.GetTimestamp() < _nextPocketSweepTicks)
            {
                Evaluate(seed,out var waiting);
                PublishComponentRectangle(null,camera,size,expectation,"REACQUIRING / "+waiting);
                return seed;
            }
            var samples=new List<RectangleThresholdSample>();
            foreach(var threshold in RectangleThresholdRange.SweepThresholds)
            {
                var candidate=Evaluate(threshold,out _);
                samples.Add(candidate.HasValue?ToSample(threshold,candidate.Value,scale,size):null);
            }
            var range=RectangleThresholdRange.Select(samples,RectangleThresholdRange.SweepStep,!expectation.IsPocket);
            if(range!=null)
            {
                var chosen=Evaluate(range.Selected.Threshold,out var diagnostic);
                if(chosen.HasValue)
                {
                    _lastPocketRange=range;
                    _lastPocketThreshold=range.Selected.Threshold;
                    PublishComponentRectangle(chosen,camera,size,expectation,diagnostic);
                    LatestComponentDiagnostic+=$" / ACQUIRED RANGE {range.Minimum}-{range.Maximum}";
                    return range.Selected.Threshold;
                }
            }
            _nextPocketSweepTicks = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2;
            Evaluate(seed,out var failure);
            PublishComponentRectangle(null,camera,size,expectation,"NO STABLE RANGE / "+failure);
            return seed;
        }

        private static RotatedRect? EvaluateComponentRectangle(VectorOfVectorOfPoint contours, VisionProfile profile, double scale,
            System.Drawing.Size size, ComponentRectangleExpectation expectation, out string diagnostic)
        {
            var center = size.Center();
            var candidates = new List<ComponentRectangleExpectation.Candidate>();
            var rectangles = new List<RotatedRect>();
            if (!double.IsFinite(scale) || scale <= 0)
            {
                diagnostic = "INVALID CAMERA SCALE";
                return null;
            }
            for (var i = 0; i < contours.Size; i++)
            {
                using (var contour = contours[i])
                {
                    if (contour.Size < 4) continue;
                    var rect = CvInvoke.MinAreaRect(contour);
                    var w = rect.Size.Width;
                    var h = rect.Size.Height;
                    if (w <= 0 || h <= 0) continue;
                    var dx = (rect.Center.X-center.X)/scale;
                    var dy = (rect.Center.Y-center.Y)/scale;
                    if (Math.Sqrt(dx*dx+dy*dy) > profile.TargetImageRadius) continue;
                    if (rect.GetVertices().Any(p => p.X <= 0 || p.Y <= 0 || p.X >= size.Width-1 || p.Y >= size.Height-1)) continue;
                    var fill = Math.Abs(CvInvoke.ContourArea(contour,false))/(w*h);
                    candidates.Add(new ComponentRectangleExpectation.Candidate(rectangles.Count,dx,dy,w/scale,h/scale,fill));
                    rectangles.Add(rect);
                }
            }
            var selected = expectation.Select(candidates,out var eligible);
            if (!selected.HasValue)
            {
                var nearest = candidates.OrderBy(c => Math.Abs(Math.Max(c.Width,c.Height)/expectation.LongMm-1) +
                    Math.Abs(Math.Min(c.Width,c.Height)/expectation.ShortMm-1)).FirstOrDefault();
                if (eligible > 0) diagnostic = $"AMBIGUOUS {expectation.TargetLabel} / {eligible} MATCHES";
                else if (nearest == null) diagnostic = $"NO {expectation.TargetLabel} CONTOUR IN ROI";
                else
                {
                    expectation.TryScore(nearest.Width, nearest.Height, nearest.Fill, out _, out var reason);
                    diagnostic = $"REJECT {Math.Max(nearest.Width,nearest.Height):F2} x {Math.Min(nearest.Width,nearest.Height):F2} / {reason} / FILL {nearest.Fill:P0}";
                }
                return null;
            }
            diagnostic = "MATCH";
            return rectangles[selected.Value];
        }

        private void PublishComponentRectangle(RotatedRect? candidate, MachineCamera camera,
            System.Drawing.Size size, ComponentRectangleExpectation expectation, string diagnostic)
        {
            var heldPart = !expectation.IsPocket && camera.CameraType?.Value == CameraTypes.PartInspection;
            if (!candidate.HasValue)
            {
                if (heldPart && TryHoldPart(diagnostic)) return;
                FoundRectangles.Clear();
                _pocketTrackAnchor = null;
                _heldPartGrace.Reset();
                LatestComponentDiagnostic = diagnostic;
                return;
            }
            var scale = camera.EffectivePixelsPerMM;
            var center = size.Center();
            var profile = camera.CurrentVisionProfile;
            var chosen = candidate.Value;
            var previous = FoundRectangles.FirstOrDefault();
            // One sample per real frame, anchored to the first observation so
            // gradual drift cannot accumulate into a falsely stable pocket.
            var sample = ToSample(0,chosen,scale,size);
            var consistent = _pocketTrackAnchor != null &&
                sample.IsConsistentWith(_pocketTrackAnchor,!expectation.IsPocket);
            var now = Environment.TickCount64;
            // A stable held part can survive one or two rejected frames, but
            // never change its anchor or average with those rejected samples.
            if (heldPart && previous != null && !consistent && TryHoldPart("OUTLIER")) return;
            if (previous == null || !consistent ||
                (heldPart ? !_heldPartGrace.CanContinue(now) : previous.Iteration != _iteration-1))
            {
                FoundRectangles.Clear();
                previous = new MVLocatedRectangle(camera.CameraType.Value,center,scale,profile.ErrorToleranceMM,profile.StabilizationCount);
                FoundRectangles.Add(previous);
                _pocketTrackAnchor = sample;
            }
            previous.Iteration = _iteration;
            previous.IsHeldPreview = false;
            if (heldPart) _heldPartGrace.Accepted(now);
            // The tuning tool draws the raw rectangle; the live track averages
            // samples. Align equivalent axis encodings before temporal averaging.
            previous.Add(MVLocatedRectangle.AlignLongAxis(chosen, _pocketTrackAnchor.Angle));
            var measured = heldPart ? previous.RotatedRect.Size : chosen.Size;
            LatestComponentDiagnostic = $"{expectation.TargetLabel} {Math.Max(measured.Width,measured.Height)/scale:F2} x {Math.Min(measured.Width,measured.Height)/scale:F2} / {(previous.Stabilized ? "STABLE" : "ACQUIRING")} N={previous.FoundCount}";
        }

        private bool TryHoldPart(string reason)
        {
            var previous = FoundRectangles.FirstOrDefault();
            if (!_heldPartGrace.TryHold(previous?.Stabilized == true, Environment.TickCount64)) return false;
            previous.IsHeldPreview = true;
            LatestComponentDiagnostic = $"HOLD {_heldPartGrace.Misses}/{HeldPartTrackGrace.MaximumMisses} N={previous.FoundCount} / {reason}";
            return true;
        }

        public void ReportHeldPartFrameMiss(ComponentRectangleExpectation expectation, string reason)
        {
            if (expectation == null || expectation.IsPocket ||
                !ReferenceEquals(_activeExpectation, expectation) || !TryHoldPart(reason))
            {
                Reset();
                LatestComponentDiagnostic = reason;
            }
        }

        public ObservableCollection<MVLocatedRectangle> FoundRectangles { get => _foundRectangles; }

        public IInputOutputArray Image => _edges;

        public void Reset()
        {
            FoundRectangles.Clear();
            _lastPocketThreshold = null;
            _lastPocketRange = null;
            _pocketTrackAnchor = null;
            _heldPartGrace.Reset();
            _nextPocketSweepTicks = 0;
        }
    }
}
