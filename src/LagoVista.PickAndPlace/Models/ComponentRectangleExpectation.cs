using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    // Runtime-only package dimensions, in mm. Not a saved vision profile.
    // A body-sized rectangle is a geometry candidate, not presence evidence.
    public sealed class ComponentRectangleExpectation
    {
        public double LongMm { get; }
        public double ShortMm { get; }
        public string PackageId { get; }
        public bool IsPocket { get; private set; }
        // Runtime strategy selection, not a saved optical profile.
        public int AsymmetricPinCount { get; private set; }
        public static ComponentRectangleExpectation ForInspection(string packageId, string packageKey, double length, double width)
        {
            var result = new ComponentRectangleExpectation(packageId, length, width);
            result.AsymmetricPinCount = AsymmetricPinPattern.PinCountForPackage(packageKey);
            return result;
        }
        public bool IsProvisional { get; private set; }
        public string TargetLabel => IsPocket ? (IsProvisional ? "POCKET ESTIMATE" : "POCKET") : "BODY";

        public static ComponentRectangleExpectation ForPocket(string packageId, double length, double width, double? pocketLength, double? pocketWidth)
        {
            var configured = pocketLength.HasValue && pocketWidth.HasValue && Valid(pocketLength.Value) && Valid(pocketWidth.Value);
            // Preview only: total clearance estimate, not authoritative tape geometry.
            var result = new ComponentRectangleExpectation(packageId, configured ? pocketLength.Value : length + 0.2,
                configured ? pocketWidth.Value : width + 0.2);
            result.IsPocket = true;
            result.IsProvisional = !configured;
            return result;
        }
        public ComponentRectangleExpectation(string packageId, double length, double width)
        {
            if (!Valid(length) || !Valid(width)) throw new ArgumentException("Positive package dimensions required.");
            PackageId = packageId;
            LongMm = Math.Max(length, width);
            ShortMm = Math.Min(length, width);
        }
        private static bool Valid(double value) => value > 0 && !double.IsNaN(value) && !double.IsInfinity(value);
        public bool TryScore(double widthMm, double heightMm, double fill, out double score)
            => TryScore(widthMm, heightMm, fill, out score, out _);

        public bool TryScore(double widthMm, double heightMm, double fill, out double score, out string reason)
        {
            score = double.PositiveInfinity;
            reason = "INVALID GEOMETRY";
            if (!Valid(widthMm) || !Valid(heightMm) || !Valid(fill)) return false;
            if (fill < 0.65 || fill > 1.01) { reason = "CONTOUR FILL"; return false; }
            var longError = Math.Abs(Math.Max(widthMm, heightMm) / LongMm - 1);
            var shortError = Math.Abs(Math.Min(widthMm, heightMm) / ShortMm - 1);
            score = longError + shortError;
            if (longError > 0.25) { reason = "LENGTH"; return false; }
            if (shortError > 0.25) { reason = "WIDTH"; return false; }
            reason = "MATCH";
            return true;
        }

        // Canny may report both sides of the same edge. Merge only nearby,
        // similarly sized candidates; never choose between distinct objects.
        public sealed class Candidate
        {
            public int Index { get; }
            public double X { get; }
            public double Y { get; }
            public double Width { get; }
            public double Height { get; }
            public double Fill { get; }

            public Candidate(int index, double x, double y, double width, double height, double fill)
            {
                Index = index;
                X = x;
                Y = y;
                Width = width;
                Height = height;
                Fill = fill;
            }
        }

        public int? Select(IReadOnlyList<Candidate> candidates, out int eligible)
        {
            var matches = new List<(Candidate Shape, double Score)>();
            foreach (var c in candidates)
                if (TryScore(c.Width, c.Height, c.Fill, out var score) &&
                    !double.IsNaN(c.X) && !double.IsInfinity(c.X) &&
                    !double.IsNaN(c.Y) && !double.IsInfinity(c.Y))
                    matches.Add((c, score));
            eligible = matches.Count;
            if (eligible == 0) return null;
            var best = matches.OrderBy(c => c.Score).First().Shape;
            foreach (var match in matches)
            {
                var c = match.Shape;
                var distance = Math.Sqrt(Math.Pow(c.X - best.X, 2) + Math.Pow(c.Y - best.Y, 2));
                if (distance > 0.12 ||
                    Math.Abs(Math.Max(c.Width,c.Height) - Math.Max(best.Width,best.Height)) > 0.15 ||
                    Math.Abs(Math.Min(c.Width,c.Height) - Math.Min(best.Width,best.Height)) > 0.15)
                    return null;
            }
            return best.Index;
        }
    }
}
