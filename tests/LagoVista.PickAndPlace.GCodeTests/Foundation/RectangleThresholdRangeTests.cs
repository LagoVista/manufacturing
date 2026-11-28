using LagoVista.PickAndPlace.Models;
using NUnit.Framework;
namespace LagoVista.PickAndPlace.GCodeTests
{
    public class RectangleThresholdRangeTests
    {
        private static RectangleThresholdSample S(int t,double x=0,double a=0)
            =>new RectangleThresholdSample(t,x,0,2,1.25,a);
        [Test]
        public void SelectsMiddleOfWidestRange()
        {
            var r=RectangleThresholdRange.Select(new[]{null,S(80),S(88),S(96),S(104),S(112),null},8,true);
            Assert.That(r.Minimum,Is.EqualTo(80)); Assert.That(r.Maximum,Is.EqualTo(112)); Assert.That(r.Selected.Threshold,Is.EqualTo(96));
        }
        [Test]
        public void MissingTrialBreaksRange()
            =>Assert.That(RectangleThresholdRange.Select(new[]{S(80),S(88),null,S(104),S(112)},8,false),Is.Null);
        [Test]
        public void RejectsCompetingCenters()
            =>Assert.That(RectangleThresholdRange.Select(new[]{S(80),S(88),S(96),null,S(112,0.4),S(120,0.4),S(128,0.4)},8,false),Is.Null);
        [Test]
        public void InspectionRequiresAngleConsistency()
        {
            var samples=new[]{S(80,0,0),S(88,0,12),S(96,0,0)};
            Assert.That(RectangleThresholdRange.Select(samples,8,true),Is.Null);
            Assert.That(RectangleThresholdRange.Select(samples,8,false),Is.Not.Null);
        }
        [Test]
        public void WhiteTapeOriginalSweepRetainsAllFiveMatches()
        {
            var samples=new[]{
                new RectangleThresholdSample(104,.094,-.032,2.545,1.745,179.42),
                new RectangleThresholdSample(112,.099,-.033,2.574,1.760,0),
                new RectangleThresholdSample(120,.105,-.039,2.629,1.793,0),
                new RectangleThresholdSample(128,.105,-.033,2.651,1.826,0),
                new RectangleThresholdSample(136,.111,-.033,2.712,1.869,178.95)};
            var r=RectangleThresholdRange.Select(samples,8,false);
            Assert.That(r.Minimum,Is.EqualTo(104));
            Assert.That(r.Maximum,Is.EqualTo(136));
            Assert.That(r.Selected.Threshold,Is.EqualTo(120));
        }
        [Test]
        public void WhiteTapeAdjustedContrastSweepRetainsAllSevenMatches()
        {
            var samples=new[]{
                new RectangleThresholdSample(80,.095,-.002,2.517,1.723,179.49),
                new RectangleThresholdSample(88,.094,-.011,2.541,1.738,0),
                new RectangleThresholdSample(96,.094,-.006,2.563,1.749,0),
                new RectangleThresholdSample(104,.105,-.006,2.607,1.771,0),
                new RectangleThresholdSample(112,.094,-.006,2.629,1.793,0),
                new RectangleThresholdSample(120,.110,-.006,2.662,1.815,0),
                new RectangleThresholdSample(128,.110,-.006,2.706,1.859,0)};
            var r=RectangleThresholdRange.Select(samples,8,false);
            Assert.That(r.Minimum,Is.EqualTo(80));
            Assert.That(r.Maximum,Is.EqualTo(128));
            Assert.That(r.Selected.Threshold,Is.EqualTo(104));
        }
        [Test]
        public void PocketCenterGateRejectsDriftDespiteValidDimensions()
        {
            var samples=new[]{S(80,0),S(88,.04),S(96,.08)};
            Assert.That(RectangleThresholdRange.Select(samples,8,false),Is.Null);
        }
        [Test]
        public void DifferentSizeTargetsWithSameCenterRemainAmbiguous()
        {
            var samples=new[]{S(80),S(88),S(96),null,
                new RectangleThresholdSample(112,0,0,2.4,1.6,0),
                new RectangleThresholdSample(120,0,0,2.4,1.6,0),
                new RectangleThresholdSample(128,0,0,2.4,1.6,0)};
            Assert.That(RectangleThresholdRange.Select(samples,8,false),Is.Null);
        }
        [Test]
        public void SweepCoversFullTuningDomain()
        {
            var values=System.Linq.Enumerable.ToArray(RectangleThresholdRange.SweepThresholds);
            Assert.That(values.Length,Is.EqualTo(31));
            Assert.That(values[0],Is.EqualTo(8));
            Assert.That(values[30],Is.EqualTo(248));
        }
        [Test]
        public void LiveTrackNormalizesSwappedOpenCvAxesBeforeAveraging()
        {
            var center = new System.Drawing.PointF(100,100);
            var a = new Emgu.CV.Structure.RotatedRect(center,new System.Drawing.SizeF(260,170),0);
            var b = new Emgu.CV.Structure.RotatedRect(center,new System.Drawing.SizeF(170,260),90);
            var track = new MVLocatedRectangle(LagoVista.Manufacturing.Models.CameraTypes.Position,
                new LagoVista.Core.Models.Drawing.Point2D<int>(100,100),100,.075,5);
            for(var i=0;i<24;i++)
                track.Add(MVLocatedRectangle.AlignLongAxis(i%2==0?a:b,0));
            Assert.That(track.RotatedRect.Size.Width,Is.EqualTo(260).Within(.001));
            Assert.That(track.RotatedRect.Size.Height,Is.EqualTo(170).Within(.001));
            Assert.That(track.Angle,Is.EqualTo(0).Within(.001));
            Assert.That(track.Centered,Is.True);
            Assert.That(track.Stabilized,Is.True);
        }
        [TestCase(179,1,181)]
        [TestCase(1,179,-1)]
        [TestCase(89,-89,91)]
        public void LiveTrackUnwrapsEquivalentHalfTurnAngles(double reference,double angle,double expected)
        {
            var rect = new Emgu.CV.Structure.RotatedRect(new System.Drawing.PointF(100,100),
                new System.Drawing.SizeF(260,170),(float)angle);
            var aligned = MVLocatedRectangle.AlignLongAxis(rect,reference);
            Assert.That(aligned.Angle,Is.EqualTo(expected).Within(.001));
        }
        [Test]
        public void HalfTurnAxesAreEquivalent()
            =>Assert.That(RectangleThresholdRange.Select(new[]{S(80,0,179),S(88,0,1),S(96,0,0)},8,true),Is.Not.Null);
    }
}
