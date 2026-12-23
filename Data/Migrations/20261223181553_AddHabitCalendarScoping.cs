using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHabitCalendarScoping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CalendarConflictMode",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "ConflictCalendarIdsJson",
                table: "Habits",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "CalendarConflictMode", table: "Habits");

            migrationBuilder.DropColumn(name: "ConflictCalendarIdsJson", table: "Habits");
        }
    }
}
