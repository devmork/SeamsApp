using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.YearLevel;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;

namespace SeamsApp.Services
{
    public class YearLevelService : IYearLevelService
    {
        private readonly SeamsDbContext _dbContext;

        public YearLevelService(SeamsDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task<IEnumerable<YearLevelResponse>> GetAllAsync()
        {
            var yearLevels = await _dbContext.YearLevels
                .OrderBy(y => y.SortOrder)
                .ThenBy(y => y.Name)
                .ToListAsync();
            return yearLevels.Select(ToResponse).ToList();
        }

        public async Task<IEnumerable<YearLevelResponse>> GetActiveAsync()
        {
            var yearLevels = await _dbContext.YearLevels
                .Where(y => !y.IsDeactivated)
                .OrderBy(y => y.SortOrder)
                .ThenBy(y => y.Name)
                .ToListAsync();
            return yearLevels.Select(ToResponse).ToList();
        }

        public async Task<YearLevelResponse> CreateAsync(YearLevelRequest request)
        {
            var name = request.Name.Trim();
            if (await _dbContext.YearLevels.AnyAsync(y => y.Name == name))
                throw new InvalidOperationException($"A year level named '{name}' already exists.");

            var yearLevel = new YearLevel
            {
                Name = name,
                SortOrder = request.SortOrder
            };
            _dbContext.YearLevels.Add(yearLevel);
            await _dbContext.SaveChangesAsync();

            return ToResponse(yearLevel);
        }

        public async Task<YearLevelResponse?> UpdateAsync(int yearLevelId, YearLevelRequest request)
        {
            var yearLevel = await _dbContext.YearLevels
                .FirstOrDefaultAsync(y => y.YearLevelId == yearLevelId);
            if (yearLevel == null) return null;

            var name = request.Name.Trim();
            if (await _dbContext.YearLevels.AnyAsync(y =>
                    y.Name == name && y.YearLevelId != yearLevelId))
                throw new InvalidOperationException($"A year level named '{name}' already exists.");

            yearLevel.Name = name;
            yearLevel.SortOrder = request.SortOrder;
            await _dbContext.SaveChangesAsync();

            return ToResponse(yearLevel);
        }

        public async Task<YearLevelResponse?> SetActiveAsync(int yearLevelId, bool isActive)
        {
            var yearLevel = await _dbContext.YearLevels
                .FirstOrDefaultAsync(y => y.YearLevelId == yearLevelId);
            if (yearLevel == null) return null;

            yearLevel.IsDeactivated = !isActive;
            await _dbContext.SaveChangesAsync();

            return ToResponse(yearLevel);
        }

        private static YearLevelResponse ToResponse(YearLevel yearLevel) => new()
        {
            YearLevelId = yearLevel.YearLevelId,
            Name = yearLevel.Name,
            SortOrder = yearLevel.SortOrder,
            IsDeactivated = yearLevel.IsDeactivated
        };
    }
}
