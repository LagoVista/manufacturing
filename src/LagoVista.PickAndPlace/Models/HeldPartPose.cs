using System;

namespace LagoVista.PickAndPlace.Models
{
    // Immutable frame evidence, never a placement command. Image X right/Y down.
    public sealed class HeldPartPose
    {
        public ComponentRectangleExpectation Expectation { get; }
        public double X { get; }
        public double Y { get; }
        public double Direction { get; }
        public DateTimeOffset CapturedAt { get; }
        public HeldPartPose(ComponentRectangleExpectation expectation, double x, double y, double direction, DateTimeOffset capturedAt)
        {
            Expectation = expectation; X = x; Y = y; Direction = direction; CapturedAt = capturedAt;
        }
        public bool Fresh(ComponentRectangleExpectation expectation, DateTimeOffset now)
            => ReferenceEquals(Expectation, expectation) && expectation != null &&
               BoardRigidTransform.Finite(X) && BoardRigidTransform.Finite(Y) && BoardRigidTransform.Finite(Direction) &&
               now >= CapturedAt && now - CapturedAt <= TimeSpan.FromMilliseconds(350);
    }

    public static class HeldPartRotation
    {
        // Infer the physical-to-image sign from one known positive 90 degree
        // probe. A wrong sign or nonsettled measurement cannot qualify.
        public static int ProbeSign(double before, double after)
        {
            if (!BoardRigidTransform.Finite(before) || !BoardRigidTransform.Finite(after)) return 0;
            var delta = AsymmetricPinPattern.AngleDelta(after, before);
            return Math.Abs(Math.Abs(delta) - 90) <= 10 ? Math.Sign(delta) : 0;
        }
        public static double Correction(double current, double target, int sign)
        {
            if ((sign != 1 && sign != -1) || !BoardRigidTransform.Finite(current) || !BoardRigidTransform.Finite(target))
                throw new ArgumentException("Verified rotation sign and finite angles required.");
            return sign * AsymmetricPinPattern.AngleDelta(target, current);
        }
    }
}
