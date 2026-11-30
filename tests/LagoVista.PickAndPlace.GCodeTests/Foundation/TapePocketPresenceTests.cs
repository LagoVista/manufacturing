using System.Linq;
using System.Collections.Generic;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;
using System.Threading;
using System.Threading.Tasks;
namespace LagoVista.PickAndPlace.GCodeTests
{
    public class TapePocketPresenceTests
    {
        private static double[] S(double value)=>Enumerable.Repeat(value,TapePocketPresence.FeatureCount).ToArray();
        [TestCase(true, PocketPresenceDecision.Ambiguous, PocketOperatorChoice.Present, PocketPresenceDecision.Present, 1)]
        [TestCase(true, PocketPresenceDecision.Ambiguous, PocketOperatorChoice.EmptyAdvance, PocketPresenceDecision.Empty, 1)]
        [TestCase(true, PocketPresenceDecision.Ambiguous, PocketOperatorChoice.Abort, PocketPresenceDecision.OperatorAborted, 1)]
        [TestCase(false, PocketPresenceDecision.Ambiguous, PocketOperatorChoice.EmptyAdvance, PocketPresenceDecision.CameraUnavailable, 0)]
        [TestCase(true, PocketPresenceDecision.Present, PocketOperatorChoice.Abort, PocketPresenceDecision.Present, 0)]
        [TestCase(true, PocketPresenceDecision.Empty, PocketOperatorChoice.Present, PocketPresenceDecision.Empty, 0)]
        [TestCase(true, PocketPresenceDecision.CameraUnavailable, PocketOperatorChoice.Present, PocketPresenceDecision.CameraUnavailable, 0)]
        public async Task SharedDecisionAsksOnlyForUnknownVerifiedPocket(bool geometry,
            PocketPresenceDecision optical, PocketOperatorChoice answer, PocketPresenceDecision expected, int prompts)
        {
            var calls=0;
            var result=await TapePocketPresence.ResolveUnknownAsync(geometry,optical,
                ()=> { calls++; return Task.FromResult(answer); },CancellationToken.None);
            Assert.That(result,Is.EqualTo(expected));
            Assert.That(calls,Is.EqualTo(prompts));
        }

        [TestCase(PocketOperatorChoice.Present, PocketPresenceDecision.Present)]
        [TestCase(PocketOperatorChoice.EmptyAdvance, PocketPresenceDecision.Empty)]
        [TestCase(PocketOperatorChoice.Abort, PocketPresenceDecision.OperatorAborted)]
        public async Task SupervisedIndexSearchCanIdentifyPocketWithoutOpticalGeometry(
            PocketOperatorChoice answer, PocketPresenceDecision expected)
        {
            var calls=0;
            var result=await TapePocketPresence.ResolveUnknownAsync(false, PocketPresenceDecision.CameraUnavailable,
                ()=> { calls++; return Task.FromResult(answer); },CancellationToken.None,
                allowManualPocketIdentification:true);
            Assert.That(result,Is.EqualTo(expected));
            Assert.That(calls,Is.EqualTo(1));
            Assert.That(TapePocketPresence.AllowsSupervisedPickup(false,result),Is.False);
        }

        [Test]
        public void SharedConsensusRequiresThreeConsistentSamples()
        {
            Assert.That(TapePocketPresence.EvaluateConsensus(new[]{S(.5),S(.5),S(.5)},S(.5),S(.2)),
                Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(TapePocketPresence.EvaluateConsensus(new[]{S(.2),S(.2),S(.2)},S(.5),S(.2)),
                Is.EqualTo(PocketPresenceDecision.Empty));
            Assert.That(TapePocketPresence.EvaluateConsensus(new[]{S(.2),S(.5),S(.2)},S(.5),S(.2)),
                Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.EvaluateConsensus(new[]{S(.5),S(.5)},S(.5),S(.2)),
                Is.EqualTo(PocketPresenceDecision.Ambiguous));
        }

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
        public void LivePreviewRequiresDistinctFramesAndTracksChangedPocket()
        {
            var tracker=new LivePocketPresenceTracker();
            var start=System.DateTimeOffset.UtcNow;
            PocketCalibrationObservation F(int n,double value)=>new PocketCalibrationObservation(1,start.AddMilliseconds(n*100),
                "camera","profile",100,0,0,5,null,S(value));
            PocketPresenceDecision Observe(int n,double value)=>tracker.Observe(F(n,value),start.AddMilliseconds(n*100),"context",S(.5),S(.2));
            Assert.That(Observe(1,.5),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
            Assert.That(Observe(1,.5),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
            Assert.That(Observe(2,.5),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
            Assert.That(Observe(3,.5),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(Observe(4,.2),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(Observe(5,.2),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(Observe(6,.2),Is.EqualTo(PocketPresenceDecision.Empty));
            Assert.That(tracker.Observe(null,start.AddSeconds(1),"context",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.CameraUnavailable));
            Assert.That(Observe(7,.5),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
        }

        [Test]
        public void LivePreviewRejectsStaleFramesAndResetsOnContextChange()
        {
            var tracker=new LivePocketPresenceTracker();
            var start=System.DateTimeOffset.UtcNow;
            PocketCalibrationObservation F(int n)=>new PocketCalibrationObservation(1,start.AddMilliseconds(n*100),
                "camera","profile",100,0,0,5,null,S(.5));
            for(int n=1;n<=3;n++) tracker.Observe(F(n),start.AddMilliseconds(n*100),"a",S(.5),S(.2));
            Assert.That(tracker.Observe(F(4),start.AddMilliseconds(400),"b",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
            Assert.That(tracker.Observe(F(4),start.AddSeconds(4),"b",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.CameraUnavailable));
        }

        [Test]
        public void LivePreviewBridgesShortDropoutWithoutCountingItAsEvidence()
        {
            var tracker=new LivePocketPresenceTracker();
            var start=System.DateTimeOffset.UtcNow;
            PocketCalibrationObservation F(int n,double value)=>new PocketCalibrationObservation(1,start.AddMilliseconds(n*100),
                "camera","profile",100,0,0,5,null,S(value));
            PocketPresenceDecision Observe(int n,double value)=>tracker.Observe(F(n,value),start.AddMilliseconds(n*100),"a",S(.5),S(.2));
            for(int n=1;n<=3;n++) Observe(n,.5);
            Assert.That(tracker.Observe(null,start.AddMilliseconds(400),"a",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(Observe(5,.5),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(tracker.Observe(null,start.AddMilliseconds(801),"a",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.CameraUnavailable));
            Assert.That(Observe(9,.2),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
            Assert.That(Observe(10,.2),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
            Assert.That(Observe(11,.2),Is.EqualTo(PocketPresenceDecision.Empty));
        }

        [Test]
        public void LivePreviewDoesNotHoldThroughContextChangeResetOrStoppedStream()
        {
            var tracker=new LivePocketPresenceTracker();
            var start=System.DateTimeOffset.UtcNow;
            PocketCalibrationObservation F(int n,long epoch=1)=>new PocketCalibrationObservation(epoch,start.AddMilliseconds(n*100),
                "camera","profile",100,0,0,5,null,S(.5));
            void Acquire()
            {
                tracker.Reset();
                for(int n=1;n<=3;n++) tracker.Observe(F(n),start.AddMilliseconds(n*100),"a",S(.5),S(.2));
            }
            Acquire();
            Assert.That(tracker.Observe(null,start.AddMilliseconds(400),"b",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.CameraUnavailable));
            Acquire();
            Assert.That(tracker.Observe(F(4,2),start.AddMilliseconds(400),"a",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
            Acquire();
            tracker.Reset();
            Assert.That(tracker.Observe(null,start.AddMilliseconds(400),"a",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.CameraUnavailable));
            Acquire();
            Assert.That(tracker.Observe(F(3),start.AddMilliseconds(601),"a",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.CameraUnavailable));
            Assert.That(tracker.Observe(F(7),start.AddMilliseconds(700),"a",S(.5),S(.2)),Is.EqualTo(PocketPresenceDecision.AwaitingEvidence));
        }

        [Test]
        public void LivePreviewDiagnosticsIdentifyOverlapMismatchAndUnstableAppearance()
        {
            Assert.That(TapePocketPresence.DescribeMatch(S(.5),S(.5),null),Does.Contain("Both compatible references"));
            Assert.That(TapePocketPresence.DescribeMatch(S(.5),S(.5),S(.45)),Does.Contain("References overlap"));
            var tracker=new LivePocketPresenceTracker();
            var start=System.DateTimeOffset.UtcNow;
            PocketPresenceDecision Observe(int n,double value)=>tracker.Observe(
                new PocketCalibrationObservation(1,start.AddMilliseconds(n*100),"camera","profile",100,0,0,5,null,S(value)),
                start.AddMilliseconds(n*100),"a",S(.5),S(.2));
            for(int n=1;n<=3;n++) Observe(n,.35);
            Assert.That(tracker.Diagnostic,Does.Contain("No confident match"));
            Assert.That(tracker.Diagnostic,Does.Contain("Match max occupied 0.090 / empty 0.090"));
            Assert.That(Observe(4,.5),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(tracker.Diagnostic,Does.Contain("Unstable appearance"));
            Observe(5,.5);
            Assert.That(Observe(6,.5),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(tracker.Diagnostic,Does.Not.Contain("Unstable appearance"));
            tracker.Observe(null,start.AddMilliseconds(700),"a",S(.5),S(.2));
            Assert.That(tracker.Diagnostic,Does.Contain("dropout"));
        }

        [Test]
        public void DistinguishesLowContrastReferencesWithoutAcceptingMidpoint()
        {
            var occupied=S(.500);
            var empty=S(.412);
            Assert.That(TapePocketPresence.Evaluate(S(.490),occupied,empty),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(TapePocketPresence.Evaluate(S(.422),occupied,empty),Is.EqualTo(PocketPresenceDecision.Empty));
            Assert.That(TapePocketPresence.Evaluate(S(.456),occupied,empty),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.Evaluate(S(.470),occupied,empty),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(TapePocketPresence.Evaluate(S(.464),occupied,empty),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.Evaluate(S(.500),occupied,S(.445)),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.DescribeMatch(S(.490),occupied,empty),Does.Contain("Match max occupied 0.035 / empty 0.026"));
        }

        [Test]
        public void OccupiedTrialToleranceDoesNotRelaxEmptyClassification()
        {
            var occupied=S(.500);
            var empty=S(.428);
            // 0.025 from occupied, beyond the former 0.0216 gate.
            Assert.That(TapePocketPresence.Evaluate(S(.475),occupied,empty),Is.EqualTo(PocketPresenceDecision.Present));
            // Equivalent distance from empty must not trigger advancement.
            Assert.That(TapePocketPresence.Evaluate(S(.453),occupied,empty),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.Evaluate(S(.464),occupied,empty),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.Evaluate(S(.438),occupied,empty),Is.EqualTo(PocketPresenceDecision.Empty));
        }

        [Test]
        public void DenseWhitePocketDistinguishesTextureWithSameMean()
        {
            double[,] Patch(bool textured)
            {
                var patch=new double[TapePocketPresence.DenseHeight,TapePocketPresence.DenseWidth];
                for(int y=0;y<patch.GetLength(0);y++)
                    for(int x=0;x<patch.GetLength(1);x++)
                        patch[y,x]=textured?(y%4<2?.25:.75):.5;
                return patch;
            }
            var occupied=TapePocketPresence.DescribeDenseWhitePocket(Patch(true));
            var empty=TapePocketPresence.DescribeDenseWhitePocket(Patch(false));
            Assert.That(TapePocketPresence.Valid(occupied),Is.True);
            Assert.That(TapePocketPresence.Valid(empty),Is.True);
            Assert.That(occupied[0],Is.EqualTo(empty[0]).Within(.0001));
            Assert.That(TapePocketPresence.Distance(occupied,empty),Is.GreaterThan(TapePocketPresence.MinimumSeparation));
            Assert.That(TapePocketPresence.Evaluate(occupied,occupied,empty),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(TapePocketPresence.Evaluate(empty,occupied,empty),Is.EqualTo(PocketPresenceDecision.Empty));
        }

        [Test]
        public void DenseWhitePocketToleratesSmallPartShiftAndBrightnessVariation()
        {
            double[] Sample(bool occupied,int shift,double brightness)
            {
                var patch=new double[TapePocketPresence.DenseHeight,TapePocketPresence.DenseWidth];
                for(int y=0;y<patch.GetLength(0);y++)
                    for(int x=0;x<patch.GetLength(1);x++)
                    {
                        var u=x-shift;
                        var value=!occupied ? .8 : u>=7 && u<53 && y>=3 && y<33 ?
                            (u<15 || u>=45 ? .7 : .18) : .8;
                        patch[y,x]=value+brightness;
                    }
                return TapePocketPresence.DescribeDenseWhitePocket(patch);
            }
            var occupied=Sample(true,0,0);
            var empty=Sample(false,0,0);
            Assert.That(TapePocketPresence.Evaluate(Sample(true,1,.01),occupied,empty),Is.EqualTo(PocketPresenceDecision.Present));
            Assert.That(TapePocketPresence.Evaluate(Sample(false,0,-.01),occupied,empty),Is.EqualTo(PocketPresenceDecision.Empty));
            Assert.That(TapePocketPresence.Evaluate(occupied.Zip(empty,(a,b)=>(a+b)/2).ToArray(),occupied,empty),Is.EqualTo(PocketPresenceDecision.Ambiguous));
            Assert.That(TapePocketPresence.DescribeDenseWhitePocket(new double[2,2]),Is.Null);
        }

        [TestCase(false,PocketPresenceDecision.Present,false)]
        [TestCase(false,PocketPresenceDecision.Ambiguous,false)]
        [TestCase(true,PocketPresenceDecision.Empty,false)]
        [TestCase(true,PocketPresenceDecision.Present,true)]
        [TestCase(true,PocketPresenceDecision.Ambiguous,true)]
        [TestCase(true,PocketPresenceDecision.CameraUnavailable,false)]
        [TestCase(true,PocketPresenceDecision.AwaitingEvidence,false)]
        public void SupervisedPickupRequiresGeometryAndDoesNotRequirePositiveAppearance(
            bool geometry,PocketPresenceDecision presence,bool expected)
        {
            Assert.That(TapePocketPresence.AllowsSupervisedPickup(geometry,presence),Is.EqualTo(expected));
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
