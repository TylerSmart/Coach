using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCoachCoreDomain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailyCheckIns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MorningIntention = table.Column<string>(
                        type: "nvarchar(1500)",
                        maxLength: 1500,
                        nullable: true
                    ),
                    MorningEnergyPulse = table.Column<int>(type: "int", nullable: true),
                    MorningMoodPulse = table.Column<int>(type: "int", nullable: true),
                    EveningReflection = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: true
                    ),
                    EveningEnergyPulse = table.Column<int>(type: "int", nullable: true),
                    EveningMoodPulse = table.Column<int>(type: "int", nullable: true),
                    AiMorningBriefing = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: true
                    ),
                    AiEveningBriefing = table.Column<string>(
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
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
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

            migrationBuilder.CreateTable(
                name: "LifeAreas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(
                        type: "nvarchar(80)",
                        maxLength: 80,
                        nullable: false
                    ),
                    IconName = table.Column<string>(
                        type: "nvarchar(60)",
                        maxLength: 60,
                        nullable: false
                    ),
                    ColorToken = table.Column<string>(
                        type: "nvarchar(40)",
                        maxLength: 40,
                        nullable: false
                    ),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LifeAreas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LifeAreas_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "RoutineStacks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: false
                    ),
                    Description = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    PreferredWindowStartLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: true
                    ),
                    PreferredWindowEndLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: true
                    ),
                    ScheduleAsSingleBlock = table.Column<bool>(type: "bit", nullable: false),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoutineStacks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RoutineStacks_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "UserCoachPreferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TimeZoneId = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: false
                    ),
                    ActiveDayStartLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: false
                    ),
                    ActiveDayEndLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: false
                    ),
                    QuietHoursStartLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: true
                    ),
                    QuietHoursEndLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: true
                    ),
                    EnergyPeakWindow = table.Column<int>(type: "int", nullable: false),
                    AiEnabled = table.Column<bool>(type: "bit", nullable: false),
                    PersonaPreset = table.Column<int>(type: "int", nullable: false),
                    PersonalContextNote = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: true
                    ),
                    MorningRitualTimeLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: false
                    ),
                    EveningRitualTimeLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: false
                    ),
                    EnableMorningPush = table.Column<bool>(type: "bit", nullable: false),
                    EnableEveningPush = table.Column<bool>(type: "bit", nullable: false),
                    EnableAtRiskNudgePush = table.Column<bool>(type: "bit", nullable: false),
                    EnableCalendarConflictPush = table.Column<bool>(type: "bit", nullable: false),
                    EnableWeeklyBriefPush = table.Column<bool>(type: "bit", nullable: false),
                    DefaultBufferMinutes = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserCoachPreferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserCoachPreferences_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "VacationPasses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: false
                    ),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AppliesToAllHabits = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacationPasses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VacationPasses_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "Goals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LifeAreaId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Title = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    Description = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: true
                    ),
                    WhyStatement = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    Status = table.Column<int>(type: "int", nullable: false),
                    TargetDate = table.Column<DateOnly>(type: "date", nullable: true),
                    TargetValue = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    TargetUnit = table.Column<string>(
                        type: "nvarchar(40)",
                        maxLength: 40,
                        nullable: true
                    ),
                    CurrentValue = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Goals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Goals_LifeAreas_LifeAreaId",
                        column: x => x.LifeAreaId,
                        principalTable: "LifeAreas",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_Goals_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "GoalMilestones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    Notes = table.Column<string>(
                        type: "nvarchar(1500)",
                        maxLength: 1500,
                        nullable: true
                    ),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    EstimatedMinutes = table.Column<int>(type: "int", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsCompleted = table.Column<bool>(type: "bit", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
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
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalMilestones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GoalMilestones_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "Habits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LifeAreaId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RoutineStackId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RoutineOrder = table.Column<int>(type: "int", nullable: true),
                    StackedAfterHabitId = table.Column<Guid>(
                        type: "uniqueidentifier",
                        nullable: true
                    ),
                    Title = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    Description = table.Column<string>(
                        type: "nvarchar(1500)",
                        maxLength: 1500,
                        nullable: true
                    ),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    CadenceType = table.Column<int>(type: "int", nullable: false),
                    WeekdaysMask = table.Column<int>(type: "int", nullable: true),
                    TimesPerWeekTarget = table.Column<int>(type: "int", nullable: true),
                    EveryNDaysInterval = table.Column<int>(type: "int", nullable: true),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TargetValue = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    TargetUnit = table.Column<string>(
                        type: "nvarchar(40)",
                        maxLength: 40,
                        nullable: true
                    ),
                    MinimumViableTitle = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: true
                    ),
                    MinimumViableTarget = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    MaxAllowedValue = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    AutoCleanMode = table.Column<bool>(type: "bit", nullable: false),
                    CueText = table.Column<string>(
                        type: "nvarchar(250)",
                        maxLength: 250,
                        nullable: true
                    ),
                    IfThenPlan = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    WhyStatement = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    PreferredWindowStartLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: true
                    ),
                    PreferredWindowEndLocal = table.Column<string>(
                        type: "nvarchar(5)",
                        maxLength: 5,
                        nullable: true
                    ),
                    EstimatedMinutes = table.Column<int>(type: "int", nullable: true),
                    BufferMinutes = table.Column<int>(type: "int", nullable: false),
                    AutoScheduleEnabled = table.Column<bool>(type: "bit", nullable: false),
                    RampEnabled = table.Column<bool>(type: "bit", nullable: false),
                    RampStepDelta = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    RampIntervalWeeks = table.Column<int>(type: "int", nullable: true),
                    RampMaxTarget = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    LastRampEvaluatedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    IsMutedForPush = table.Column<bool>(type: "bit", nullable: false),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Habits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Habits_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_Habits_Habits_StackedAfterHabitId",
                        column: x => x.StackedAfterHabitId,
                        principalTable: "Habits",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_Habits_LifeAreas_LifeAreaId",
                        column: x => x.LifeAreaId,
                        principalTable: "LifeAreas",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_Habits_RoutineStacks_RoutineStackId",
                        column: x => x.RoutineStackId,
                        principalTable: "RoutineStacks",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_Habits_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "HabitLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HabitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    LoggedValue = table.Column<decimal>(
                        type: "decimal(18,4)",
                        precision: 18,
                        scale: 4,
                        nullable: true
                    ),
                    DurationSeconds = table.Column<int>(type: "int", nullable: true),
                    SlipReasonTagsJson = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: true
                    ),
                    Note = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    CompletedAtUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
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
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HabitLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HabitLogs_Habits_HabitId",
                        column: x => x.HabitId,
                        principalTable: "Habits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_HabitLogs_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "VacationPassHabits",
                columns: table => new
                {
                    VacationPassId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HabitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey(
                        "PK_VacationPassHabits",
                        x => new { x.VacationPassId, x.HabitId }
                    );
                    table.ForeignKey(
                        name: "FK_VacationPassHabits_Habits_HabitId",
                        column: x => x.HabitId,
                        principalTable: "Habits",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_VacationPassHabits_VacationPasses_VacationPassId",
                        column: x => x.VacationPassId,
                        principalTable: "VacationPasses",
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

            migrationBuilder.CreateIndex(
                name: "IX_GoalMilestones_GoalId_SortOrder",
                table: "GoalMilestones",
                columns: new[] { "GoalId", "SortOrder" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_Goals_LifeAreaId",
                table: "Goals",
                column: "LifeAreaId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_Goals_UserId_Status",
                table: "Goals",
                columns: new[] { "UserId", "Status" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitLogs_HabitId_LocalDate",
                table: "HabitLogs",
                columns: new[] { "HabitId", "LocalDate" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitLogs_UserId_ClientMutationId",
                table: "HabitLogs",
                columns: new[] { "UserId", "ClientMutationId" },
                unique: true,
                filter: "[ClientMutationId] IS NOT NULL"
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitLogs_UserId_LocalDate",
                table: "HabitLogs",
                columns: new[] { "UserId", "LocalDate" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_Habits_GoalId",
                table: "Habits",
                column: "GoalId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_Habits_LifeAreaId",
                table: "Habits",
                column: "LifeAreaId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_Habits_RoutineStackId",
                table: "Habits",
                column: "RoutineStackId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_Habits_StackedAfterHabitId",
                table: "Habits",
                column: "StackedAfterHabitId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_Habits_UserId_IsArchived",
                table: "Habits",
                columns: new[] { "UserId", "IsArchived" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_LifeAreas_UserId_SortOrder",
                table: "LifeAreas",
                columns: new[] { "UserId", "SortOrder" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_RoutineStacks_UserId_SortOrder",
                table: "RoutineStacks",
                columns: new[] { "UserId", "SortOrder" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_UserCoachPreferences_UserId",
                table: "UserCoachPreferences",
                column: "UserId",
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_VacationPasses_UserId_StartDate_EndDate",
                table: "VacationPasses",
                columns: new[] { "UserId", "StartDate", "EndDate" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_VacationPassHabits_HabitId",
                table: "VacationPassHabits",
                column: "HabitId"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DailyCheckIns");

            migrationBuilder.DropTable(name: "GoalMilestones");

            migrationBuilder.DropTable(name: "HabitLogs");

            migrationBuilder.DropTable(name: "UserCoachPreferences");

            migrationBuilder.DropTable(name: "VacationPassHabits");

            migrationBuilder.DropTable(name: "Habits");

            migrationBuilder.DropTable(name: "VacationPasses");

            migrationBuilder.DropTable(name: "Goals");

            migrationBuilder.DropTable(name: "RoutineStacks");

            migrationBuilder.DropTable(name: "LifeAreas");
        }
    }
}
