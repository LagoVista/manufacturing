using System;
using LagoVista.Core.Models.Drawing;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests
{
    public class PocketCalibrationObservationTests
    {
        private readonly DateTimeOffset _now=new DateTimeOffset(2026,11,28,0,0,0,TimeSpan.Zero);
        private static Point2D<double> P(double x,double y)=>new Point2D<double>(x,y);
        private PocketCalibrationObservation O(double x=10,double y=-5,int count=10,int age=0,long epoch=1,bool pocket=true)
            =>new PocketCalibrationObservation(epoch,_now.AddMilliseconds(-age),"cam","pocket",100,x,y,count,
                pocket?ComponentRectangleExpectation.ForPocket("0805",2,1.25,2.6,1.7):new ComponentRectangleExpectation("0805",2,1.25));
        private bool Try(PocketCalibrationObservation o,out Point2D<double> target,out double residual)
            =>PocketCalibrationObservation.TryTarget(o,1,_now.AddSeconds(-3),_now,"cam","pocket",100,5,P(10,10),P(10,10),P(100,100),out target,out residual);
        [Test]
        public void UsesTopCameraSigns()
        {
            Assert.That(Try(O(),out var target,out var residual),Is.True);
            Assert.That(target.X,Is.EqualTo(10.1).Within(.0001));
            Assert.That(target.Y,Is.EqualTo(10.05).Within(.0001));
            Assert.That(residual,Is.EqualTo(Math.Sqrt(.0125)).Within(.0001));
        }
        [TestCase(2, -8, true)]
        [TestCase(15, 0, true)]
        [TestCase(11, 11, false)]
        [TestCase(16, 0, false)]
        public void PocketCenteringUsesPointFifteenMmRadialTolerance(double x, double y, bool accepted)
        {
            Assert.That(Try(O(x:x,y:y),out _,out var residual),Is.True);
            Assert.That(residual<=PocketCalibrationObservation.CenterToleranceMm,Is.EqualTo(accepted));
        }
        [Test]
        public void RejectsStaleUnstableAndWrongEpoch()
        {
            Assert.That(Try(O(age:2500),out _,out _),Is.False);
            Assert.That(Try(O(count:4),out _,out _),Is.False);
            Assert.That(Try(O(epoch:2),out _,out _),Is.False);
            Assert.That(Try(O(pocket:false),out _,out _),Is.False);
        }
        [Test]
        public void RejectsUnboundedAndInvalidCorrections()
        {
            Assert.That(Try(O(x:100,y:100),out _,out _),Is.False);
            Assert.That(Try(O(x:double.NaN),out _,out _),Is.False);
        }
        [Test]
        public void RejectsCorrectionOutsideWorkAreaOrApproach()
        {
            Assert.That(PocketCalibrationObservation.TryTarget(O(),1,_now.AddSeconds(-3),_now,"cam","pocket",100,5,P(99.95,10),P(99.95,10),P(100,100),out _,out _),Is.False);
            Assert.That(PocketCalibrationObservation.TryTarget(O(),1,_now.AddSeconds(-3),_now,"cam","pocket",100,5,P(10.95,10),P(10,10),P(100,100),out _,out _),Is.False);
        }
    }
}
