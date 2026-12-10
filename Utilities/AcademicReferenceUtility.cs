using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;

namespace SeamsApp.Utilities
{
    public static class AcademicReferenceUtility
    {
        public static async Task EnsureProgramAvailableAsync(SeamsDbContext dbContext, int programId)
        {
            var available = await dbContext.AcademicPrograms
                .AnyAsync(p => p.AcademicProgramId == programId && !p.IsDeactivated);
            if (!available)
                throw new UnavailableReferenceException("The selected program is not available.");
        }

        public static Task EnsureProgramsAvailableAsync(SeamsDbContext dbContext, IEnumerable<int> programIds)
        {
            return EnsureAvailableAsync(
                programIds,
                ids => dbContext.AcademicPrograms.CountAsync(p => ids.Contains(p.AcademicProgramId) && !p.IsDeactivated),
                "A selected program is not available.");
        }

        public static Task EnsureYearLevelsAvailableAsync(SeamsDbContext dbContext, IEnumerable<int> yearLevelIds)
        {
            return EnsureAvailableAsync(
                yearLevelIds,
                ids => dbContext.YearLevels.CountAsync(y => ids.Contains(y.YearLevelId) && !y.IsDeactivated),
                "A selected year level is not available.");
        }

        private static async Task EnsureAvailableAsync(
            IEnumerable<int> ids,
            Func<List<int>, Task<int>> countAvailableAsync,
            string errorMessage)
        {
            var distinctIds = ids.Distinct().ToList();
            var availableCount = await countAvailableAsync(distinctIds);
            if (availableCount != distinctIds.Count)
                throw new UnavailableReferenceException(errorMessage);
        }
    }
}
