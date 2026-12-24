using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASPDOTNET.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseLevelFee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FeeCurrency",
                table: "CourseItems",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsFree",
                table: "CourseItems",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "CourseItems",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Level",
                table: "CourseItems",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "CourseItems",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FeeCurrency",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "IsFree",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "Level",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "CourseItems");
        }
    }
}
