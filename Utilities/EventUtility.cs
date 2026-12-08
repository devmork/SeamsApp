using SeamsApp.Models;

namespace SeamsApp.Utilities
{
    public static class EventUtility
    {
        /// <summary>
        /// Events with no year-level targets are visible to everyone; scoped events only
        /// match a student whose year-level id is one of their targets.
        /// </summary>
        public static bool AppliesToYearLevel(Event ev, int? studentYearLevelId)
        {
            if (ev.YearLevelTargets.Count == 0)
                return true;

            return studentYearLevelId != null
                && ev.YearLevelTargets.Any(t => t.YearLevelId == studentYearLevelId);
        }
    }
}
