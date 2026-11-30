using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LagoVista.Core.Interfaces;
using LagoVista.Core.IOC;
using LagoVista.Core.PlatformSupport;

namespace LagoVista.PickAndPlace.Models
{
    public enum PocketOperatorChoice
    {
        Abort,
        Present,
        EmptyAdvance
    }

    // Implemented by the desktop popup service. A missing implementation
    // must never silently fall back to a two-button dialog.
    public interface IPocketOperatorConfirmation
    {
        Task<PocketOperatorChoice> ConfirmPocketAsync(string location, bool expectEmpty);
    }

    // Appearance only. A matching pocket contour is never presence evidence.
    // References are explicitly labeled by an operator under the active profile.
    public static class TapePocketPresence
    {
        public const int FeatureCount=LagoVista.Manufacturing.Models.PocketAppearanceReference.FeatureCount;
        public const double MinimumSeparation=0.06;
        public const int DenseWidth=60;
        public const int DenseHeight=36;

        // White-tape v2: five long-axis bands, each with mean brightness,
        // local contrast and internal edge strength. Keep the existing
        // 15-value contract; context versions separate old and new features.
        public static double[] DescribeDenseWhitePocket(double[,] patch)
        {
            if(patch==null || patch.GetLength(0)!=DenseHeight ||
                patch.GetLength(1)!=DenseWidth) return null;
            foreach(var value in patch)
                if(!BoardRigidTransform.Finite(value) || value<0 || value>1) return null;
            var features=new double[FeatureCount];
            const int bandWidth=DenseWidth/5;
            for(int band=0;band<5;band++)
            {
                double sum=0,squares=0,edges=0;
                int edgeCount=0;
                int start=band*bandWidth,end=start+bandWidth;
                for(int y=0;y<DenseHeight;y++)
                    for(int x=start;x<end;x++)
                    {
                        var pixel=patch[y,x];
                        sum+=pixel;
                        squares+=pixel*pixel;
                        if(x+1<end) { edges+=Math.Abs(pixel-patch[y,x+1]); edgeCount++; }
                        if(y+1<DenseHeight) { edges+=Math.Abs(pixel-patch[y+1,x]); edgeCount++; }
                    }
                var count=bandWidth*DenseHeight;
                var mean=sum/count;
                features[band*3]=mean;
                features[band*3+1]=Math.Min(1,2*Math.Sqrt(Math.Max(0,squares/count-mean*mean)));
                features[band*3+2]=Math.Min(1,4*edges/edgeCount);
            }
            return features;
        }
        // Verified pocket geometry is mandatory; unknown appearance is advisory.
        // This does not authorize unattended job motion or bypass vacuum checks.
        public static bool AllowsSupervisedPickup(bool geometryVerified,PocketPresenceDecision presence) =>
            geometryVerified && (presence==PocketPresenceDecision.Present || presence==PocketPresenceDecision.Ambiguous);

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

        public static PocketPresenceDecision EvaluateConsensus(IReadOnlyList<double[]> samples,
            double[] occupied, double[] empty)
        {
            if (samples == null || samples.Count != 3 || samples.Any(s => !Valid(s)) ||
                samples.Any(a => samples.Any(b => Distance(a,b) > 0.045)))
                return PocketPresenceDecision.Ambiguous;
            var first = Evaluate(samples[0], occupied, empty);
            return samples.All(s => Evaluate(s, occupied, empty) == first)
                ? first : PocketPresenceDecision.Ambiguous;
        }

        // The shared decision boundary. A supervised index search may ask
        // the operator to visually identify the expected pocket even when
        // optical geometry is missing. Never interpret missing geometry as
        // an automatic presence/empty result or pickup authorization.
        public static async Task<PocketPresenceDecision> ResolveUnknownAsync(
            bool geometryVerified, PocketPresenceDecision decision,
            Func<Task<PocketOperatorChoice>> ask, CancellationToken token,
            bool allowManualPocketIdentification = false)
        {
            token.ThrowIfCancellationRequested();
            if (!geometryVerified)
            {
                if (!allowManualPocketIdentification)
                    return PocketPresenceDecision.CameraUnavailable;
                decision = PocketPresenceDecision.Ambiguous;
            }
            if (decision == PocketPresenceDecision.Present || decision == PocketPresenceDecision.Empty)
                return decision;
            if (decision != PocketPresenceDecision.Ambiguous || ask == null)
                return decision;
            var answer = await ask();
            token.ThrowIfCancellationRequested();
            return answer == PocketOperatorChoice.Present ? PocketPresenceDecision.Present :
                answer == PocketOperatorChoice.EmptyAdvance ? PocketPresenceDecision.Empty :
                PocketPresenceDecision.OperatorAborted;
        }

        public static Task<PocketPresenceDecision> ConfirmUnknownAtPocketAsync(
            bool geometryVerified, PocketPresenceDecision decision, string location, CancellationToken token,
            bool allowManualPocketIdentification = false, bool expectEmpty = false)
            => ResolveUnknownAsync(geometryVerified, decision, async () =>
            {
                if (!SLWIOC.TryResolve(typeof(IPopupServices), out var service) ||
                    !(service is IPocketOperatorConfirmation popup))
                    return PocketOperatorChoice.Abort;
                return await popup.ConfirmPocketAsync(location, expectEmpty);
            }, token, allowManualPocketIdentification);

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
            _result=TapePocketPresence.EvaluateConsensus(_samples,occupied,empty);
            Diagnostic=FormattableString.Invariant($"{match} | Spread {spread:F3} (max 0.045)")+
                (spread>0.045 ? " | Unstable appearance" : !agree ? " | Frames disagree" :
                    first==PocketPresenceDecision.Ambiguous ? " | No confident match" : "");
            return _result;
        }
    }
}
