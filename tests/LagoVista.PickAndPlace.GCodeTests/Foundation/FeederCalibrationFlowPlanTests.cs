using LagoVista.Manufacturing.Models;
using LagoVista.Core.Models;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    public class FeederCalibrationFlowPlanTests
    {
        [Test]
        public void FirstPocketRowsSkipPreviousEmptyAndOtherRowsKeepIt()
        {
            var feeder = new StripFeeder
            {
                Rows = new List<StripFeederRow>
                {
                    new StripFeederRow { RowIndex = 3, CurrentPartIndex = 3, PartCapacity = 30, Component = EntityHeader<Component>.Create("c3", "c3", "Part 3") },
                    new StripFeederRow { RowIndex = 1, CurrentPartIndex = 1, PartCapacity = 30, Component = EntityHeader<Component>.Create("c1", "c1", "Part 1") },
                    new StripFeederRow { RowIndex = 2 }
                }
            };
            var plan = FeederCalibrationFlowPlan.Steps(feeder);
            Assert.That(plan.Count, Is.EqualTo(11));
            Assert.That(plan.Take(3).Select(x => x.StepKey), Is.EqualTo(new[]{
                "approach-origin","center-fiducial","barcode"}));
            Assert.That(plan.Skip(3).Select(x => x.RowIndex).Distinct(), Is.EqualTo(new int?[] {1,3}));
            var firstPocketPrevious = plan.Single(x => x.StepKey == "previous-pocket-not-applicable");
            Assert.That(firstPocketPrevious.RowIndex, Is.EqualTo(1));
            Assert.That(firstPocketPrevious.Status, Is.EqualTo("Not applicable"));
            Assert.That(plan.Count(x => x.StepKey == "verify-previous-empty"), Is.EqualTo(1));
            Assert.That(plan.Select(x=>x.Number), Is.EqualTo(Enumerable.Range(1,11)));
        }

        [Test]
        public void RowAndInspectPlansOnlyIncludeSelectedRow()
        {
            var a = new StripFeederRow { RowIndex=1, CurrentPartIndex=2, PartCapacity=10, Component=EntityHeader<Component>.Create("a","a","A") };
            var b = new StripFeederRow { RowIndex=2, CurrentPartIndex=1, PartCapacity=15, Component=EntityHeader<Component>.Create("b","b","B") };
            var feeder = new StripFeeder { Rows = new List<StripFeederRow>{a,b} };
            var plan = FeederCalibrationFlowPlan.Steps(feeder, StripFeederCalibrationScope.InstalledTape,a);
            Assert.That(plan.Select(x=>x.RowIndex).Distinct(),Is.EqualTo(new int?[]{1}));
            Assert.That(plan.Select(x=>x.StepKey),Is.EqualTo(new[]{"first-tape-hole","last-tape-hole","verify-current-part","verify-previous-empty"}));
            var inspect = FeederCalibrationFlowPlan.Steps(feeder, StripFeederCalibrationScope.InspectCurrentPart,b);
            Assert.That(inspect.Single().StepKey,Is.EqualTo("verify-current-part"));
            Assert.That(inspect.Single().RowIndex,Is.EqualTo(2));
        }

        [TestCase(15,1,30,true)]
        [TestCase(15,15,30,true)]
        [TestCase(15,16,30,false)]
        [TestCase(31,1,30,false)]
        [TestCase(0,1,30,false)]
        [TestCase(15,0,30,false)]
        public void LoadedCountAndIndexMustBeInRange(int count,int index,int max,bool expected)
            => Assert.That(FeederCalibrationFlowPlan.ValidRowParameters(count,index,max),Is.EqualTo(expected));

        [Test]
        public void NoComponentsProducesOnlyFeederLevelPhases()
        {
            var feeder = new StripFeeder();
            Assert.That(FeederCalibrationFlowPlan.InstalledRows(feeder), Is.Empty);
            Assert.That(FeederCalibrationFlowPlan.Steps(feeder).Count, Is.EqualTo(3));
        }
    }
}
