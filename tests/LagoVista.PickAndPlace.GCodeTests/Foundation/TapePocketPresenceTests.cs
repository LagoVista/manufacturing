using System.Linq;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;
namespace LagoVista.PickAndPlace.GCodeTests
{
    public class TapePocketPresenceTests
    {
        private static double[] S(double value)=>Enumerable.Repeat(value,TapePocketPresence.FeatureCount).ToArray();
        [Test]
        public void RequiresBothLabeledReferences()
            => Assert.That(TapePocketPresence.Evaluate(S(.5),S(.5),null),Is.EqualTo(PocketPresenceDecision.Ambiguous));
        [Test]
        public void DistinguishesKnownExamples()
        {
            Assert.That(TapePocketPresence.Evaluate(S(.51),S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(TapePocketPresence.Evaluate(S(.21),S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.Empty));
        }
        [Test]
        public void RejectsOverlapAndNovelAppearance()
        {
            Assert.That(TapePocketPresence.Evaluate(S(.5),S(.5),S(.45)),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.Evaluate(S(.35),S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.Evaluate(S(.9),S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.Evaluate(S(double.NaN),S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.Ambiguous));
        }
    }
}
