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

        public static async Task EnsureYearLevelsAvailableAsync(SeamsDbContext dbContext, IEnumerable<int> yearLevelIds)
        {
            var ids = yearLevelIds.Distinct().ToList();
            var availableCount = await dbContext.YearLevels
                .CountAsync(y => ids.Contains(y.YearLevelId) && !y.IsDeactivated);
            if (availableCount != ids.Count)
                throw new UnavailableReferenceException("A selected year level is not available.");
        }
    }
}
