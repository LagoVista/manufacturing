namespace LagoVista.PickAndPlace.Models
{
    // Preview-only dropout hysteresis. Never synthesizes a measurement or
    // advances stabilization on a missed frame. Explicit context resets win.
    public sealed class HeldPartTrackGrace
    {
        public const int MaximumMisses = 2;
        public const long MaximumAgeMs = 350;
        private long? _lastAccepted;
        public int Misses { get; private set; }

        public void Accepted(long now)
        {
            _lastAccepted = now;
            Misses = 0;
        }

        public bool CanContinue(long now) => _lastAccepted.HasValue &&
            now >= _lastAccepted.Value && now - _lastAccepted.Value <= MaximumAgeMs &&
            Misses <= MaximumMisses;

        public bool TryHold(bool wasStable, long now)
        {
            if (!wasStable || !CanContinue(now) || Misses >= MaximumMisses)
            {
                Reset();
                return false;
            }
            Misses++;
            return true;
        }

        public void Reset()
        {
            _lastAccepted = null;
            Misses = 0;
        }
    }
}
