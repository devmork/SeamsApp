using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SeamsApp.Models;
using SeamsApp.Models.Base;

namespace SeamsApp.Data
{
    public class SeamsDbContext : IdentityDbContext<User, IdentityRole<int>, int>
    {
        public SeamsDbContext(DbContextOptions<SeamsDbContext> options) : base(options)
        {
        }

        public DbSet<Attendance> Attendances { get; set; }
        public DbSet<AttendanceRecord> AttendanceRecords { get; set; }
        public DbSet<Event> Events { get; set; }
        public DbSet<Student> Students { get; set; }
        public DbSet<StudentApplication> StudentApplications { get; set; }
        public DbSet<Department> Departments { get; set; }
        public DbSet<RefreshToken> RefreshTokens { get; set; }
        public DbSet<AcademicProgram> AcademicPrograms { get; set; }
        public DbSet<YearLevel> YearLevels { get; set; }
        public DbSet<EventYearLevel> EventYearLevels { get; set; }
        public DbSet<EventProgramTarget> EventProgramTargets { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<AcademicProgram>()
                .HasIndex(p => p.Name)
                .IsUnique();

            builder.Entity<YearLevel>()
                .HasIndex(y => y.Name)
                .IsUnique();

            // Programs and year levels are never hard-deleted; Restrict keeps every reference intact.
            builder.Entity<Student>()
                .HasOne(s => s.YearLevel)
                .WithMany()
                .HasForeignKey(s => s.YearLevelId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Student>()
                .HasOne(s => s.AcademicProgram)
                .WithMany()
                .HasForeignKey(s => s.ProgramId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<StudentApplication>()
                .HasOne(a => a.YearLevel)
                .WithMany()
                .HasForeignKey(a => a.YearLevelId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<StudentApplication>()
                .HasOne(a => a.AcademicProgram)
                .WithMany()
                .HasForeignKey(a => a.ProgramId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<EventYearLevel>(entity =>
            {
                entity.HasKey(t => new { t.EventId, t.YearLevelId });
                entity.HasOne(t => t.Event)
                    .WithMany(e => e.YearLevelTargets)
                    .HasForeignKey(t => t.EventId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(t => t.YearLevel)
                    .WithMany()
                    .HasForeignKey(t => t.YearLevelId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<EventProgramTarget>(entity =>
            {
                entity.HasKey(t => new { t.EventId, t.ProgramId });
                entity.HasOne(t => t.Event)
                    .WithMany(e => e.ProgramTargets)
                    .HasForeignKey(t => t.EventId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(t => t.Program)
                    .WithMany()
                    .HasForeignKey(t => t.ProgramId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            builder.Entity<Student>()
                .HasOne(s => s.User)
                .WithOne(u => u.Student)
                .HasForeignKey<Student>(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // SchoolStudentId is the natural key used by attendance records.
            builder.Entity<Student>()
                .HasAlternateKey(s => s.SchoolStudentId);

            builder.Entity<AttendanceRecord>()
                .HasOne(r => r.Attendance)
                .WithMany(a => a.AttendanceRecords)
                .HasForeignKey(r => r.AttendanceID)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<AttendanceRecord>()
                .HasOne<Student>()
                .WithMany()
                .HasForeignKey(r => r.SchoolStudentID)
                .HasPrincipalKey(s => s.SchoolStudentId)
                .OnDelete(DeleteBehavior.Restrict);

            // A student can only be logged once per session, even under concurrent scans.
            builder.Entity<AttendanceRecord>()
                .HasIndex(r => new { r.AttendanceID, r.SchoolStudentID })
                .IsUnique();

            builder.Entity<User>()
                .HasOne(u => u.Department)
                .WithMany()
                .HasForeignKey(u => u.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Event>()
                .HasOne(e => e.Department)
                .WithMany()
                .HasForeignKey(e => e.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<RefreshToken>(entity =>
            {
                entity.Property(t => t.TokenHash).HasMaxLength(64);
                entity.Property(t => t.RevokeReason).HasMaxLength(32);
                entity.HasIndex(t => t.TokenHash).IsUnique();
                entity.HasOne<User>()
                    .WithMany()
                    .HasForeignKey(t => t.UserId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}
