using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGoalCalendarScopingAndLlmConfigParity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "LlmModelProfiles",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(120)",
                oldMaxLength: 120
            );

            migrationBuilder.AddColumn<bool>(
                name: "IsDefault",
                table: "LlmModelProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<string>(
                name: "NotesJson",
                table: "LlmModelProfiles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]"
            );

            migrationBuilder.AddColumn<string>(
                name: "Summary",
                table: "LlmModelProfiles",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: ""
            );

            migrationBuilder.AddColumn<string>(
                name: "DailyQuotaResetTime",
                table: "LlmModelConfigurations",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "DailyQuotaResetTimezone",
                table: "LlmModelConfigurations",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "OllamaGpuLayers",
                table: "LlmModelConfigurations",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "DailyQuotaResetTime",
                table: "LlmConnections",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "00:00"
            );

            migrationBuilder.AddColumn<string>(
                name: "DailyQuotaResetTimezone",
                table: "LlmConnections",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "UTC"
            );

            migrationBuilder.AddColumn<bool>(
                name: "EnableRateLimitSafeguards",
                table: "LlmConnections",
                type: "bit",
                nullable: false,
                defaultValue: true
            );

            migrationBuilder.AddColumn<bool>(
                name: "IncludeInDefaultConflicts",
                table: "IcsSubscriptions",
                type: "bit",
                nullable: false,
                defaultValue: true
            );

            migrationBuilder.AddColumn<int>(
                name: "CalendarConflictMode",
                table: "Goals",
                type: "int",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<string>(
                name: "ConflictCalendarIdsJson",
                table: "Goals",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "GoalOnlyCalendarIdsJson",
                table: "CalendarConnections",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "IsDefault", table: "LlmModelProfiles");

            migrationBuilder.DropColumn(name: "NotesJson", table: "LlmModelProfiles");

            migrationBuilder.DropColumn(name: "Summary", table: "LlmModelProfiles");

            migrationBuilder.DropColumn(
                name: "DailyQuotaResetTime",
                table: "LlmModelConfigurations"
            );

            migrationBuilder.DropColumn(
                name: "DailyQuotaResetTimezone",
                table: "LlmModelConfigurations"
            );

            migrationBuilder.DropColumn(name: "OllamaGpuLayers", table: "LlmModelConfigurations");

            migrationBuilder.DropColumn(name: "DailyQuotaResetTime", table: "LlmConnections");

            migrationBuilder.DropColumn(name: "DailyQuotaResetTimezone", table: "LlmConnections");

            migrationBuilder.DropColumn(name: "EnableRateLimitSafeguards", table: "LlmConnections");

            migrationBuilder.DropColumn(
                name: "IncludeInDefaultConflicts",
                table: "IcsSubscriptions"
            );

            migrationBuilder.DropColumn(name: "CalendarConflictMode", table: "Goals");

            migrationBuilder.DropColumn(name: "ConflictCalendarIdsJson", table: "Goals");

            migrationBuilder.DropColumn(
                name: "GoalOnlyCalendarIdsJson",
                table: "CalendarConnections"
            );

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "LlmModelProfiles",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(150)",
                oldMaxLength: 150
            );
        }
    }
}
