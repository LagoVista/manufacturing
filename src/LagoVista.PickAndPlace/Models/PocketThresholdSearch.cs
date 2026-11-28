using System;
using System.Collections.Generic;

namespace LagoVista.PickAndPlace.Models
{
    // Ordered, bounded trial set. The last successful threshold is preferred
    // to avoid flicker; the saved manual value is a seed, never overwritten.
    public static class PocketThresholdSearch
    {
        public static IReadOnlyList<int> Candidates(double otsu, double manual, int? previous)
        {
            var result = new List<int>();
            void Add(double value)
            {
                if (double.IsNaN(value) || double.IsInfinity(value)) return;
                var threshold = (int)Math.Round(Math.Max(1, Math.Min(254, value)));
                if (!result.Contains(threshold)) result.Add(threshold);
            }
            if (previous.HasValue) Add(previous.Value);
            Add(otsu);
            Add(manual);
            Add(otsu + 12);
            Add(otsu - 12);
            Add(otsu + 25);
            Add(otsu - 25);
            return result;
        }
    }
}
