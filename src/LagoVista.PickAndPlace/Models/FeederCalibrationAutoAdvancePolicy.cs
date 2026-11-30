using LagoVista.Manufacturing.Models.Operations;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.PickAndPlace.Models
{
    /// <summary>
    /// Pure, conservative transition policy for supervised feeder calibration.
    /// Auto mode may move and acquire fresh vision evidence and persist
    /// validated feeder offsets after the operator starts Guided Sequence.
    /// It never invents part presence/absence. The procedure runs the
    /// camera approach then stops with a blocked step if the classifier
    /// has not been validated.
    /// </summary>
    public static class FeederCalibrationAutoAdvancePolicy
    {
        // An M400 acknowledgement means motion finished, but the serial
        // pipeline's last acknowledgement can still be in flight.
        public static bool SerialChannelQuiet(bool connected,
            bool busy, int toSend, int unacknowledged) =>
            connected && !busy && toSend == 0 && unacknowledged == 0;

        // Require two consecutive idle observations. The position payload,
        // motion completion and light commands can precede their serial ACK.
        public static async Task<bool> WaitForQuietAsync(Func<bool> contextValid,
            Func<bool> quiet, Func<CancellationToken, Task> pause, CancellationToken token)
        {
            var consecutive = 0;
            for (var poll = 0; poll < 40; poll++)
            {
                token.ThrowIfCancellationRequested();
                if (!contextValid())
                    return false;
                consecutive = quiet() ? consecutive + 1 : 0;
                if (consecutive >= 2)
                    return true;
                await pause(token);
            }
            return false;
        }

        public static bool CanAdvance(
            MachineOperationRunStatus status, string activeStepKey,
            bool holeApproached, bool pocketApproached)
        {
            if (status == MachineOperationRunStatus.Pending)
                return true;
            if (status != MachineOperationRunStatus.Running)
                return false;

            switch (activeStepKey)
            {
                case "approach-origin":
                case "center-fiducial":
                case "first-tape-hole":
                    // First-hole capture is measurement only; no saved mutation.
                    return true;
                case "last-tape-hole":
                    // After approach and fresh centering, complete the verified
                    // paired-offset save within the same guided run.
                case "save-origin":
                    // Auto save still performs a NEW centered vision observation
                    // and validates machine location before persisting.
                    return true;
                case "verify-current-part":
                case "verify-previous-empty":
                    // Approach the pocket, then invoke the classifier boundary.
                    // Without a validated classifier the strongly typed runner
                    // blocks. Never fake an operator confirmation.
                    return true;
                default:
                    // Part presence and unknown operations remain manual.
                    return false;
            }
        }
    }
}
