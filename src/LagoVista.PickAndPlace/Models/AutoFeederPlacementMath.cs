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

        public const double SprocketPitchMm=4.0;
        // Validation must not mistake an adjacent sprocket hole for the saved
        // hole. Calibration instead uses the configured optical search radius.
        public static double TapeHoleAcquisitionRadius(double configuredRadius,bool validating)
            => validating ? Math.Min(configuredRadius,SprocketPitchMm/2) : configuredRadius;

        // A complete three-dot marker may be clipped at the edge of the
        // image even when its center is inside the configured search radius.
        // Search left/right within that radius and the live frame dimensions.
        public static bool TryLandmarkSearchPoint(Point2D<double> approach,double radius,
            double frameWidthMm,int searchIndex,Point2D<double> workArea,out Point2D<double> point)
        {
            point=null;
            if(!BoardRigidTransform.InWorkArea(approach,workArea) ||
                !BoardRigidTransform.Finite(radius) || radius<=0 ||
                !BoardRigidTransform.Finite(frameWidthMm) || frameWidthMm<=0 ||
                searchIndex<1 || searchIndex>2) return false;
            var step=Math.Min(radius/2,frameWidthMm/4);
            var candidate=new Point2D<double>(approach.X+(searchIndex==1?-step:step),approach.Y);
            if(!BoardRigidTransform.InWorkArea(candidate,workArea)) return false;
            point=candidate;
            return true;
        }

        // If the nominal camera position falls between sprocket holes, move
        // toward one hole, then the other. Keep the original approach fixed.
        // These are camera-only search positions, not measured references.
        public static bool TryTapeHoleSearchPoint(Point2D<double> approach,FeederRotations rotation,
            int searchIndex,double configuredRadius,Point2D<double> workArea,out Point2D<double> point)
        {
            point=null;
            if(!BoardRigidTransform.InWorkArea(approach,workArea) ||
                !BoardRigidTransform.Finite(configuredRadius) || configuredRadius<=0 || searchIndex<0 || searchIndex>2 ||
                (rotation!=FeederRotations.Zero && rotation!=FeederRotations.OneEighty)) return false;
            var sign=rotation==FeederRotations.Zero?1:-1;
            var step=Math.Min(configuredRadius,SprocketPitchMm*3/8);
            var offset=searchIndex==0?0:searchIndex==1?step:-step;
            var candidate=new Point2D<double>(approach.X,approach.Y+sign*offset);
            if(!BoardRigidTransform.InWorkArea(candidate,workArea)) return false;
            point=candidate;
            return true;
        }

        public static bool TryMeasureCalibrationHole(Point2D<double> position,Point2D<double> originalApproach,
            Point2D<double> searchApproach,FiducialCircleObservation observation,double scale,double min,double max,
            Point2D<double> workArea,double configuredRadius,bool validating,out Point2D<double> target,out double residual)
        {
            target=null; residual=double.NaN;
            var radius=TapeHoleAcquisitionRadius(configuredRadius,validating);
            if(!BoardRigidTransform.InWorkArea(originalApproach,workArea) ||
                !TryMeasure(position,searchApproach,observation,scale,radius,min,max,workArea,
                    out var measured,out var error) ||
                BoardRigidTransform.Distance(measured,originalApproach)>radius) return false;
            target=measured; residual=error;
            return true;
        }

        // A measured sprocket displacement translates the already calibrated
        // pocket phase. Do not choose a different hole or persist new geometry.
        public static bool TryTranslatePickup(Point2D<double> savedHole,Point2D<double> measuredHole,
            Point2D<double> savedPickup,Point2D<double> workArea,out Point2D<double> target)
        {
            target=null;
            if(!BoardRigidTransform.InWorkArea(savedHole,workArea) ||
                !BoardRigidTransform.InWorkArea(measuredHole,workArea) ||
                !BoardRigidTransform.InWorkArea(savedPickup,workArea) ||
                BoardRigidTransform.Distance(savedHole,measuredHole)>=SprocketPitchMm/2) return false;
            var candidate=savedPickup+(measuredHole-savedHole);
            if(!BoardRigidTransform.InWorkArea(candidate,workArea)) return false;
            target=candidate;
            return true;
        }

        public static bool TryTapeGeometry(ComponentPackage package,out double pitch,out double along,out double across)
        {
            pitch=along=across=0;
            if(package==null || !package.TapeWidth.HasValue) return false;
            pitch=package.CustomTapePitch??package.SpacingX??0;
            along=package.XOffsetFromReferenceHole??2.0;
            across=package.YOffsetFromReferenceHole??
                (package.TapeWidth.Value/2-(package.HolesOnBothSideOfTape?1.8:0.5));
            return BoardRigidTransform.Finite(pitch) && pitch>0 &&
                BoardRigidTransform.Finite(along) && BoardRigidTransform.Finite(across) && across>0 &&
                across<package.TapeWidth.Value;
        }

        // Existing strip feeder convention: package X along tape, Y across.
        public static bool TryTapeHoleApproach(Point2D<double> pickup, FeederRotations rotation,
            ComponentPackage package,out Point2D<double> hole)
        {
            hole=null;
            if(!BoardRigidTransform.Valid(pickup) || !TryTapeGeometry(package,out _,out var along,out var across) ||
                (rotation!=FeederRotations.Zero && rotation!=FeederRotations.OneEighty)) return false;
            var sign=rotation==FeederRotations.Zero?1:-1;
            hole=new Point2D<double>(pickup.X-sign*across,pickup.Y+sign*along);
            return BoardRigidTransform.Valid(hole);
        }

        // Candidate on the nominal phase, then the other side of the same
        // hole for pitches larger than the 4 mm sprocket spacing.
        // Do not double the nominal 2 mm offset for 8 mm component pitch.
        public static bool TryPickupCandidates(Point2D<double> hole,FeederRotations rotation,
            ComponentPackage package,Point2D<double> workArea,out Point2D<double>[] candidates)
        {
            candidates=null;
            if(!BoardRigidTransform.InWorkArea(hole,workArea) ||
                !TryTapeGeometry(package,out var pitch,out var along,out var across) ||
                (rotation!=FeederRotations.Zero && rotation!=FeederRotations.OneEighty)) return false;
            var sign=rotation==FeederRotations.Zero?1:-1;
            var first=new Point2D<double>(hole.X+sign*across,hole.Y-sign*along);
            if(!BoardRigidTransform.InWorkArea(first,workArea)) return false;
            if(pitch<=SprocketPitchMm)
            {
                candidates=new[]{first};
                return true;
            }
            var second=new Point2D<double>(first.X,first.Y+sign*SprocketPitchMm);
            if(!BoardRigidTransform.InWorkArea(second,workArea)) return false;
            candidates=new[]{first,second};
            return true;
        }

        public static bool MatchesPickupPhase(Point2D<double> hole,Point2D<double> pocket,
            FeederRotations rotation,ComponentPackage package,Point2D<double> workArea)
        {
            if(!BoardRigidTransform.InWorkArea(pocket,workArea) ||
                !TryPickupCandidates(hole,rotation,package,workArea,out var candidates)) return false;
            foreach(var candidate in candidates)
                if(BoardRigidTransform.Distance(candidate,pocket)<=1.0) return true;
            return false;
        }

        public static bool TryVerifiedPickupOffsets(Point2D<double> landmark,Point2D<double> hole,
            Point2D<double> pocket,FeederRotations rotation,ComponentPackage package,Point2D<double> workArea,
            out Point2D<double> holeOffset,out Point2D<double> pickupOffset)
        {
            holeOffset=pickupOffset=null;
            if(!BoardRigidTransform.InWorkArea(landmark,workArea) ||
                !MatchesPickupPhase(hole,pocket,rotation,package,workArea)) return false;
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
