using System;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    // Appearance only. A matching pocket contour is never presence evidence.
    // References are explicitly labeled by an operator under the active profile.
    public static class TapePocketPresence
    {
        public const int FeatureCount=LagoVista.Manufacturing.Models.PocketAppearanceReference.FeatureCount;
        public const double MinimumSeparation=0.06;
        public static bool Valid(double[] sample) => sample!=null && sample.Length==FeatureCount &&
            sample.All(v=>BoardRigidTransform.Finite(v) && v>=0 && v<=1);
        public static double Distance(double[] a,double[] b)
            => Valid(a)&&Valid(b) ? Math.Sqrt(a.Zip(b,(x,y)=>(x-y)*(x-y)).Average()) : double.PositiveInfinity;

        // Allow slightly more occupied appearance variation without relaxing
        // the empty classification that can initiate automatic tape advancement.
        private static double OccupiedMatchLimit(double separation) => Math.Min(0.09,separation*0.40);
        private static double EmptyMatchLimit(double separation) => Math.Min(0.09,separation*0.30);

        // Read-only diagnostics use the same distance and thresholds as Evaluate.
        public static string DescribeMatch(double[] sample,double[] occupied,double[] empty)
        {
            if(!Valid(occupied)||!Valid(empty)) return "Both compatible references required.";
            var separation=Distance(occupied,empty);
            if(separation<MinimumSeparation)
                return FormattableString.Invariant($"References overlap: {separation:F3} (min {MinimumSeparation:F3}).");
            if(!Valid(sample)) return "No usable appearance sample.";
            var a=Distance(sample,occupied);
            var b=Distance(sample,empty);
            return FormattableString.Invariant($"Distance: occupied {a:F3} / empty {b:F3} | Match max occupied {OccupiedMatchLimit(separation):F3} / empty {EmptyMatchLimit(separation):F3} | Separation {separation:F3}");
        }

        public static PocketPresenceDecision Evaluate(double[] sample,double[] occupied,double[] empty)
        {
            if(!Valid(sample)||!Valid(occupied)||!Valid(empty)) return PocketPresenceDecision.Ambiguous;
            var separation=Distance(occupied,empty);
            if(separation<MinimumSeparation) return PocketPresenceDecision.Ambiguous;
            var a=Distance(sample,occupied);
            var b=Distance(sample,empty);
            if(a<=OccupiedMatchLimit(separation) && b>=separation*0.60) return PocketPresenceDecision.Present;
            if(b<=EmptyMatchLimit(separation) && a>=separation*0.60) return PocketPresenceDecision.Empty;
            return PocketPresenceDecision.Ambiguous;
        }
    }
    // Rolling consensus for the passive preview. Distinct captured frames only.
    public sealed class LivePocketPresenceTracker
    {
        public static readonly TimeSpan DropoutGrace = TimeSpan.FromMilliseconds(300);
        private readonly System.Collections.Generic.List<double[]> _samples = new System.Collections.Generic.List<double[]>();
        private string _context;
        private long _epoch;
        private DateTimeOffset _lastAt;
        private PocketPresenceDecision _result=PocketPresenceDecision.AwaitingEvidence;
        public string Diagnostic { get; private set; } = "Waiting for pocket observation.";

        public void Reset()
        {
            _samples.Clear();
            _context=null;
            _lastAt=default;
            _result=PocketPresenceDecision.AwaitingEvidence;
            Diagnostic="Waiting for pocket observation.";
        }

        public PocketPresenceDecision Observe(PocketCalibrationObservation frame,DateTimeOffset now,
            string context,double[] occupied,double[] empty)
        {
            // Only bridge a brief loss in the same observation context.
            // Never count a missing frame as new evidence, or retain a result
            // across a feeder/profile/epoch change or explicit Reset.
            if(_context!=context || (frame!=null && _epoch!=frame.Epoch))
                Reset();
            if(frame==null || frame.CapturedAtUtc>now ||
                now-frame.CapturedAtUtc>PocketPresenceObservationPolicy.MaximumFrameAge ||
                !TapePocketPresence.Valid(frame.Appearance))
            {
                if((frame==null || (frame.CapturedAtUtc<=now &&
                    now-frame.CapturedAtUtc<=PocketPresenceObservationPolicy.MaximumFrameAge)) &&
                    _context==context && _lastAt!=default && now>=_lastAt &&
                    now-_lastAt<=DropoutGrace &&
                    (_result==PocketPresenceDecision.Present || _result==PocketPresenceDecision.Empty))
                {
                    Diagnostic="Brief observation dropout; holding last live result.";
                    return _result;
                }
                Reset();
                Diagnostic=TapePocketPresence.DescribeMatch(null,occupied,empty);
                return frame!=null && now-frame.CapturedAtUtc<=PocketPresenceObservationPolicy.MaximumFrameAge &&
                    frame.CapturedAtUtc<=now ? PocketPresenceDecision.Ambiguous : PocketPresenceDecision.CameraUnavailable;
            }
            // Repeated polling of the same frame must not mask a stopped stream.
            if(frame.CapturedAtUtc<=_lastAt && now-_lastAt>DropoutGrace)
            {
                _samples.Clear();
                Diagnostic="Camera observation is no longer fresh.";
                return _result=PocketPresenceDecision.CameraUnavailable;
            }
            if(_context!=context || _epoch!=frame.Epoch ||
                frame.CapturedAtUtc-_lastAt>PocketPresenceObservationPolicy.MaximumFrameAge)
            {
                Reset();
                _context=context;
                _epoch=frame.Epoch;
            }
            if(frame.CapturedAtUtc<=_lastAt) return _result;
            _lastAt=frame.CapturedAtUtc;
            _samples.Add(frame.Appearance);
            if(_samples.Count>3) _samples.RemoveAt(0);
            var match=TapePocketPresence.DescribeMatch(frame.Appearance,occupied,empty);
            if(_samples.Count<3)
            {
                Diagnostic=$"{match} | Acquiring {_samples.Count}/3";
                return _result=PocketPresenceDecision.AwaitingEvidence;
            }
            var first=TapePocketPresence.Evaluate(_samples[0],occupied,empty);
            var spread=_samples.Max(a=>_samples.Max(b=>TapePocketPresence.Distance(a,b)));
            var agree=_samples.All(a=>TapePocketPresence.Evaluate(a,occupied,empty)==first);
            _result=spread<=0.045 && agree ? first : PocketPresenceDecision.Ambiguous;
            Diagnostic=FormattableString.Invariant($"{match} | Spread {spread:F3} (max 0.045)")+
                (spread>0.045 ? " | Unstable appearance" : !agree ? " | Frames disagree" :
                    first==PocketPresenceDecision.Ambiguous ? " | No confident match" : "");
            return _result;
        }
    }
}
