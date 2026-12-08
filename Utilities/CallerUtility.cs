using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;

namespace SeamsApp.Utilities
{
    /// <summary>Shared lookup of the acting account's user id and department.</summary>
    internal static class CallerUtility
    {
        public static async Task<(int UserId, int? DepartmentId)> GetCallerAsync(
            SeamsDbContext dbContext,
            IHttpContextAccessor httpContextAccessor)
        {
            var userId = ClaimsUtility.GetUserIdFromClaims(httpContextAccessor.HttpContext!);
            var user = await dbContext.Users
                .Where(u => u.Id == userId)
                .Select(u => new { u.DepartmentId })
                .FirstOrDefaultAsync();
            return (userId, user?.DepartmentId);
        }
    }
}
