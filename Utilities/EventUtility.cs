using SeamsApp.Models;

namespace SeamsApp.Utilities
{
    public static class EventUtility
    {
        /// <summary>
        /// Events with no year-level targets are visible to everyone; targeted events only
        /// match a student whose year-level id is one of their targets.
        /// </summary>
        public static bool AppliesToYearLevel(Event ev, int? studentYearLevelId)
        {
            if (ev.YearLevelTargets.Count == 0)
                return true;

            return studentYearLevelId != null
                && ev.YearLevelTargets.Any(t => t.YearLevelId == studentYearLevelId);
        }

        /// <summary>
        /// Events with no program targets are visible to everyone; targeted events only
        /// match a student whose program id is one of their targets.
        /// </summary>
        public static bool AppliesToProgram(Event ev, int? studentProgramId)
        {
            if (ev.ProgramTargets.Count == 0)
                return true;

            return studentProgramId != null
                && ev.ProgramTargets.Any(t => t.ProgramId == studentProgramId);
        }

        /// <summary>
        /// A student matches an event only when both targeting dimensions match:
        /// an empty list is unrestricted in that dimension, and a student with no
        /// value in a restricted dimension never matches.
        /// </summary>
        public static bool AppliesToStudent(Event ev, int? studentProgramId, int? studentYearLevelId) =>
            AppliesToProgram(ev, studentProgramId) && AppliesToYearLevel(ev, studentYearLevelId);
    }
}
