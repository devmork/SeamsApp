using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SeamsApp.Migrations
{
    /// <inheritdoc />
    public partial class AddApplicationSchool : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SchoolId",
                table: "StudentApplications",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentApplications_SchoolId",
                table: "StudentApplications",
                column: "SchoolId");

            migrationBuilder.AddForeignKey(
                name: "FK_StudentApplications_Schools_SchoolId",
                table: "StudentApplications",
                column: "SchoolId",
                principalTable: "Schools",
                principalColumn: "SchoolId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StudentApplications_Schools_SchoolId",
                table: "StudentApplications");

            migrationBuilder.DropIndex(
                name: "IX_StudentApplications_SchoolId",
                table: "StudentApplications");

            migrationBuilder.DropColumn(
                name: "SchoolId",
                table: "StudentApplications");
        }
    }
}
