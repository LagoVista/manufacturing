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
        public void HalfTurnAxesAreEquivalent()
            =>Assert.That(RectangleThresholdRange.Select(new[]{S(80,0,179),S(88,0,1),S(96,0,0)},8,true),Is.Not.Null);
    }
}
