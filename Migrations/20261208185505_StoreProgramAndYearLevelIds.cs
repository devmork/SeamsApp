using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SeamsApp.Migrations
{
    /// <inheritdoc />
    public partial class StoreProgramAndYearLevelIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Course",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "YearLevel",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "Course",
                table: "StudentApplications");

            migrationBuilder.DropColumn(
                name: "YearLevel",
                table: "StudentApplications");

            migrationBuilder.DropColumn(
                name: "TargetYearLevels",
                table: "Events");

            migrationBuilder.AddColumn<int>(
                name: "ProgramId",
                table: "Students",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "YearLevelId",
                table: "Students",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProgramId",
                table: "StudentApplications",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "YearLevelId",
                table: "StudentApplications",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "EventYearLevels",
                columns: table => new
                {
                    EventId = table.Column<int>(type: "int", nullable: false),
                    YearLevelId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventYearLevels", x => new { x.EventId, x.YearLevelId });
                    table.ForeignKey(
                        name: "FK_EventYearLevels_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "EventId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EventYearLevels_YearLevels_YearLevelId",
                        column: x => x.YearLevelId,
                        principalTable: "YearLevels",
                        principalColumn: "YearLevelId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Students_ProgramId",
                table: "Students",
                column: "ProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_Students_YearLevelId",
                table: "Students",
                column: "YearLevelId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_ProgramId",
                table: "StudentApplications",
                column: "ProgramId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_YearLevelId",
                table: "StudentApplications",
                column: "YearLevelId");

            migrationBuilder.CreateIndex(
                name: "IX_EventYearLevels_YearLevelId",
                table: "EventYearLevels",
                column: "YearLevelId");

            migrationBuilder.AddForeignKey(
                name: "FK_StudentApplications_AcademicPrograms_ProgramId",
                table: "StudentApplications",
                column: "ProgramId",
                principalTable: "AcademicPrograms",
                principalColumn: "AcademicProgramId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StudentApplications_YearLevels_YearLevelId",
                table: "StudentApplications",
                column: "YearLevelId",
                principalTable: "YearLevels",
                principalColumn: "YearLevelId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Students_AcademicPrograms_ProgramId",
                table: "Students",
                column: "ProgramId",
                principalTable: "AcademicPrograms",
                principalColumn: "AcademicProgramId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Students_YearLevels_YearLevelId",
                table: "Students",
                column: "YearLevelId",
                principalTable: "YearLevels",
                principalColumn: "YearLevelId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StudentApplications_AcademicPrograms_ProgramId",
                table: "StudentApplications");

            migrationBuilder.DropForeignKey(
                name: "FK_StudentApplications_YearLevels_YearLevelId",
                table: "StudentApplications");

            migrationBuilder.DropForeignKey(
                name: "FK_Students_AcademicPrograms_ProgramId",
                table: "Students");

            migrationBuilder.DropForeignKey(
                name: "FK_Students_YearLevels_YearLevelId",
                table: "Students");

            migrationBuilder.DropTable(
                name: "EventYearLevels");

            migrationBuilder.DropIndex(
                name: "IX_Students_ProgramId",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_Students_YearLevelId",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_StudentApplications_ProgramId",
                table: "StudentApplications");

            migrationBuilder.DropIndex(
                name: "IX_StudentApplications_YearLevelId",
                table: "StudentApplications");

            migrationBuilder.DropColumn(
                name: "ProgramId",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "YearLevelId",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "ProgramId",
                table: "StudentApplications");

            migrationBuilder.DropColumn(
                name: "YearLevelId",
                table: "StudentApplications");

            migrationBuilder.AddColumn<string>(
                name: "Course",
                table: "Students",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "YearLevel",
                table: "Students",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Course",
                table: "StudentApplications",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "YearLevel",
                table: "StudentApplications",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TargetYearLevels",
                table: "Events",
                type: "nvarchar(max)",
                nullable: true);
        }
    }
}
