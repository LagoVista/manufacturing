using LagoVista.Manufacturing.Models.Operations;
using LagoVista.PickAndPlace.Models;
using NUnit.Framework;
using System.Linq;

namespace LagoVista.PickAndPlace.GCodeTests.Foundation
{
    public class StripFeederProcedureDefinitionTests
    {
        [Test]
        public void FeederOriginAndEachTapeAreIndependentOrderedPhases()
        {
            var origin = StripFeederProcedureDefinition.CreateForScope(StripFeederCalibrationScope.FeederOrigin);
            var tape = StripFeederProcedureDefinition.CreateForScope(StripFeederCalibrationScope.InstalledTape);
            Assert.That(origin.Version, Is.EqualTo(4));
            Assert.That(tape.Version, Is.EqualTo(7));
            Assert.That(origin.Steps.Select(x => x.Key).ToArray(),
                Is.EqualTo(new[] { "approach-origin", "center-fiducial", "save-origin" }));
            Assert.That(tape.Steps.Select(x => x.Key).ToArray(),
                Is.EqualTo(new[] { "first-tape-hole", "last-tape-hole", "verify-current-part", "verify-previous-empty" }));
            Assert.That(tape.Steps.Last().RequiredVerification, Is.EqualTo(MachineOperationVerificationKind.VisionVerified));
        }

        [Test]
        public void FirstPocketTapePhaseOmitsOnlyThePrecedingPocketCheck()
        {
            var tape = StripFeederProcedureDefinition.CreateForScope(
                StripFeederCalibrationScope.InstalledTape, includePreviousPocket: false);
            Assert.That(tape.Steps.Select(x => x.Key).ToArray(),
                Is.EqualTo(new[] { "first-tape-hole", "last-tape-hole", "verify-current-part" }));
            Assert.That(tape.Steps.Last().RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.VisionVerified));
        }

        [Test]
        public void NewVersionDefaultsToVisionProofForBothPocketSteps()
        {
            var definition = StripFeederProcedureDefinition.Create();
            Assert.That(definition.Version, Is.EqualTo(5));
            Assert.That(definition.Steps.Count, Is.EqualTo(7));
            Assert.That(definition.Steps.Single(s => s.Key == "verify-current-part").RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.VisionVerified));
            Assert.That(definition.Steps.Single(s => s.Key == "verify-previous-empty").RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.VisionVerified));
            Assert.That(definition.Steps.Single(s => s.Key == "save-origin").RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.OperatorConfirmed));
        }

        [TestCase("verify-current-part")]
        [TestCase("verify-previous-empty")]
        public void OperatorRouteChangesOnlySelectedPocketRequirement(string key)
        {
            var definition = StripFeederProcedureDefinition.Create();
            StripFeederProcedureDefinition.SelectPocketVerification(definition,key,true);
            Assert.That(definition.Steps.Single(s=>s.Key==key).RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.OperatorConfirmed));
            Assert.That(definition.Steps.Single(s=>s.Key=="last-tape-hole").RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.VisionVerified));
            Assert.That(definition.Steps.Single(s=>s.Key==(key=="verify-current-part"?"verify-previous-empty":"verify-current-part")).RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.VisionVerified));
            Assert.Throws<System.ArgumentException>(()=>StripFeederProcedureDefinition.SelectPocketVerification(definition,"last-tape-hole",true));
        }

        [Test]
        public void InspectScopeRunsOnlyCurrentPocket()
        {
            var inspect = StripFeederProcedureDefinition.CreateForScope(StripFeederCalibrationScope.InspectCurrentPart);
            Assert.That(inspect.Steps.Single().Key,Is.EqualTo("verify-current-part"));
            Assert.That(inspect.Key,Is.EqualTo("strip-feeder-inspect-current-part"));
        }

        [Test]
        public void V1PublishedDefinitionRemainsUntouched()
        {
            var version1 = StripFeederCalibrationDefinition.Create();
            Assert.That(version1.Version, Is.EqualTo(1));
            Assert.That(version1.Steps.Single(s => s.Key == "verify-current-part").RequiredVerification,
                Is.EqualTo(MachineOperationVerificationKind.OperatorConfirmed));
        }
    }
}
