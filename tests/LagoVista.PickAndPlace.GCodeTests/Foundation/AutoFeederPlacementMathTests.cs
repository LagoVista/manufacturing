using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Models;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests
{
    public class AutoFeederPlacementMathTests
    {
        private static ComponentPackage Package(TapeSizes size=TapeSizes.EightMM,TapePitches pitch=TapePitches.FourMM)
            => new ComponentPackage { TapeSize=EntityHeader<TapeSizes>.Create(size),TapePitch=EntityHeader<TapePitches>.Create(pitch) };
        [TestCase(FeederRotations.Zero, 130)]
        [TestCase(FeederRotations.OneEighty, 70)]
        public void UsesRailPitchAndDirection(FeederRotations rotation, double expected)
        {
            Assert.That(AutoFeederPlacementMath.TryOrigin(new Point2D<double>(100, 20), 10, 4, 12, 15, rotation, out var origin), Is.True);
            Assert.That(origin.X, Is.EqualTo(expected));
            Assert.That(origin.Y, Is.EqualTo(20));
        }

        [Test]
        public void RejectsExclusiveEndAndUnsupportedRotation()
        {
            Assert.That(AutoFeederPlacementMath.ContainsSlot(10, 4, 14), Is.False);
            Assert.That(AutoFeederPlacementMath.ContainsSlot(10, 4, 13), Is.True);
            Assert.That(AutoFeederPlacementMath.TryOrigin(new Point2D<double>(100, 20), 10, 4, 12, 15, FeederRotations.Ninety, out _), Is.False);
        }

        [Test]
        public void BackfillsFirstSlotUsingNominalOffsetWithoutDoubleCounting()
        {
            Assert.That(AutoFeederPlacementMath.TryBackfillFirstSlot(new Point2D<double>(66,4),
                new Point2D<double>(9,7),new Point2D<double>(7,4),26,26,
                new Point2D<double>(500,500),out var origin),Is.True);
            Assert.That(origin.X,Is.EqualTo(68));
            Assert.That(origin.Y,Is.EqualTo(7));
            Assert.That(AutoFeederPlacementMath.TryBackfillFirstSlot(new Point2D<double>(66,4),
                new Point2D<double>(9,7),new Point2D<double>(7,4),35,26,
                new Point2D<double>(500,500),out _),Is.False);
        }

        [TestCase(FeederRotations.Zero, 7.5, 65.5)]
        [TestCase(FeederRotations.OneEighty, -7.5, -65.5)]
        public void NominalLandmarkUsesHalfInstalledWidthAndEnteredDistance(FeederRotations rotation, double x, double y)
        {
            Assert.That(AutoFeederPlacementMath.TryNominalLandmark(15,65.5,rotation,out var nominal),Is.True);
            Assert.That(nominal.X,Is.EqualTo(x));
            Assert.That(nominal.Y,Is.EqualTo(y));
            Assert.That(AutoFeederPlacementMath.TryBackfillFirstSlot(new Point2D<double>(100,100),
                new Point2D<double>(x+2,y+3),nominal,26,26,new Point2D<double>(500,500),out var rail),Is.True);
            Assert.That(rail.X,Is.EqualTo(102));
            Assert.That(rail.Y,Is.EqualTo(103));
            var measured = new Point2D<double>(100+x+2,100+y+3);
            var correction = measured - rail - nominal;
            Assert.That(correction.X,Is.EqualTo(0).Within(.000001));
            Assert.That(correction.Y,Is.EqualTo(0).Within(.000001));
        }

        [Test]
        public void RailBackfillUsesTemplateRatherThanPreviouslyCalibratedOffset()
        {
            var old = new Point2D<double>(66,4);
            var nominal = new Point2D<double>(5,65.5);
            var measured = new Point2D<double>(7,69);
            Assert.That(AutoFeederPlacementMath.TryBackfillFirstSlot(old, measured, nominal, 26,26,
                new Point2D<double>(500,500),out var rail),Is.True);
            Assert.That(rail.X,Is.EqualTo(68));
            Assert.That(rail.Y,Is.EqualTo(7.5));
            Assert.That(AutoFeederPlacementMath.TryOrigin(rail,26,12,35,15,FeederRotations.Zero,out var slot),Is.True);
            Assert.That(slot.X+nominal.X,Is.EqualTo(208));
            Assert.That(slot.Y+nominal.Y,Is.EqualTo(73));
            Assert.That((old+measured-rail).X,Is.EqualTo(nominal.X));
            Assert.That((old+measured-rail).Y,Is.EqualTo(nominal.Y));
        }

        [TestCase(FeederRotations.Zero, 96.5, 22.0)]
        [TestCase(FeederRotations.OneEighty, 103.5, 18.0)]
        public void TapeHoleApproachUsesV1PocketGeometryAndRailRotation(FeederRotations rotation, double x, double y)
        {
            Assert.That(AutoFeederPlacementMath.TryTapeHoleApproach(new Point2D<double>(100, 20), rotation, Package(), out var hole), Is.True);
            Assert.That(hole.X, Is.EqualTo(x));
            Assert.That(hole.Y, Is.EqualTo(y));
        }

        [TestCase(FeederRotations.Zero)]
        [TestCase(FeederRotations.OneEighty)]
        public void MeasuredTapeHolePredictsSamePhasePickup(FeederRotations rotation)
        {
            var nominal = new Point2D<double>(100, 20);
            Assert.That(AutoFeederPlacementMath.TryTapeHoleApproach(nominal, rotation, Package(), out var hole), Is.True);
            var measured = new Point2D<double>(hole.X + 0.3, hole.Y - 0.7);
            Assert.That(AutoFeederPlacementMath.TryPickupCandidates(measured, rotation, Package(), new Point2D<double>(200,200), out var candidates), Is.True);
            var pickup=candidates[0];
            Assert.That(pickup.X, Is.EqualTo(100.3).Within(.00001));
            Assert.That(pickup.Y, Is.EqualTo(19.3).Within(.00001));
        }

        [Test]
        public void TapeHolePickupRejectsOutsideWorkArea()
        {
            Assert.That(AutoFeederPlacementMath.TryPickupCandidates(new Point2D<double>(99, 20), FeederRotations.Zero, Package(), new Point2D<double>(100,100), out _), Is.False);
            Assert.That(AutoFeederPlacementMath.TryPickupCandidates(null, FeederRotations.Zero, Package(), new Point2D<double>(100,100), out _), Is.False);
        }

        [Test]
        public void TapeHoleApproachRejectsUnsupportedRotationAndInvalidPickup()
        {
            Assert.That(AutoFeederPlacementMath.TryTapeHoleApproach(new Point2D<double>(100, 20), FeederRotations.Ninety, Package(), out _), Is.False);
            Assert.That(AutoFeederPlacementMath.TryTapeHoleApproach(null, FeederRotations.Zero, Package(), out _), Is.False);
        }

        [TestCase(FeederRotations.Zero,21.5,18.5)]
        [TestCase(FeederRotations.OneEighty,18.5,21.5)]
        public void InitialTapeHoleSearchIsBoundedAlongTape(FeederRotations rotation,double firstY,double secondY)
        {
            var approach=new Point2D<double>(100,20);
            var area=new Point2D<double>(200,200);
            Assert.That(AutoFeederPlacementMath.TryTapeHoleSearchPoint(approach,rotation,0,4,area,out var nominal),Is.True);
            Assert.That(nominal.Y,Is.EqualTo(20));
            Assert.That(AutoFeederPlacementMath.TryTapeHoleSearchPoint(approach,rotation,1,4,area,out var first),Is.True);
            Assert.That(first.X,Is.EqualTo(100)); Assert.That(first.Y,Is.EqualTo(firstY));
            Assert.That(AutoFeederPlacementMath.TryTapeHoleSearchPoint(approach,rotation,2,4,area,out var second),Is.True);
            Assert.That(second.X,Is.EqualTo(100)); Assert.That(second.Y,Is.EqualTo(secondY));
            Assert.That(AutoFeederPlacementMath.TryTapeHoleSearchPoint(approach,rotation,3,4,area,out _),Is.False);
            Assert.That(AutoFeederPlacementMath.TryTapeHoleSearchPoint(new Point2D<double>(100,199.5),
                FeederRotations.Zero,1,4,area,out _),Is.False);
        }

        [Test]
        public void MidpointRecoveryAcceptsNearbyHoleWithoutRelaxingValidation()
        {
            var approach=new Point2D<double>(100,20);
            var area=new Point2D<double>(200,200);
            var search=new Point2D<double>(100,21.5);
            // Approximate screenshot geometry: 0.8 mm across, 2 mm along
            // the tape relative to the original estimate.
            var obs=new FiducialCircleObservation { OffsetXpx=8,OffsetYpx=-5,RadiusMm=.75 };
            Assert.That(AutoFeederPlacementMath.TryMeasureCalibrationHole(search,approach,search,
                obs,10,.5,1,area,3,false,out var target,out var residual),Is.True);
            Assert.That(target.X,Is.EqualTo(100.8).Within(.00001));
            Assert.That(target.Y,Is.EqualTo(22).Within(.00001));
            Assert.That(residual,Is.EqualTo(System.Math.Sqrt(.89)).Within(.00001));
            Assert.That(AutoFeederPlacementMath.TryMeasureCalibrationHole(search,approach,search,
                obs,10,.5,1,area,3,true,out _,out _),Is.False);
            obs.OffsetYpx=-15;
            Assert.That(AutoFeederPlacementMath.TryMeasureCalibrationHole(search,approach,search,
                obs,10,.5,1,area,2.5,false,out _,out _),Is.False);
        }

        [TestCase(4,12,2)]
        [TestCase(8,8,2)]
        [TestCase(2,12,1)]
        public void LandmarkSearchUsesConfiguredRadiusAndFrame(double radius,double frameWidth,double step)
        {
            var origin=new Point2D<double>(100,20);
            var area=new Point2D<double>(200,200);
            Assert.That(AutoFeederPlacementMath.TryLandmarkSearchPoint(origin,radius,frameWidth,1,area,out var left),Is.True);
            Assert.That(left.X,Is.EqualTo(100-step)); Assert.That(left.Y,Is.EqualTo(20));
            Assert.That(AutoFeederPlacementMath.TryLandmarkSearchPoint(origin,radius,frameWidth,2,area,out var right),Is.True);
            Assert.That(right.X,Is.EqualTo(100+step)); Assert.That(right.Y,Is.EqualTo(20));
            Assert.That(AutoFeederPlacementMath.TryLandmarkSearchPoint(origin,radius,frameWidth,3,area,out _),Is.False);
        }

        [Test]
        public void TapeHoleRadiusRespectsProfileAndSavedHoleIdentity()
        {
            Assert.That(AutoFeederPlacementMath.TapeHoleAcquisitionRadius(4,false),Is.EqualTo(4));
            Assert.That(AutoFeederPlacementMath.TapeHoleAcquisitionRadius(4,true),Is.EqualTo(2));
            Assert.That(AutoFeederPlacementMath.TapeHoleAcquisitionRadius(1,true),Is.EqualTo(1));
            Assert.That(AutoFeederPlacementMath.TryTapeHoleSearchPoint(new Point2D<double>(100,20),FeederRotations.Zero,1,1,
                new Point2D<double>(200,200),out var point),Is.True);
            Assert.That(point.Y,Is.EqualTo(21));
        }

        [Test]
        public void TapeShiftTranslatesCalibratedPickupWithoutChangingPhase()
        {
            var area=new Point2D<double>(200,200);
            var hole=new Point2D<double>(100,20);
            var pickup=new Point2D<double>(105.5,22);
            Assert.That(AutoFeederPlacementMath.TryTranslatePickup(hole,new Point2D<double>(100.1,20.75),
                pickup,area,out var corrected),Is.True);
            Assert.That(corrected.X,Is.EqualTo(105.6).Within(.00001));
            Assert.That(corrected.Y,Is.EqualTo(22.75).Within(.00001));
            Assert.That(AutoFeederPlacementMath.TryTranslatePickup(hole,new Point2D<double>(100,22),pickup,area,out _),Is.False);
        }

        [Test]
        public void OpticalResidualUsesCalibratedScaleAndInvertedImageY()
        {
            var p = new Point2D<double>(100, 20);
            var obs = new FiducialCircleObservation { OffsetXpx = 20, OffsetYpx = -10, RadiusMm = 1 };
            Assert.That(AutoFeederPlacementMath.TryMeasure(p, p, obs, 10, 5, .5, 2,
                new Point2D<double>(200, 200), out var target, out var residual), Is.True);
            Assert.That(target.X, Is.EqualTo(102));
            Assert.That(target.Y, Is.EqualTo(21));
            Assert.That(residual, Is.EqualTo(System.Math.Sqrt(5)).Within(.00001));
            Assert.That(AutoFeederPlacementMath.TryMeasure(p, p, obs, 10, 1, .5, 2,
                new Point2D<double>(200, 200), out _, out _), Is.False);
        }
        [Test]
        public void VerifiedPickupOffsetsAreLandmarkRelative()
        {
            Assert.That(AutoFeederPlacementMath.TryVerifiedPickupOffsets(
                new Point2D<double>(20,30),new Point2D<double>(16.5,12),
                new Point2D<double>(20.1,10),FeederRotations.Zero,Package(),new Point2D<double>(100,100),
                out var hole,out var pickup),Is.True);
            Assert.That(hole.X,Is.EqualTo(-3.5).Within(.001));
            Assert.That(hole.Y,Is.EqualTo(-18).Within(.001));
            Assert.That(pickup.X,Is.EqualTo(.1).Within(.001));
            Assert.That(pickup.Y,Is.EqualTo(-20).Within(.001));
        }
        [TestCase(FeederRotations.Zero,105.5,18,22)]
        [TestCase(FeederRotations.OneEighty,94.5,22,18)]
        public void TwelveMmEightPitchHasTwoPhases(FeederRotations rotation,double x,double y1,double y2)
        {
            var package=Package(TapeSizes.TwelveMM,TapePitches.EightMM);
            var area=new Point2D<double>(200,200);
            var hole=new Point2D<double>(100,20);
            Assert.That(AutoFeederPlacementMath.TryPickupCandidates(hole,rotation,package,area,out var points),Is.True);
            Assert.That(points.Length,Is.EqualTo(2));
            Assert.That(points[0].X,Is.EqualTo(x)); Assert.That(points[0].Y,Is.EqualTo(y1));
            Assert.That(points[1].X,Is.EqualTo(x)); Assert.That(points[1].Y,Is.EqualTo(y2));
            Assert.That(AutoFeederPlacementMath.MatchesPickupPhase(hole,points[1],rotation,package,area),Is.True);
            Assert.That(AutoFeederPlacementMath.MatchesPickupPhase(hole,new Point2D<double>(x,20),rotation,package,area),Is.False);
        }

        [Test]
        public void PackageOffsetsAndCustomPitchOverrideDefaults()
        {
            var package=Package(TapeSizes.TwelveMM,TapePitches.FourMM);
            package.CustomTapePitch=8; package.XOffsetFromReferenceHole=1; package.YOffsetFromReferenceHole=5.3;
            Assert.That(AutoFeederPlacementMath.TryTapeGeometry(package,out var pitch,out var along,out var across),Is.True);
            Assert.That(pitch,Is.EqualTo(8)); Assert.That(along,Is.EqualTo(1)); Assert.That(across,Is.EqualTo(5.3));
            Assert.That(AutoFeederPlacementMath.TryPickupCandidates(new Point2D<double>(20,20),FeederRotations.Zero,package,
                new Point2D<double>(100,100),out var points),Is.True);
            Assert.That(points[0].Y,Is.EqualTo(19)); Assert.That(points[1].Y,Is.EqualTo(23));
            Assert.That(AutoFeederPlacementMath.TryTapeGeometry(new ComponentPackage(),out _,out _,out _),Is.False);
        }
        [Test]
        public void VerifiedPickupOffsetsRejectAdjacentPocket()
        {
            Assert.That(AutoFeederPlacementMath.TryVerifiedPickupOffsets(
                new Point2D<double>(20,30),new Point2D<double>(16.5,12),
                new Point2D<double>(20,14),FeederRotations.Zero,Package(),new Point2D<double>(100,100),
                out _,out _),Is.False);
        }
    }
}
