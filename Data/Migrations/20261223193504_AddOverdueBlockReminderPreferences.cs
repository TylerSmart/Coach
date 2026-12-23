using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOverdueBlockReminderPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EnableOverdueBlockReminders",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: true
            );

            migrationBuilder.AddColumn<int>(
                name: "OverdueBlockGraceMinutes",
                table: "UserCoachPreferences",
                type: "int",
                nullable: false,
                defaultValue: 30
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EnableOverdueBlockReminders",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "OverdueBlockGraceMinutes",
                table: "UserCoachPreferences"
            );
        }
    }
}
