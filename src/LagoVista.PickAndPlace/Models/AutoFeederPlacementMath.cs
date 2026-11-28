using System;
using LagoVista.Core.Models.Drawing;
using LagoVista.Manufacturing.Models;

namespace LagoVista.PickAndPlace.Models
{
    public static class AutoFeederPlacementMath
    {
        public static bool ContainsSlot(int start, int count, int slot) =>
            slot >= 1 && slot <= 254 && count > 0 && slot >= start && (long)slot - start < count;

        public static bool TryOrigin(Point2D<double> first, int start, int count, int slot, double pitch,
            FeederRotations rotation, out Point2D<double> origin)
        {
            origin = null;
            if (!ContainsSlot(start, count, slot) || !BoardRigidTransform.Valid(first) ||
                !BoardRigidTransform.Finite(pitch) || pitch <= 0 ||
                (rotation != FeederRotations.Zero && rotation != FeederRotations.OneEighty)) return false;
            var x = first.X + (slot - start) * pitch * (rotation == FeederRotations.OneEighty ? -1 : 1);
            if (!BoardRigidTransform.Finite(x)) return false;
            origin = new Point2D<double>(x, first.Y);
            return true;
        }

        // Feeder Size.Height is the installed width along the slot axis.
        // The template Y is the entered rail-to-landmark distance in feeder-local coordinates.
        public static bool TryNominalLandmark(double feederWidth, double railToLandmark,
            FeederRotations rotation, out Point2D<double> offset)
        {
            offset = null;
            if (!BoardRigidTransform.Finite(feederWidth) || feederWidth <= 0 ||
                !BoardRigidTransform.Finite(railToLandmark) || railToLandmark <= 0 ||
                (rotation != FeederRotations.Zero && rotation != FeederRotations.OneEighty)) return false;
            var sign = rotation == FeederRotations.OneEighty ? -1 : 1;
            offset = new Point2D<double>(sign * feederWidth / 2, sign * railToLandmark);
            return true;
        }

        // V1: 0805 on standard 8 mm tape, with the sprocket row left of
        // the pocket on the front (zero-rotation) rail. Choose the hole
        // toward machine +Y, then rotate both offsets for the rear rail.
        // This is an approach estimate, not a measured tape reference.
        public static bool TryTapeHoleApproach(Point2D<double> pickup, FeederRotations rotation,
            out Point2D<double> hole)
        {
            hole = null;
            if (!BoardRigidTransform.Valid(pickup) ||
                (rotation != FeederRotations.Zero && rotation != FeederRotations.OneEighty))
                return false;
            var sign = rotation == FeederRotations.Zero ? 1 : -1;
            hole = new Point2D<double>(pickup.X - sign * 3.5, pickup.Y + sign * 2.0);
            return BoardRigidTransform.Valid(hole);
        }

        // Inverse of the V1 approach: choose the pocket on the same phase
        // as the original nominal pickup. A centered hole is not proof of presence.
        public static bool TryPickupFromTapeHole(Point2D<double> hole, FeederRotations rotation,
            Point2D<double> workArea, out Point2D<double> pickup)
        {
            pickup = null;
            if (!BoardRigidTransform.InWorkArea(hole, workArea) ||
                (rotation != FeederRotations.Zero && rotation != FeederRotations.OneEighty))
                return false;
            var sign = rotation == FeederRotations.Zero ? 1 : -1;
            var candidate = new Point2D<double>(hole.X + sign * 3.5, hole.Y - sign * 2.0);
            if (!BoardRigidTransform.InWorkArea(candidate, workArea)) return false;
            pickup = candidate;
            return true;
        }

        // Saved reference and pickup must agree with the selected V1 pocket phase.
        public static bool TryVerifiedPickupOffsets(Point2D<double> landmark, Point2D<double> hole,
            Point2D<double> pocket, FeederRotations rotation, Point2D<double> workArea,
            out Point2D<double> holeOffset, out Point2D<double> pickupOffset)
        {
            holeOffset = pickupOffset = null;
            if (!BoardRigidTransform.InWorkArea(landmark,workArea) ||
                !BoardRigidTransform.InWorkArea(pocket,workArea) ||
                !TryPickupFromTapeHole(hole,rotation,workArea,out var expected) ||
                BoardRigidTransform.Distance(expected,pocket)>1.0) return false;
            holeOffset=hole-landmark;
            pickupOffset=pocket-landmark;
            return BoardRigidTransform.Valid(holeOffset) && BoardRigidTransform.Valid(pickupOffset);
        }

        public static bool TryBackfillFirstSlot(Point2D<double> oldOrigin, Point2D<double> measuredOffset,
            Point2D<double> nominalOffset, int slot, int firstSlot, Point2D<double> workArea, out Point2D<double> origin)
        {
            origin = null;
            if (slot != firstSlot || slot < 1 || slot > 254 || !BoardRigidTransform.Valid(oldOrigin) ||
                !BoardRigidTransform.Valid(measuredOffset) || !BoardRigidTransform.Valid(nominalOffset)) return false;
            var candidate = oldOrigin + measuredOffset - nominalOffset;
            if (!BoardRigidTransform.InWorkArea(candidate, workArea)) return false;
            origin = candidate;
            return true;
        }

        public static bool TryMeasure(Point2D<double> position, Point2D<double> approach,
            FiducialCircleObservation observation, double scale, double radius, double min, double max,
            Point2D<double> workArea, out Point2D<double> target, out double residual)
        {
            target = null;
            residual = double.NaN;
            if (!BoardRigidTransform.InWorkArea(position, workArea) || !BoardRigidTransform.InWorkArea(approach, workArea) ||
                observation == null || !BoardRigidTransform.Finite(scale) || scale <= 0 ||
                !BoardRigidTransform.Finite(radius) || radius <= 0 ||
                !BoardRigidTransform.Finite(observation.RadiusMm) || observation.RadiusMm < min || observation.RadiusMm > max ||
                BoardRigidTransform.Distance(position, approach) > radius) return false;
            var dx = observation.OffsetXpx / scale;
            var dy = -observation.OffsetYpx / scale;
            if (!FeederAutoCornerJogMath.TryTarget(position, dx, dy, workArea, out var candidate) ||
                BoardRigidTransform.Distance(candidate, approach) > radius) return false;
            residual = Math.Sqrt(dx * dx + dy * dy);
            target = candidate;
            return true;
        }
    }
}
