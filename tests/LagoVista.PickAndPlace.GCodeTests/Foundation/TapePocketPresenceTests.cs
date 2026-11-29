using System.Linq;
using System.Collections.Generic;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;
namespace LagoVista.PickAndPlace.GCodeTests
{
    public class TapePocketPresenceTests
    {
        private static double[] S(double value)=>Enumerable.Repeat(value,TapePocketPresence.FeatureCount).ToArray();
        [Test]
        public void PackageDefaultsSharedAcrossComponents()
        {
            var p=new[]{new PocketAppearanceReference{Context="white",Occupied=S(.5),Empty=S(.2)}};
            var reference=PocketAppearanceReference.Resolve(null,p,"white",out var source);
            Assert.That(source,Is.EqualTo("package"));
            Assert.That(TapePocketPresence.Evaluate(S(.51),reference.Occupied,reference.Empty),Is.EqualTo(PocketPresenceDecision.Present));
        }
        [Test]
        public void ComponentOverrideInheritsMissingEmptyLabel()
        {
            var p=new[]{new PocketAppearanceReference{Context="white",Occupied=S(.5),Empty=S(.2)}};
            var c=new[]{new PocketAppearanceReference{Context="white",Occupied=S(.8)}};
            var reference=PocketAppearanceReference.Resolve(c,p,"white",out _);
            Assert.That(reference.Occupied[0],Is.EqualTo(.8));
            Assert.That(reference.Empty[0],Is.EqualTo(.2));
            Assert.That(TapePocketPresence.Evaluate(S(.51),reference.Occupied,reference.Empty),Is.EqualTo(PocketPresenceDecision.Ambiguous));
        }
        [Test]
        public void TapeContextsNeverCrossFallback()
        {
            var p=new[]{new PocketAppearanceReference{Context="white",Occupied=S(.5),Empty=S(.2)}};
            var reference=PocketAppearanceReference.Resolve(null,p,"black",out _);
            Assert.That(TapePocketPresence.Evaluate(S(.5),reference.Occupied,reference.Empty),Is.EqualTo(PocketPresenceDecision.Ambiguous));
        }
        [Test]
        public void TeachingPreservesOtherLabelsAndContexts()
        {
            var p=new List<PocketAppearanceReference>();
            PocketAppearanceReference.Teach(p,new PocketAppearanceTeaching{Context="white",Occupied=true,Sample=S(.5)});
            PocketAppearanceReference.Teach(p,new PocketAppearanceTeaching{Context="black",Occupied=true,Sample=S(.8)});
            PocketAppearanceReference.Teach(p,new PocketAppearanceTeaching{Context="white",Occupied=false,Sample=S(.2)});
            Assert.That(p.Count,Is.EqualTo(2));
            Assert.That(PocketAppearanceReference.Find(p,"white").Occupied[0],Is.EqualTo(.5));
            Assert.That(PocketAppearanceReference.Find(p,"white").Empty[0],Is.EqualTo(.2));
            Assert.That(PocketAppearanceReference.Find(p,"black").Occupied[0],Is.EqualTo(.8));
        }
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
