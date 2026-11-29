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
                return definition;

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
            definition.Version = 2;
            var present = definition.Steps.Single(s => s.Key == "verify-current-part");
            present.RequiredVerification = MachineOperationVerificationKind.VisionVerified;
            present.Instructions =
                "Require a fresh, stabilized centered component rectangle in the current pocket.";
            var empty = definition.Steps.Single(s => s.Key == "verify-previous-empty");
            empty.RequiredVerification = MachineOperationVerificationKind.VisionVerified;
            empty.Instructions =
                "Require sustained valid processed camera frames with no component rectangle in the preceding pocket.";
            return definition;
        }
    }
}
