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
        public string LatestComponentDiagnostic { get; private set; }

        public void FindRectangles(IMVImage<IInputOutputArray> input, MachineCamera camera, System.Drawing.Size size, ComponentRectangleExpectation componentExpectation = null)
        {
            _iteration++;
            if (!ReferenceEquals(_activeExpectation, componentExpectation))
            {
                Reset();
                _activeExpectation = componentExpectation;
            }
            LatestComponentDiagnostic = null;

            var profile = camera.CurrentVisionProfile;

            var bb = CvInvoke.BoundingRectangle(input.Image);

            

            if (profile.UseCannyEdgeDetection)
            {
                CvInvoke.Canny(input.Image, _edges, profile.CannyLowThreshold, profile.CannyHighThreshold, profile.CannyApetureSize, profile.CannyGradient);
            }
            else
            {
                CvInvoke.Threshold(input.Image, _edges, profile.ThresholdEdgeDetection, 255, ThresholdType.Binary);
            }

           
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
                    FindComponentRectangle(contours, camera, size, componentExpectation);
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
        private void FindComponentRectangle(VectorOfVectorOfPoint contours, MachineCamera camera,
            System.Drawing.Size size, ComponentRectangleExpectation expectation)
        {
            var scale = camera.EffectivePixelsPerMM;
            var profile = camera.CurrentVisionProfile;
            var center = size.Center();
            var candidates = new List<ComponentRectangleExpectation.Candidate>();
            var rectangles = new List<RotatedRect>();
            if (!double.IsFinite(scale) || scale <= 0)
            {
                Reset();
                LatestComponentDiagnostic = "INVALID CAMERA SCALE";
                return;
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
                FoundRectangles.Clear();
                var nearest = candidates.OrderBy(c => Math.Abs(Math.Max(c.Width,c.Height)/expectation.LongMm-1) +
                    Math.Abs(Math.Min(c.Width,c.Height)/expectation.ShortMm-1)).FirstOrDefault();
                if (eligible > 0) LatestComponentDiagnostic = $"AMBIGUOUS {expectation.TargetLabel} / {eligible} MATCHES";
                else if (nearest == null) LatestComponentDiagnostic = $"NO {expectation.TargetLabel} CONTOUR IN ROI";
                else
                {
                    expectation.TryScore(nearest.Width, nearest.Height, nearest.Fill, out _, out var reason);
                    LatestComponentDiagnostic = $"REJECT {Math.Max(nearest.Width,nearest.Height):F2} x {Math.Min(nearest.Width,nearest.Height):F2} / {reason} / FILL {nearest.Fill:P0}";
                }
                return;
            }
            var chosen = rectangles[selected.Value];
            var previous = FoundRectangles.FirstOrDefault();
            // One sample per frame; clear when the selected contour jumps.
            if (previous == null || previous.Iteration != _iteration-1 ||
                Math.Sqrt(Math.Pow(previous.RotatedRect.Center.X-chosen.Center.X,2)+
                          Math.Pow(previous.RotatedRect.Center.Y-chosen.Center.Y,2))/scale > 0.20)
            {
                FoundRectangles.Clear();
                previous = new MVLocatedRectangle(camera.CameraType.Value,center,scale,profile.ErrorToleranceMM,profile.StabilizationCount);
                FoundRectangles.Add(previous);
            }
            previous.Iteration = _iteration;
            previous.Add(chosen);
            LatestComponentDiagnostic = $"{expectation.TargetLabel} {Math.Max(chosen.Size.Width,chosen.Size.Height)/scale:F2} x {Math.Min(chosen.Size.Width,chosen.Size.Height)/scale:F2} / N={previous.FoundCount}";
        }

        public ObservableCollection<MVLocatedRectangle> FoundRectangles { get => _foundRectangles; }

        public IInputOutputArray Image => _edges;

        public void Reset()
        {
            FoundRectangles.Clear();
        }
    }
}
