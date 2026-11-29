using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.Manufacturing.Models
{
    // Learned appearance belongs to the component/package, never the holder.
    // Context identifies the compatible tape and camera acquisition conditions.
    public sealed class PocketAppearanceReference
    {
        public const int FeatureCount = 15;
        public string Context { get; set; }
        public double[] Occupied { get; set; }
        public double[] Empty { get; set; }

        public static bool ValidSample(double[] sample) => sample != null &&
            sample.Length == FeatureCount && sample.All(v => !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0 && v <= 1);

        public static PocketAppearanceReference Find(IEnumerable<PocketAppearanceReference> references, string context)
            => String.IsNullOrWhiteSpace(context) ? null : references?.FirstOrDefault(r => r != null && r.Context == context);

        public static void Teach(List<PocketAppearanceReference> references, PocketAppearanceTeaching teaching)
        {
            if (references == null || teaching == null || !teaching.IsValid())
                throw new ArgumentException("Invalid pocket appearance teaching.");
            var reference = Find(references, teaching.Context);
            if (reference == null)
            {
                reference = new PocketAppearanceReference { Context = teaching.Context };
                references.Add(reference);
            }
            if (teaching.Occupied) reference.Occupied = (double[])teaching.Sample.Clone();
            else reference.Empty = (double[])teaching.Sample.Clone();
        }

        // Resolve labels independently so a component can override occupied
        // appearance while inheriting the shared package's empty pocket.
        // Invalid explicit data is not silently replaced with a generic sample.
        public static PocketAppearanceReference Resolve(IEnumerable<PocketAppearanceReference> component,
            IEnumerable<PocketAppearanceReference> package, string context, out string source)
        {
            var c = Find(component, context);
            var p = Find(package, context);
            source = c?.Occupied != null || c?.Empty != null
                ? (c.Occupied != null && c.Empty != null ? "component" : "component + package fallback")
                : p != null ? "package" : "not taught";
            return new PocketAppearanceReference
            {
                Context = context,
                Occupied = c?.Occupied ?? p?.Occupied,
                Empty = c?.Empty ?? p?.Empty
            };
        }
    }

    public sealed class PocketAppearanceTeaching
    {
        public string Context { get; set; }
        public bool Occupied { get; set; }
        public double[] Sample { get; set; }
        public bool IsValid() => !String.IsNullOrWhiteSpace(Context) && Context.Length <= 1024 &&
            PocketAppearanceReference.ValidSample(Sample);
    }
}
