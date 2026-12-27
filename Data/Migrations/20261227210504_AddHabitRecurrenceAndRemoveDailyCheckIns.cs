using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHabitRecurrenceAndRemoveDailyCheckIns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DailyCheckIns");

            migrationBuilder.DropColumn(name: "EnableEveningPush", table: "UserCoachPreferences");

            migrationBuilder.DropColumn(name: "EnableMorningPush", table: "UserCoachPreferences");

            migrationBuilder.DropColumn(
                name: "EveningRitualTimeLocal",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "MorningRitualTimeLocal",
                table: "UserCoachPreferences"
            );

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceDayOfMonth",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceInterval",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceMonthOfYear",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceMonthlyDayType",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceMonthlyOrdinal",
                table: "Habits",
                type: "int",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "RecurrenceMonthlyPattern",
                table: "Habits",
                type: "int",
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "RecurrenceDayOfMonth", table: "Habits");

            migrationBuilder.DropColumn(name: "RecurrenceInterval", table: "Habits");

            migrationBuilder.DropColumn(name: "RecurrenceMonthOfYear", table: "Habits");

            migrationBuilder.DropColumn(name: "RecurrenceMonthlyDayType", table: "Habits");

            migrationBuilder.DropColumn(name: "RecurrenceMonthlyOrdinal", table: "Habits");

            migrationBuilder.DropColumn(name: "RecurrenceMonthlyPattern", table: "Habits");

            migrationBuilder.AddColumn<bool>(
                name: "EnableEveningPush",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<bool>(
                name: "EnableMorningPush",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<string>(
                name: "EveningRitualTimeLocal",
                table: "UserCoachPreferences",
                type: "nvarchar(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: ""
            );

            migrationBuilder.AddColumn<string>(
                name: "MorningRitualTimeLocal",
                table: "UserCoachPreferences",
                type: "nvarchar(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: ""
            );

            migrationBuilder.CreateTable(
                name: "DailyCheckIns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AiEveningBriefing = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: true
                    ),
                    AiMorningBriefing = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: true
                    ),
                    ClientMutationId = table.Column<string>(
                        type: "nvarchar(128)",
                        maxLength: 128,
                        nullable: true
                    ),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    EveningEnergyPulse = table.Column<int>(type: "int", nullable: true),
                    EveningMoodPulse = table.Column<int>(type: "int", nullable: true),
                    EveningReflection = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: true
                    ),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    MorningEnergyPulse = table.Column<int>(type: "int", nullable: true),
                    MorningIntention = table.Column<string>(
                        type: "nvarchar(1500)",
                        maxLength: 1500,
                        nullable: true
                    ),
                    MorningMoodPulse = table.Column<int>(type: "int", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyCheckIns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DailyCheckIns_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_DailyCheckIns_UserId_LocalDate",
                table: "DailyCheckIns",
                columns: new[] { "UserId", "LocalDate" },
                unique: true
            );
        }
    }
}
