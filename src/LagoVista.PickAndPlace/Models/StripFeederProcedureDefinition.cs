using LagoVista.Manufacturing.Models.Operations;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    /// <summary>
    /// The base client-side procedure uses version 2 and requires processed
    /// rectangle-frame evidence, never an invented operator click. Scoped
    /// version 4 installed-tape contracts omit the preceding-pocket step when
    /// the current pocket is the first pocket. Published v1 remains unchanged.
    /// </summary>
    public enum StripFeederCalibrationScope
    {
        Full,
        FeederOrigin,
        InstalledTape
    }

    public static class StripFeederProcedureDefinition
    {
        public static MachineOperationDefinition CreateForScope(
            StripFeederCalibrationScope scope, bool includePreviousPocket = true)
        {
            var definition = Create();
            if (scope == StripFeederCalibrationScope.Full)
            {
                if (!includePreviousPocket)
                    definition.Steps = definition.Steps.Where(step => step.Key != "verify-previous-empty").ToList();
                return definition;
            }

            // Phase-specific definitions preserve the exact typed verification
            // rules. They share the existing runner and evidence projection,
            // but start at the appropriate step without replaying feeder
            // origin movements for every tape row.
            definition.Version = 4;
            if (scope == StripFeederCalibrationScope.FeederOrigin)
            {
                definition.Key = "strip-feeder-origin";
                definition.Title = "Locate and calibrate feeder origin";
                definition.Steps = definition.Steps.Take(3).ToList();
            }
            else
            {
                definition.Version = 5;
                definition.Key = "strip-feeder-installed-tape";
                definition.Title = "Verify installed tape";
                definition.Steps = definition.Steps.Skip(3)
                    .Where(step => includePreviousPocket || step.Key != "verify-previous-empty")
                    .ToList();
            }
            return definition;
        }

        public static MachineOperationDefinition Create()
        {
            var definition = StripFeederCalibrationDefinition.Create();
            definition.Version = 3;
            var present = definition.Steps.Single(s => s.Key == "verify-current-part");
            present.RequiredVerification = MachineOperationVerificationKind.VisionVerified;
            present.Instructions =
                "Verify centered pocket geometry and learned occupancy; search up to ten additional verified empty pockets and save a newly found current index.";
            var empty = definition.Steps.Single(s => s.Key == "verify-previous-empty");
            empty.RequiredVerification = MachineOperationVerificationKind.VisionVerified;
            empty.Instructions =
                "Require verified empty pocket geometry and appearance, including the previous pocket already observed during a search.";
            return definition;
        }
    }
}
