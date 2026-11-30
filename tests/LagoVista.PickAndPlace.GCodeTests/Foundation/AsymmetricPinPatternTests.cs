using System;
using System.Linq;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    public class AsymmetricPinPatternTests
    {
        private static AsymmetricPinPattern.Pin[] Pins(int count,double angle)
        {
            var rad=angle*Math.PI/180;
            var raw=count==3 ? new[]{(-0.85,-0.95),(-0.85,0.95),(0.85,0.0)}
                : new[]{(-0.85,-0.95),(-0.85,0.95),(0.85,-0.95),(0.85,0.0),(0.85,0.95)};
            return raw.Select(p=>new AsymmetricPinPattern.Pin(
                0.12+p.Item1*Math.Cos(rad)-p.Item2*Math.Sin(rad),
                -0.09+p.Item1*Math.Sin(rad)+p.Item2*Math.Cos(rad),angle)).Reverse().ToArray();
        }
        [TestCase(3,0)][TestCase(3,45)][TestCase(3,180)][TestCase(3,270)]
        [TestCase(5,0)][TestCase(5,45)][TestCase(5,90)][TestCase(5,180)][TestCase(5,359)]
        public void ResolvesDirectedOrientationAndCenter(int count,double angle)
        {
            var pose=AsymmetricPinPattern.Fit(Pins(count,angle),count);
            Assert.That(pose,Is.Not.Null);
            Assert.That(pose.X,Is.EqualTo(0.12).Within(0.001));
            Assert.That(pose.Y,Is.EqualTo(-0.09).Within(0.001));
            Assert.That(AsymmetricPinPattern.AngleDelta(pose.Angle,angle),Is.EqualTo(0).Within(0.001));
        }
        [Test]
        public void NearlyEquilateralThreePinPatternNeedsDirectionalEvidence()
        {
            var pins=Pins(3,0).Select(p=>new AsymmetricPinPattern.Pin(p.X,p.Y)).ToArray();
            Assert.That(AsymmetricPinPattern.Fit(pins,3),Is.Null);
            Assert.That(AsymmetricPinPattern.Fit(Pins(3,0),3),Is.Not.Null);
        }

        [Test]
        public void RejectsMissingExtraOrMisalignedPins()
        {
            var pins=Pins(5,0);
            Assert.That(AsymmetricPinPattern.Fit(pins.Take(4).ToArray(),5),Is.Null);
            Assert.That(AsymmetricPinPattern.Fit(pins.Append(new AsymmetricPinPattern.Pin(0,0)).ToArray(),5),Is.Null);
            pins[1]=new AsymmetricPinPattern.Pin(0.3,0.6);
            Assert.That(AsymmetricPinPattern.Fit(pins,5),Is.Null);
        }
        [Test]
        public void SmoothsAcross360WithoutLosingDirectedPolarityAndHoldsMiss()
        {
            var track=new AsymmetricPinTrack();
            track.Observe(AsymmetricPinPattern.Fit(Pins(5,359),5),3,1000);
            track.Observe(AsymmetricPinPattern.Fit(Pins(5,0),5),3,1050);
            track.Observe(AsymmetricPinPattern.Fit(Pins(5,1),5),3,1100);
            Assert.That(track.Stable(3),Is.True);
            Assert.That(AsymmetricPinPattern.AngleDelta(track.Current.Angle,0),Is.EqualTo(0).Within(0.01));
            track.Observe(null,3,1150);
            Assert.That(track.Held,Is.True);
            Assert.That(track.Stable(3),Is.False);
            track.Observe(AsymmetricPinPattern.Fit(Pins(5,0),5),3,1200);
            Assert.That(track.Count,Is.EqualTo(4));
            Assert.That(track.Stable(3),Is.True);
            track.Reset();
            track.Observe(AsymmetricPinPattern.Fit(Pins(5,180),5),3,1250);
            Assert.That(track.Count,Is.EqualTo(1));
        }
        [Test]
        public void OnlyKnownAsymmetricPackagesOptIn()
        {
            Assert.That(AsymmetricPinPattern.PinCountForPackage("sot233"),Is.EqualTo(3));
            Assert.That(AsymmetricPinPattern.PinCountForPackage("sot235"),Is.EqualTo(5));
            Assert.That(AsymmetricPinPattern.PinCountForPackage("sot236"),Is.Zero);
            Assert.That(AsymmetricPinPattern.PinCountForPackage("0805"),Is.Zero);
        }
    }
}
