using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    public sealed class RectangleThresholdSample
    {
        public RectangleThresholdSample(int threshold,double x,double y,double length,double width,double angle)
        { Threshold=threshold; X=x; Y=y; Length=length; Width=width; Angle=angle; }
        public int Threshold { get; }
        public double X { get; }
        public double Y { get; }
        public double Length { get; }
        public double Width { get; }
        public double Angle { get; }
        public bool IsConsistentWith(RectangleThresholdSample other,bool requireAngle)
        {
            var angle=Math.Abs(Angle-other.Angle)%180;
            angle=Math.Min(angle,180-angle);
            return Math.Sqrt(Math.Pow(X-other.X,2)+Math.Pow(Y-other.Y,2))<=0.075 &&
                Math.Abs(Length-other.Length)<=0.15 && Math.Abs(Width-other.Width)<=0.15 &&
                (!requireAngle || angle<=5);
        }
    }

    public sealed class RectangleThresholdRange
    {
        public int Minimum { get; private set; }
        public int Maximum { get; private set; }
        public RectangleThresholdSample Selected { get; private set; }

        // Null trials break ranges. Require three adjacent, mutually consistent
        // observations on the same frame; reject competing geometries.
        public static RectangleThresholdRange Select(IReadOnlyList<RectangleThresholdSample> samples,int step,bool requireAngle)
        {
            if(step<=0) throw new ArgumentOutOfRangeException(nameof(step));
            var runs=new List<List<RectangleThresholdSample>>();
            for(int start=0;start<samples.Count;start++)
            {
                if(samples[start]==null) continue;
                var run=new List<RectangleThresholdSample>{samples[start]};
                for(int i=start+1;i<samples.Count;i++)
                {
                    var next=samples[i];
                    if(next==null || next.Threshold-run[run.Count-1].Threshold!=step ||
                        run.Any(p=>!p.IsConsistentWith(next,requireAngle))) break;
                    run.Add(next);
                }
                if(run.Count>=3) runs.Add(run);
            }
            if(runs.Count==0) return null;
            var best=runs.OrderByDescending(x=>x.Count).First();
            var middle=best[best.Count/2];
            if(runs.Any(x=>!x[x.Count/2].IsConsistentWith(middle,requireAngle))) return null;
            return new RectangleThresholdRange{Minimum=best[0].Threshold,Maximum=best[best.Count-1].Threshold,Selected=middle};
        }
    }
}
