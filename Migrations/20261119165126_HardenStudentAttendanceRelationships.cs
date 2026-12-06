using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SeamsApp.Migrations
{
    /// <inheritdoc />
    public partial class HardenStudentAttendanceRelationships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Fail fast (and transactionally) if existing data cannot satisfy the
            // tightened constraints, instead of a cryptic ALTER/index error.
            migrationBuilder.Sql(@"
                IF EXISTS (SELECT 1 FROM [Students] WHERE [SchoolStudentId] IS NULL OR LTRIM(RTRIM([SchoolStudentId])) = '')
                BEGIN
                    ;THROW 50000, 'Students with a NULL/empty SchoolStudentId exist. Backfill them before applying this migration.', 1;
                END;

                IF EXISTS (SELECT 1 FROM [Students] GROUP BY [SchoolStudentId] HAVING COUNT(*) > 1)
                BEGIN
                    ;THROW 50001, 'Duplicate Students.SchoolStudentId values exist. Resolve them before applying this migration.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM [AttendanceRecords] r
                    LEFT JOIN [Students] s ON s.[SchoolStudentId] = r.[SchoolStudentID]
                    WHERE s.[StudentId] IS NULL
                )
                BEGIN
                    ;THROW 50002, 'AttendanceRecords reference a SchoolStudentID that has no matching Student. Fix the orphaned records before applying this migration.', 1;
                END;

                IF EXISTS (
                    SELECT 1
                    FROM [AttendanceRecords]
                    GROUP BY [AttendanceID], [SchoolStudentID]
                    HAVING COUNT(*) > 1
                )
                BEGIN
                    ;THROW 50003, 'Duplicate attendance records for the same session and student exist. Dedupe them before applying this migration.', 1;
                END;
            ");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceRecords_AttendanceID",
                table: "AttendanceRecords");

            migrationBuilder.AlterColumn<string>(
                name: "SchoolStudentId",
                table: "Students",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SchoolStudentId",
                table: "StudentApplications",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "SchoolStudentID",
                table: "AttendanceRecords",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Students_SchoolStudentId",
                table: "Students",
                column: "SchoolStudentId");

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRecords_AttendanceID_SchoolStudentID",
                table: "AttendanceRecords",
                columns: new[] { "AttendanceID", "SchoolStudentID" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRecords_SchoolStudentID",
                table: "AttendanceRecords",
                column: "SchoolStudentID");

            migrationBuilder.AddForeignKey(
                name: "FK_AttendanceRecords_Students_SchoolStudentID",
                table: "AttendanceRecords",
                column: "SchoolStudentID",
                principalTable: "Students",
                principalColumn: "SchoolStudentId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AttendanceRecords_Students_SchoolStudentID",
                table: "AttendanceRecords");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Students_SchoolStudentId",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceRecords_AttendanceID_SchoolStudentID",
                table: "AttendanceRecords");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceRecords_SchoolStudentID",
                table: "AttendanceRecords");

            migrationBuilder.AlterColumn<string>(
                name: "SchoolStudentId",
                table: "Students",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50);

            migrationBuilder.AlterColumn<string>(
                name: "SchoolStudentId",
                table: "StudentApplications",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50);

            migrationBuilder.AlterColumn<string>(
                name: "SchoolStudentID",
                table: "AttendanceRecords",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50);

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRecords_AttendanceID",
                table: "AttendanceRecords",
                column: "AttendanceID");
        }
    }
}

