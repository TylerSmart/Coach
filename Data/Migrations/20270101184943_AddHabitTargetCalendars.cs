using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHabitTargetCalendars : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarId",
                table: "HabitShares",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarName",
                table: "HabitShares",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarId",
                table: "Habits",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarName",
                table: "Habits",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "TargetCalendarId", table: "HabitShares");

            migrationBuilder.DropColumn(name: "TargetCalendarName", table: "HabitShares");

            migrationBuilder.DropColumn(name: "TargetCalendarId", table: "Habits");

            migrationBuilder.DropColumn(name: "TargetCalendarName", table: "Habits");
        }
    }
}
