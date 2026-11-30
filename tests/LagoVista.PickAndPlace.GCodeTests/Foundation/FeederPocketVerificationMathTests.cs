using LagoVista.PickAndPlace.Models;
using NUnit.Framework;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    public class FeederPocketVerificationMathTests
    {
        [TestCase(1, 1, 30, PocketPresenceDecision.Empty, true, 2)]
        [TestCase(1, 10, 30, PocketPresenceDecision.Empty, true, 11)]
        [TestCase(1, 11, 30, PocketPresenceDecision.Empty, false, 0)]
        [TestCase(5, 6, 6, PocketPresenceDecision.Empty, false, 0)]
        [TestCase(5, 4, 30, PocketPresenceDecision.Empty, false, 0)]
        [TestCase(5, 5, 30, PocketPresenceDecision.Ambiguous, false, 0)]
        [TestCase(5, 5, 30, PocketPresenceDecision.CameraUnavailable, false, 0)]
        [TestCase(5, 5, 30, PocketPresenceDecision.Present, false, 0)]
        public void SearchAdvancesOnlyVerifiedEmptyWithinCapacityAndLimit(int start, int index,
            int capacity, PocketPresenceDecision decision, bool allowed, int expected)
        {
            Assert.That(FeederPocketVerificationMath.TryAdvanceSearch(start, index, capacity, decision,
                out var next), Is.EqualTo(allowed));
            Assert.That(next, Is.EqualTo(expected));
        }

        [TestCase(1, 30, false, 1)]
        [TestCase(2, 30, false, 2)]
        [TestCase(2, 30, true, 1)]
        [TestCase(30, 30, false, 30)]
        [TestCase(30, 30, true, 29)]
        public void ChoosesCurrentOrPreviousWithoutChangingState(
            int currentIndex, int capacity, bool preceding, int expected)
        {
            Assert.That(FeederPocketVerificationMath.TryGetInspectionIndex(
                currentIndex, capacity, preceding, out var index), Is.True);
            Assert.That(index, Is.EqualTo(expected));
        }

        [TestCase(1, 30, true)]
        [TestCase(0, 30, false)]
        [TestCase(31, 30, false)]
        [TestCase(2, 0, false)]
        [TestCase(-1, 30, true)]
        public void RejectsAbsentPrecedingOrOutOfRangeIndices(
            int currentIndex, int capacity, bool preceding)
        {
            Assert.That(FeederPocketVerificationMath.TryGetInspectionIndex(
                currentIndex, capacity, preceding, out var index), Is.False);
            Assert.That(index, Is.EqualTo(0));
        }
    }
}
