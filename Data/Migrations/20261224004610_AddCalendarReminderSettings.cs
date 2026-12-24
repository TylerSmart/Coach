using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCalendarReminderSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CalendarReminderMinutes",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "CalendarReminderMode",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "CalendarReminderMinutes",
                table: "Goals",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "CalendarReminderMode",
                table: "Goals",
                type: "int",
                nullable: false,
                defaultValue: 0
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "CalendarReminderMinutes", table: "Habits");

            migrationBuilder.DropColumn(name: "CalendarReminderMode", table: "Habits");

            migrationBuilder.DropColumn(name: "CalendarReminderMinutes", table: "Goals");

            migrationBuilder.DropColumn(name: "CalendarReminderMode", table: "Goals");
        }
    }
}
