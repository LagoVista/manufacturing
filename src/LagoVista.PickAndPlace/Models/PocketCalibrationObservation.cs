using System;
using LagoVista.Core.Models.Drawing;

namespace LagoVista.PickAndPlace.Models
{
    // Shared tape geometry evidence, independent of holder type.
    // A valid pocket outline is not evidence of component occupancy.
    public sealed class PocketCalibrationObservation
    {
        public PocketCalibrationObservation(long epoch, DateTimeOffset capturedAtUtc, string cameraId,
            string profileKey, double pixelsPerMm, double offsetXpx, double offsetYpx, int foundCount,
            ComponentRectangleExpectation expectation, double[] appearance = null)
        {
            Epoch=epoch; CapturedAtUtc=capturedAtUtc; CameraId=cameraId; ProfileKey=profileKey;
            PixelsPerMm=pixelsPerMm; OffsetXpx=offsetXpx; OffsetYpx=offsetYpx;
            FoundCount=foundCount; Expectation=expectation; Appearance=appearance==null?null:(double[])appearance.Clone();
        }
        public long Epoch { get; }
        public DateTimeOffset CapturedAtUtc { get; }
        public string CameraId { get; }
        public string ProfileKey { get; }
        public double PixelsPerMm { get; }
        public double OffsetXpx { get; }
        public double OffsetYpx { get; }
        public int FoundCount { get; }
        public ComponentRectangleExpectation Expectation { get; }
        public double[] Appearance { get; }

        // Shared supervised pocket detection budget per acquisition attempt.
        public const int DetectionTimeoutMs = 4000;
        // Shared radial centering acceptance for auto and strip feeder pockets.
        public const double CenterToleranceMm = 0.15;
        public const double MaxCorrectionMm = 1.0;
        public static bool TryTarget(PocketCalibrationObservation observation, long epoch,
            DateTimeOffset after, DateTimeOffset now, string cameraId, string profileKey,
            double scale, int requiredCount, Point2D<double> current, Point2D<double> approach,
            Point2D<double> workArea, out Point2D<double> target, out double residual)
        {
            target=null; residual=double.NaN;
            if(observation?.Expectation?.IsPocket!=true || observation.Epoch!=epoch ||
                observation.CapturedAtUtc<=after || observation.CapturedAtUtc>now ||
                now-observation.CapturedAtUtc>TimeSpan.FromSeconds(2) ||
                observation.CameraId!=cameraId || observation.ProfileKey!=profileKey ||
                !BoardRigidTransform.Finite(scale) || scale<=0 ||
                !BoardRigidTransform.Finite(observation.PixelsPerMm) || Math.Abs(observation.PixelsPerMm-scale)>0.0001 ||
                observation.FoundCount<Math.Max(5,requiredCount) ||
                !BoardRigidTransform.InWorkArea(current,workArea) || !BoardRigidTransform.InWorkArea(approach,workArea) ||
                BoardRigidTransform.Distance(current,approach)>MaxCorrectionMm) return false;
            // Same top-camera sign convention as tape-hole calibration.
            var dx=observation.OffsetXpx/scale;
            var dy=-observation.OffsetYpx/scale;
            if(!BoardRigidTransform.Finite(dx) || !BoardRigidTransform.Finite(dy)) return false;
            residual=Math.Sqrt(dx*dx+dy*dy);
            if(residual>MaxCorrectionMm ||
                !FeederAutoCornerJogMath.TryTarget(current,dx,dy,workArea,out var candidate) ||
                BoardRigidTransform.Distance(candidate,approach)>MaxCorrectionMm) return false;
            target=candidate;
            return true;
        }
    }
}
