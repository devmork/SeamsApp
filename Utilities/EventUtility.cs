using SeamsApp.Models;

namespace SeamsApp.Utilities
{
    public static class EventUtility
    {
        /// <summary>
        /// Events with no TargetYearLevels are visible to everyone; scoped events only
        /// match a student whose year level appears in the comma-separated list.
        /// </summary>
        public static bool AppliesToYearLevel(Event ev, string? studentYearLevel)
        {
            if (string.IsNullOrWhiteSpace(ev.TargetYearLevels))
                return true;

            if (string.IsNullOrWhiteSpace(studentYearLevel))
                return false;

            return ev.TargetYearLevels
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Any(s => string.Equals(s, studentYearLevel.Trim(), StringComparison.OrdinalIgnoreCase));
        }
    }
}

