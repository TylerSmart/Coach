using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCalendarAndScheduling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CalendarConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<int>(type: "int", nullable: false),
                    AccountEmail = table.Column<string>(
                        type: "nvarchar(320)",
                        maxLength: 320,
                        nullable: true
                    ),
                    EncryptedAccessToken = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: true
                    ),
                    EncryptedRefreshToken = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: true
                    ),
                    TokenExpiresAtUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    CoachCalendarId = table.Column<string>(
                        type: "nvarchar(512)",
                        maxLength: 512,
                        nullable: true
                    ),
                    CoachCalendarName = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: false
                    ),
                    SelectedReadCalendarIdsJson = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: false
                    ),
                    AvailableCalendarsJson = table.Column<string>(
                        type: "nvarchar(max)",
                        nullable: false
                    ),
                    LastSyncedAtUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    LastError = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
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
                    table.PrimaryKey("PK_CalendarConnections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CalendarConnections_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table
                        .Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FriendlyName = table.Column<string>(
                        type: "nvarchar(512)",
                        maxLength: 512,
                        nullable: true
                    ),
                    Xml = table.Column<string>(type: "nvarchar(max)", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                }
            );

            migrationBuilder.CreateTable(
                name: "IcsSubscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: false
                    ),
                    EncryptedUrl = table.Column<string>(
                        type: "nvarchar(4000)",
                        maxLength: 4000,
                        nullable: false
                    ),
                    UrlHostPreview = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ColorToken = table.Column<string>(
                        type: "nvarchar(40)",
                        maxLength: 40,
                        nullable: false
                    ),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LastSyncedAtUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                    LastError = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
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
                    table.PrimaryKey("PK_IcsSubscriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IcsSubscriptions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "ScheduledBlocks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HabitId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RoutineStackId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GoalMilestoneId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Title = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    Notes = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    StartUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    EndUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    BufferMinutes = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    HasConflict = table.Column<bool>(type: "bit", nullable: false),
                    ConflictReason = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: true
                    ),
                    ExternalGoogleEventId = table.Column<string>(
                        type: "nvarchar(512)",
                        maxLength: 512,
                        nullable: true
                    ),
                    IsMinimumViable = table.Column<bool>(type: "bit", nullable: false),
                    AiRationale = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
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
                    table.PrimaryKey("PK_ScheduledBlocks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScheduledBlocks_GoalMilestones_GoalMilestoneId",
                        column: x => x.GoalMilestoneId,
                        principalTable: "GoalMilestones",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_ScheduledBlocks_Habits_HabitId",
                        column: x => x.HabitId,
                        principalTable: "Habits",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_ScheduledBlocks_RoutineStacks_RoutineStackId",
                        column: x => x.RoutineStackId,
                        principalTable: "RoutineStacks",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_ScheduledBlocks_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "ExternalCalendarEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CalendarConnectionId = table.Column<Guid>(
                        type: "uniqueidentifier",
                        nullable: true
                    ),
                    IcsSubscriptionId = table.Column<Guid>(
                        type: "uniqueidentifier",
                        nullable: true
                    ),
                    SourceType = table.Column<string>(
                        type: "nvarchar(32)",
                        maxLength: 32,
                        nullable: false
                    ),
                    SourceLabel = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: false
                    ),
                    ExternalCalendarId = table.Column<string>(
                        type: "nvarchar(512)",
                        maxLength: 512,
                        nullable: false
                    ),
                    ExternalEventId = table.Column<string>(
                        type: "nvarchar(512)",
                        maxLength: 512,
                        nullable: false
                    ),
                    Title = table.Column<string>(
                        type: "nvarchar(500)",
                        maxLength: 500,
                        nullable: false
                    ),
                    StartUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    EndUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsAllDay = table.Column<bool>(type: "bit", nullable: false),
                    BusyState = table.Column<int>(type: "int", nullable: false),
                    IsCoachOwned = table.Column<bool>(type: "bit", nullable: false),
                    LastSyncedAtUtc = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalCalendarEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExternalCalendarEvents_CalendarConnections_CalendarConnectionId",
                        column: x => x.CalendarConnectionId,
                        principalTable: "CalendarConnections",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_ExternalCalendarEvents_IcsSubscriptions_IcsSubscriptionId",
                        column: x => x.IcsSubscriptionId,
                        principalTable: "IcsSubscriptions",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_ExternalCalendarEvents_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_CalendarConnections_UserId_Provider",
                table: "CalendarConnections",
                columns: new[] { "UserId", "Provider" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExternalCalendarEvents_CalendarConnectionId_ExternalCalendarId",
                table: "ExternalCalendarEvents",
                columns: new[] { "CalendarConnectionId", "ExternalCalendarId" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExternalCalendarEvents_IcsSubscriptionId",
                table: "ExternalCalendarEvents",
                column: "IcsSubscriptionId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_ExternalCalendarEvents_UserId_StartUtc_EndUtc",
                table: "ExternalCalendarEvents",
                columns: new[] { "UserId", "StartUtc", "EndUtc" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_IcsSubscriptions_UserId_Name",
                table: "IcsSubscriptions",
                columns: new[] { "UserId", "Name" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledBlocks_GoalMilestoneId",
                table: "ScheduledBlocks",
                column: "GoalMilestoneId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledBlocks_HabitId",
                table: "ScheduledBlocks",
                column: "HabitId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledBlocks_RoutineStackId",
                table: "ScheduledBlocks",
                column: "RoutineStackId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledBlocks_UserId_LocalDate_StartUtc",
                table: "ScheduledBlocks",
                columns: new[] { "UserId", "LocalDate", "StartUtc" }
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DataProtectionKeys");

            migrationBuilder.DropTable(name: "ExternalCalendarEvents");

            migrationBuilder.DropTable(name: "ScheduledBlocks");

            migrationBuilder.DropTable(name: "CalendarConnections");

            migrationBuilder.DropTable(name: "IcsSubscriptions");
        }
    }
}
