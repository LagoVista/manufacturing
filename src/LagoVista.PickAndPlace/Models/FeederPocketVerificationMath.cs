namespace LagoVista.PickAndPlace.Models
{
    /// <summary>
    /// Pure pocket-index validation for operator-supervised checks.
    /// Never updates CurrentPartIndex or feeder inventory.
    /// </summary>
    public static class FeederPocketVerificationMath
    {
        public const int MaxAdditionalPockets = 10;

        public static bool TryAdvanceSearch(int startingIndex, int inspectedIndex, int capacity,
            PocketPresenceDecision decision, out int next)
        {
            next = 0;
            if (decision != PocketPresenceDecision.Empty || startingIndex < 1 ||
                inspectedIndex < startingIndex || inspectedIndex >= capacity ||
                (long)inspectedIndex - startingIndex >= MaxAdditionalPockets)
                return false;
            next = inspectedIndex + 1;
            return true;
        }

        public static bool TryGetInspectionIndex(
            int startingIndex, int capacity, bool preceding, out int index)
        {
            index = 0;
            if (startingIndex < 1 || capacity < 1 || startingIndex > capacity ||
                (preceding && startingIndex <= 1))
                return false;

            index = preceding ? startingIndex - 1 : startingIndex;
            return true;
        }
    }
}
