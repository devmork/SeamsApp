using Microsoft.EntityFrameworkCore;
using SeamsApp.Data;
using SeamsApp.DTOs.AcademicProgram;
using SeamsApp.Interfaces.Services.Commands;
using SeamsApp.Models;

namespace SeamsApp.Services
{
    public class AcademicProgramService : IAcademicProgramService
    {
        private readonly SeamsDbContext _dbContext;

        public AcademicProgramService(SeamsDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task<IEnumerable<AcademicProgramResponse>> GetAllAsync()
        {
            var programs = await _dbContext.AcademicPrograms
                .OrderBy(p => p.Name)
                .ToListAsync();
            return programs.Select(ToResponse).ToList();
        }

        public async Task<IEnumerable<AcademicProgramResponse>> GetActiveAsync()
        {
            var programs = await _dbContext.AcademicPrograms
                .Where(p => !p.IsDeactivated)
                .OrderBy(p => p.Name)
                .ToListAsync();
            return programs.Select(ToResponse).ToList();
        }

        public async Task<AcademicProgramResponse> CreateAsync(AcademicProgramRequest request)
        {
            var name = request.Name.Trim();
            if (await _dbContext.AcademicPrograms.AnyAsync(p => p.Name == name))
                throw new InvalidOperationException($"A program named '{name}' already exists.");

            var program = new AcademicProgram { Name = name };
            _dbContext.AcademicPrograms.Add(program);
            await _dbContext.SaveChangesAsync();

            return ToResponse(program);
        }

        public async Task<AcademicProgramResponse?> UpdateAsync(int programId, AcademicProgramRequest request)
        {
            var program = await _dbContext.AcademicPrograms
                .FirstOrDefaultAsync(p => p.AcademicProgramId == programId);
            if (program == null) return null;

            var name = request.Name.Trim();
            if (await _dbContext.AcademicPrograms.AnyAsync(p =>
                    p.Name == name && p.AcademicProgramId != programId))
                throw new InvalidOperationException($"A program named '{name}' already exists.");

            program.Name = name;
            await _dbContext.SaveChangesAsync();

            return ToResponse(program);
        }

        public async Task<AcademicProgramResponse?> SetActiveAsync(int programId, bool isActive)
        {
            var program = await _dbContext.AcademicPrograms
                .FirstOrDefaultAsync(p => p.AcademicProgramId == programId);
            if (program == null) return null;

            program.IsDeactivated = !isActive;
            await _dbContext.SaveChangesAsync();

            return ToResponse(program);
        }

        private static AcademicProgramResponse ToResponse(AcademicProgram program) => new()
        {
            ProgramId = program.AcademicProgramId,
            Name = program.Name,
            IsDeactivated = program.IsDeactivated
        };
    }
}
