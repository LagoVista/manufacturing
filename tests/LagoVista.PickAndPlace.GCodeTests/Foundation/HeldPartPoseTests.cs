using LagoVista.PickAndPlace.Models;
using NUnit.Framework;
using System;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    public class HeldPartPoseTests
    {
        [TestCase(356,86,1)]
        [TestCase(4,274,-1)]
        [TestCase(0,180,0)]
        public void ProbeVerifiesSign(double before,double after,int sign)
            => Assert.That(HeldPartRotation.ProbeSign(before,after),Is.EqualTo(sign));
        [TestCase(356,0,1,4)]
        [TestCase(4,0,-1,4)]
        [TestCase(179,180,1,1)]
        public void CorrectionTakesShortestPath(double current,double target,int sign,double correction)
            => Assert.That(HeldPartRotation.Correction(current,target,sign),Is.EqualTo(correction).Within(0.001));
        [Test]
        public void PoseRejectsOldOrDifferentContext()
        {
            var e = ComponentRectangleExpectation.ForInspection("id","sot235",2.8,2.9);
            var now=DateTimeOffset.UtcNow;
            var p=new HeldPartPose(e,0.1,0.2,359,now);
            Assert.That(p.Fresh(e,now.AddMilliseconds(200)),Is.True);
            Assert.That(p.Fresh(e,now.AddMilliseconds(351)),Is.False);
            Assert.That(p.Fresh(ComponentRectangleExpectation.ForInspection("id","sot235",2.8,2.9),now),Is.False);
        }
    }
}
