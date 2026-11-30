using LagoVista.Manufacturing.Models.Operations;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    /// <summary>
    /// Client v5 / installed-tape v7 use optical or operator-identified pockets, learned
    /// occupancy and bounded current-index search. The feeder-origin contract
    /// remains v4. Published v1 remains unchanged.
    /// </summary>
    public enum StripFeederCalibrationScope
    {
        Full,
        FeederOrigin,
        InstalledTape,
        InspectCurrentPart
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
            else if (scope == StripFeederCalibrationScope.InspectCurrentPart)
            {
                definition.Key = "strip-feeder-inspect-current-part";
                definition.Title = "Inspect current part";
                definition.Version = 1;
                definition.Steps = definition.Steps.Where(step => step.Key == "verify-current-part").ToList();
            }
            else
            {
                definition.Version = 7;
                definition.Key = "strip-feeder-installed-tape";
                definition.Title = "Verify installed tape";
                definition.Steps = definition.Steps.Skip(3)
                    .Where(step => includePreviousPocket || step.Key != "verify-previous-empty")
                    .ToList();
            }
            return definition;
        }

        // Select the evidence kind for the actual completed inspection route.
        // The run definition is sent with its history, preserving the existing
        // API's exact required-verification check with no schema change.
        public static void SelectPocketVerification(MachineOperationDefinition definition, string stepKey, bool operatorConfirmed)
        {
            if (stepKey != "verify-current-part" && stepKey != "verify-previous-empty")
                throw new System.ArgumentException("Only pocket steps support operator identification.", nameof(stepKey));
            definition.Steps.Single(s => s.Key == stepKey).RequiredVerification =
                operatorConfirmed ? MachineOperationVerificationKind.OperatorConfirmed : MachineOperationVerificationKind.VisionVerified;
        }

        public static MachineOperationDefinition Create()
        {
            var definition = StripFeederCalibrationDefinition.Create();
            definition.Version = 5;
            var present = definition.Steps.Single(s => s.Key == "verify-current-part");
            present.RequiredVerification = MachineOperationVerificationKind.VisionVerified;
            present.Instructions =
                "Identify the intended pocket and occupancy using shared vision or operator confirmation; search up to ten additional verified empty pockets and save a newly found current index.";
            var empty = definition.Steps.Single(s => s.Key == "verify-previous-empty");
            empty.RequiredVerification = MachineOperationVerificationKind.VisionVerified;
            empty.Instructions =
                "Require an empty pocket identified by shared vision or operator confirmation, including the previous pocket already observed during a search.";
            return definition;
        }
    }
}
