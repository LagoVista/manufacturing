using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    // Coordinates in image millimeters (positive X right, Y down).
    // Angle is the directed vector from the two-terminal row to the opposing
    // one/three-terminal row. It is not yet a PCB placement angle or pin-1 ID.
    public static class AsymmetricPinPattern
    {
        public sealed class Pin
        {
            public Pin(double x, double y, double? axis = null)
            {
                X = x;
                Y = y;
                Axis = axis;
            }

            public double X { get; }
            public double Y { get; }
            public double? Axis { get; }
        }

        public sealed class Pose
        {
            public Pose(double x, double y, double angle, double span, double across, IReadOnlyList<Pin> pins)
            {
                X = x;
                Y = y;
                Angle = angle;
                Span = span;
                Across = across;
                Pins = pins;
            }

            public double X { get; }
            public double Y { get; }
            public double Angle { get; }
            public double Span { get; }
            public double Across { get; }
            public IReadOnlyList<Pin> Pins { get; }
        }

        public static int PinCountForPackage(string key)
        {
            switch (key?.Trim().ToLowerInvariant())
            {
                case "sot233":
                case "sot23-3":
                case "sot-23-3":
                    return 3;
                case "sot235":
                case "sot23-5":
                case "sot-23-5":
                    return 5;
                default:
                    return 0;
            }
        }

        public static double AngleDelta(double a, double b)
        {
            var delta = (a - b) % 360;
            if (delta >= 180) delta -= 360;
            if (delta < -180) delta += 360;
            return delta;
        }

        public static bool Consistent(Pose a, Pose b) =>
            Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)) <= 0.10 &&
            Math.Abs(AngleDelta(a.Angle,b.Angle)) <= 5 &&
            Math.Abs(a.Span-b.Span) <= 0.20 && Math.Abs(a.Across-b.Across) <= 0.20;

        // Require every qualified blob to participate. No partial pattern or
        // arbitrary best match among competing geometries in this first cut.
        public static Pose Fit(IReadOnlyList<Pin> pins, int count)
        {
            if ((count != 3 && count != 5) || pins == null || pins.Count != count ||
                pins.Any(p => p == null || !double.IsFinite(p.X) || !double.IsFinite(p.Y))) return null;
            var matches = new List<Pose>();
            for (int i = 0; i < pins.Count; i++)
            for (int j = i+1; j < pins.Count; j++)
            {
                var a = pins[i]; var b = pins[j];
                var dx = b.X-a.X; var dy = b.Y-a.Y;
                var span = Math.Sqrt(dx*dx+dy*dy);
                // Provisional SOT23 terminal-centroid geometry (not PCB pad extents).
                if (span < 1.3 || span > 2.5) continue;
                var ux = dx/span; var uy = dy/span;
                var nx = -uy; var ny = ux;
                var mx = (a.X+b.X)/2; var my = (a.Y+b.Y)/2;
                var other = pins.Where((_, k) => k != i && k != j)
                    .Select(p => (Along: (p.X-mx)*ux+(p.Y-my)*uy, Across: (p.X-mx)*nx+(p.Y-my)*ny))
                    .OrderBy(p => p.Along).ToArray();
                var across = other.Average(p => p.Across);
                if (Math.Abs(across) < 1.1 || Math.Abs(across) > 2.8 ||
                    other.Any(p => Math.Abs(p.Across-across)>0.18)) continue;
                var expected = count == 3 ? new[] {0.0} : new[] {-span/2,0.0,span/2};
                if (other.Where((p,k) => Math.Abs(p.Along-expected[k])>0.18).Any()) continue;
                var sign = Math.Sign(across);
                var angle = (Math.Atan2(ny*sign,nx*sign)*180/Math.PI+360)%360;
                // Three centroids can approximate an equilateral triangle.
                // An elongated terminal's undirected long axis should point
                // across the package, not along the row. Round blobs provide
                // no axis evidence. Never invent orientation from ambiguity.
                var directed = pins.Where(p => p.Axis.HasValue && double.IsFinite(p.Axis.Value)).ToArray();
                if (directed.Length >= 2 && directed.Any(p =>
                {
                    var delta=Math.Abs(AngleDelta(p.Axis.Value,angle));
                    return Math.Min(delta,180-delta)>25;
                })) continue;
                matches.Add(new Pose(mx+nx*across/2,my+ny*across/2,angle,span,Math.Abs(across),pins.ToArray()));
            }
            return matches.Count == 1 ? matches[0] : null;
        }
    }

    public sealed class AsymmetricPinTrack
    {
        private readonly HeldPartTrackGrace _grace = new HeldPartTrackGrace();
        private readonly Queue<AsymmetricPinPattern.Pose> _samples = new Queue<AsymmetricPinPattern.Pose>();
        private AsymmetricPinPattern.Pose _anchor;
        public int Count { get; private set; }
        public bool Held { get; private set; }
        public AsymmetricPinPattern.Pose Current { get; private set; }
        public bool Stable(int required) => Count >= Math.Max(3,required) && Current != null && !Held;
        public void Reset()
        {
            _grace.Reset(); _samples.Clear(); _anchor=null; Current=null; Count=0; Held=false;
        }
        public void Observe(AsymmetricPinPattern.Pose sample, int required, long now)
        {
            var consistent = sample != null && _anchor != null && AsymmetricPinPattern.Consistent(sample,_anchor);
            if (sample == null || (_anchor != null && !consistent))
            {
                if (_grace.TryHold(Current != null && Count >= Math.Max(3,required),now))
                { Held=true; return; }
                Reset();
                if (sample == null) return;
            }
            if (_anchor == null || !_grace.CanContinue(now))
            { Reset(); _anchor=sample; }
            _grace.Accepted(now); Held=false; Count++;
            _samples.Enqueue(sample);
            if (_samples.Count>12) _samples.Dequeue();
            var angle=(_anchor.Angle+_samples.Average(p=>AsymmetricPinPattern.AngleDelta(p.Angle,_anchor.Angle))+360)%360;
            Current=new AsymmetricPinPattern.Pose(_samples.Average(p=>p.X),_samples.Average(p=>p.Y),angle,
                _samples.Average(p=>p.Span),_samples.Average(p=>p.Across),sample.Pins);
        }
    }
}
