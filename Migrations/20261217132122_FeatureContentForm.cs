using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASPDOTNET.Migrations
{
    /// <inheritdoc />
    public partial class FeatureContentForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OpenTime",
                table: "FeatureItems");

            migrationBuilder.DropColumn(
                name: "Place",
                table: "FeatureItems");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "FeatureItems");

            migrationBuilder.AlterColumn<string>(
                name: "ImageUrl",
                table: "FeatureItems",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoUrl",
                table: "FeatureItems",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VideoUrl",
                table: "FeatureItems");

            migrationBuilder.AlterColumn<string>(
                name: "ImageUrl",
                table: "FeatureItems",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OpenTime",
                table: "FeatureItems",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Place",
                table: "FeatureItems",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "FeatureItems",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");
        }
    }
}
