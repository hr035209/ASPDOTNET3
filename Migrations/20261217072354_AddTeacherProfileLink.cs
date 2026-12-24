using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASPDOTNET.Migrations
{
    /// <inheritdoc />
    public partial class AddTeacherProfileLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TeacherProfiles_Name",
                table: "TeacherProfiles");

            migrationBuilder.AddColumn<string>(
                name: "Bio",
                table: "TeacherProfiles",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TeacherCode",
                table: "TeacherProfiles",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UserId",
                table: "TeacherProfiles",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TeacherId",
                table: "CourseItems",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeacherProfiles_Name",
                table: "TeacherProfiles",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherProfiles_TeacherCode",
                table: "TeacherProfiles",
                column: "TeacherCode");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherProfiles_UserId",
                table: "TeacherProfiles",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CourseItems_TeacherId",
                table: "CourseItems",
                column: "TeacherId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TeacherProfiles_Name",
                table: "TeacherProfiles");

            migrationBuilder.DropIndex(
                name: "IX_TeacherProfiles_TeacherCode",
                table: "TeacherProfiles");

            migrationBuilder.DropIndex(
                name: "IX_TeacherProfiles_UserId",
                table: "TeacherProfiles");

            migrationBuilder.DropIndex(
                name: "IX_CourseItems_TeacherId",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "Bio",
                table: "TeacherProfiles");

            migrationBuilder.DropColumn(
                name: "TeacherCode",
                table: "TeacherProfiles");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "TeacherProfiles");

            migrationBuilder.DropColumn(
                name: "TeacherId",
                table: "CourseItems");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherProfiles_Name",
                table: "TeacherProfiles",
                column: "Name",
                unique: true);
        }
    }
}
