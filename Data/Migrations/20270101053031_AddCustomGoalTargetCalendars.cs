using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomGoalTargetCalendars : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExternalGoogleCalendarId",
                table: "ScheduledBlocks",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarId",
                table: "GoalShares",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarName",
                table: "GoalShares",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarId",
                table: "Goals",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "TargetCalendarName",
                table: "Goals",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ExternalGoogleCalendarId", table: "ScheduledBlocks");

            migrationBuilder.DropColumn(name: "TargetCalendarId", table: "GoalShares");

            migrationBuilder.DropColumn(name: "TargetCalendarName", table: "GoalShares");

            migrationBuilder.DropColumn(name: "TargetCalendarId", table: "Goals");

            migrationBuilder.DropColumn(name: "TargetCalendarName", table: "Goals");
        }
    }
}
