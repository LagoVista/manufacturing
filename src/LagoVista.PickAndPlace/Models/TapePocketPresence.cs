using System;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    // Appearance only. A matching pocket contour is never presence evidence.
    // References are explicitly labeled by an operator under the active profile.
    public static class TapePocketPresence
    {
        public const int FeatureCount=LagoVista.Manufacturing.Models.PocketAppearanceReference.FeatureCount;
        public const double MinimumSeparation=0.12;
        public static bool Valid(double[] sample) => sample!=null && sample.Length==FeatureCount &&
            sample.All(v=>BoardRigidTransform.Finite(v) && v>=0 && v<=1);
        public static double Distance(double[] a,double[] b)
            => Valid(a)&&Valid(b) ? Math.Sqrt(a.Zip(b,(x,y)=>(x-y)*(x-y)).Average()) : double.PositiveInfinity;

        public static PocketPresenceDecision Evaluate(double[] sample,double[] occupied,double[] empty)
        {
            if(!Valid(sample)||!Valid(occupied)||!Valid(empty)) return PocketPresenceDecision.Ambiguous;
            var separation=Distance(occupied,empty);
            if(separation<MinimumSeparation) return PocketPresenceDecision.Ambiguous;
            var a=Distance(sample,occupied);
            var b=Distance(sample,empty);
            var limit=Math.Min(0.09,separation*0.30);
            if(a<=limit && b>=separation*0.60) return PocketPresenceDecision.Present;
            if(b<=limit && a>=separation*0.60) return PocketPresenceDecision.Empty;
            return PocketPresenceDecision.Ambiguous;
        }
    }
}
