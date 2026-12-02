namespace PredictiveText
{
    /// <summary>What this build includes.</summary>
    internal static class Features
    {
        /// <summary>
        /// The AI helpers (online ranking and learning with Claude / Jev, and the local AI model). Off in the beta for
        /// testers: nothing goes online, nothing big is downloaded, and their Settings page is hidden.
        /// </summary>
        public const bool Ai = false;
    }
}
