using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    public class CameraExposureQualityTests
    {
        [TestCase(55, 75, 2, 3, true)]
        [TestCase(80, 110, 4, 5, true)]
        [TestCase(0, 0, 0, 0, false)]
        [TestCase(90, 110, 2, 3, false)]
        [TestCase(60, 150, 2, 3, false)]
        [TestCase(45, 120, 2, 3, false)]
        [TestCase(60, 80, 9, 3, false)]
        [TestCase(60, 80, 2, 13, false)]
        public void DiskExposureUsesStableDarkBackgroundNotWhiteReference(
            double median, double upper, double medianRange, double upperRange, bool expected)
        {
            Assert.That(CameraExposureQuality.IsDiskUsable(median, upper, medianRange, upperRange), Is.EqualTo(expected));
        }

        [Test]
        public void DiskRejectsNonFiniteMeasurements()
        {
            Assert.That(CameraExposureQuality.IsDiskUsable(double.NaN, 80, 2, 3), Is.False);
            Assert.That(CameraExposureQuality.IsDiskUsable(60, 80, double.PositiveInfinity, 3), Is.False);
        }

        [TestCase(64, 235, 3, 5)]
        [TestCase(35, 214, 4, 8)]
        [TestCase(83, 234, 9, 14)]
        public void AcceptsStableHighContrastScenesWithoutExactLevelMatch(
            double dark, double white, double darkRange, double whiteRange)
        {
            Assert.That(CameraExposureQuality.IsUsable(
                dark, white, darkRange, whiteRange), Is.True);
        }

        [TestCase(75, 170, 2, 3)]
        [TestCase(130, 244, 2, 3)]
        [TestCase(25, 255, 2, 3)]
        [TestCase(60, 235, 11, 5)]
        [TestCase(60, 235, 5, 16)]
        [TestCase(94, 215, 2, 3)]
        public void RejectsFlatClippedOrUnstableScenes(
            double dark, double white, double darkRange, double whiteRange)
        {
            Assert.That(CameraExposureQuality.IsUsable(
                dark, white, darkRange, whiteRange), Is.False);
        }

        [Test]
        public void RejectsInvalidMeasurement()
        {
            Assert.That(CameraExposureQuality.IsUsable(
                double.NaN, 235, 2, 3), Is.False);
            Assert.That(CameraExposureQuality.IsUsable(
                64, double.PositiveInfinity, 2, 3), Is.False);
        }
    }
}
