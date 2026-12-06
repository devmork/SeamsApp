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
        public DbSet<School> Schools { get; set; }
        public DbSet<SchoolEmailDomain> SchoolEmailDomains { get; set; }
        public DbSet<Subscription> Subscriptions { get; set; }
        public DbSet<SchoolAdminInvitation> SchoolAdminInvitations { get; set; }
        public DbSet<Department> Departments { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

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

            // A signup's email domain identifies exactly one school.
            builder.Entity<SchoolEmailDomain>()
                .HasIndex(d => d.Domain)
                .IsUnique();

            builder.Entity<SchoolEmailDomain>()
                .HasOne(d => d.School)
                .WithMany(s => s.EmailDomains)
                .HasForeignKey(d => d.SchoolId)
                .OnDelete(DeleteBehavior.Cascade);

            // One subscription per school.
            builder.Entity<Subscription>()
                .HasIndex(s => s.SchoolId)
                .IsUnique();

            builder.Entity<Subscription>()
                .HasOne(s => s.School)
                .WithOne(s => s.Subscription)
                .HasForeignKey<Subscription>(s => s.SchoolId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<User>()
                .HasOne(u => u.School)
                .WithMany()
                .HasForeignKey(u => u.SchoolId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<StudentApplication>()
                .HasOne(a => a.School)
                .WithMany()
                .HasForeignKey(a => a.SchoolId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<SchoolAdminInvitation>()
                .HasKey(i => i.InvitationId);

            builder.Entity<SchoolAdminInvitation>()
                .HasIndex(i => i.TokenHash)
                .IsUnique();

            builder.Entity<SchoolAdminInvitation>()
                .HasOne(i => i.School)
                .WithMany()
                .HasForeignKey(i => i.SchoolId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Department>()
                .HasOne(d => d.School)
                .WithMany()
                .HasForeignKey(d => d.SchoolId)
                .OnDelete(DeleteBehavior.Cascade);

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
        }
    }
}
