using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ASPDOTNET.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseDatesSeats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "EndDate",
                table: "CourseItems",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EnrolledSeats",
                table: "CourseItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "CourseItems",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TotalSeats",
                table: "CourseItems",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "EnrolledSeats",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "CourseItems");

            migrationBuilder.DropColumn(
                name: "TotalSeats",
                table: "CourseItems");
        }
    }
}
