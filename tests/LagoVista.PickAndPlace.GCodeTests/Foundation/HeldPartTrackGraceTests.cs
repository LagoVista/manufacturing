using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    public class HeldPartTrackGraceTests
    {
        [Test]
        public void StableTrackSurvivesTwoMissesThenRecovers()
        {
            var grace = new HeldPartTrackGrace();
            grace.Accepted(1000);
            Assert.That(grace.TryHold(true, 1050), Is.True);
            Assert.That(grace.TryHold(true, 1100), Is.True);
            Assert.That(grace.Misses, Is.EqualTo(2));
            Assert.That(grace.CanContinue(1150), Is.True);
            grace.Accepted(1150);
            Assert.That(grace.Misses, Is.Zero);
            Assert.That(grace.TryHold(true, 1200), Is.True);
        }

        [Test]
        public void ThirdMissExpiresTrack()
        {
            var grace = new HeldPartTrackGrace();
            grace.Accepted(1000);
            Assert.That(grace.TryHold(true, 1050), Is.True);
            Assert.That(grace.TryHold(true, 1100), Is.True);
            Assert.That(grace.TryHold(true, 1150), Is.False);
            Assert.That(grace.CanContinue(1200), Is.False);
        }

        [Test]
        public void TimeLimitAndExplicitResetExpireTrack()
        {
            var grace = new HeldPartTrackGrace();
            grace.Accepted(1000);
            Assert.That(grace.TryHold(true, 1351), Is.False);
            grace.Accepted(2000);
            Assert.That(grace.CanContinue(2351), Is.False);
            grace.Accepted(3000);
            grace.Reset();
            Assert.That(grace.TryHold(true, 3050), Is.False);
        }

        [Test]
        public void AcquiringTrackCannotHoldMiss()
        {
            var grace = new HeldPartTrackGrace();
            grace.Accepted(1000);
            Assert.That(grace.TryHold(false, 1050), Is.False);
        }
    }
}
