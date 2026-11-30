using System;
using System.Collections.Generic;
using System.Drawing;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using Emgu.CV.Util;
using LagoVista.PickAndPlace.Models;

namespace LagoVista.PickAndPlace.App.MachineVision
{
    internal sealed class AsymmetricPinInspection
    {
        private ComponentRectangleExpectation _expectation;
        private readonly AsymmetricPinTrack _track = new AsymmetricPinTrack();
        public void Reset() { _expectation=null; _track.Reset(); }

        public AsymmetricPinPattern.Pose Observe(Image<Gray,byte> binary, double scale, double radius,
            ComponentRectangleExpectation expectation, int required, bool busy, out string diagnostic)
        {
            if (!ReferenceEquals(_expectation,expectation)) { Reset(); _expectation=expectation; }
            if (busy || !double.IsFinite(scale) || scale<=0 || !double.IsFinite(radius) || radius<=0)
            { _track.Reset(); diagnostic=busy ? "PAUSED" : "INVALID SCALE / ROI"; return null; }
            var pins=new List<AsymmetricPinPattern.Pin>();
            var size=binary.Size;
            using(var mask=new UMat())
            using(var contours=new VectorOfVectorOfPoint())
            {
                // Isolate bright terminal blobs in the existing thresholded frame.
                CvInvoke.Threshold(binary,mask,127,255,ThresholdType.Binary);
                CvInvoke.FindContours(mask,contours,null,RetrType.External,ChainApproxMethod.ChainApproxSimple);
                for(int i=0;i<contours.Size;i++)
                using(var contour=contours[i])
                using(var moments=CvInvoke.Moments(contour))
                {
                    var area=moments.M00/(scale*scale);
                    if (area<0.012 || area>0.65 || moments.M00<=0) continue;
                    var bounds=CvInvoke.BoundingRectangle(contour);
                    if(bounds.Left<=0 || bounds.Top<=0 || bounds.Right>=size.Width || bounds.Bottom>=size.Height ||
                        bounds.Width<=0 || bounds.Height<=0 ||
                        Math.Max(bounds.Width,bounds.Height)>1.15*scale ||
                        Math.Max(bounds.Width,bounds.Height)>3.5*Math.Min(bounds.Width,bounds.Height)) continue;
                    var x=(moments.M10/moments.M00-size.Width/2.0)/scale;
                    var y=(moments.M01/moments.M00-size.Height/2.0)/scale;
                    if(Math.Sqrt(x*x+y*y)>radius) continue;
                    var rect=CvInvoke.MinAreaRect(contour);
                    var shortSide=Math.Min(rect.Size.Width,rect.Size.Height);
                    var longSide=Math.Max(rect.Size.Width,rect.Size.Height);
                    double? axis=shortSide>0 && longSide/shortSide>=1.35
                        ? rect.Angle+(rect.Size.Width<rect.Size.Height?90:0) : (double?)null;
                    pins.Add(new AsymmetricPinPattern.Pin(x,y,axis));
                }
            }
            var pose=AsymmetricPinPattern.Fit(pins,expectation.AsymmetricPinCount);
            _track.Observe(pose,required,Environment.TickCount64);
            diagnostic=$"PINS {pins.Count}/{expectation.AsymmetricPinCount} | "+
                (_track.Held ? "LAST GOOD" : _track.Stable(required) ? "STABLE" :
                 pose!=null ? "ACQUIRING" : "NO UNIQUE PATTERN")+$" N={_track.Count}";
            return _track.Current;
        }

        public bool Stable(int required) => _track.Stable(required);
        public bool Held => _track.Held;
    }
}
