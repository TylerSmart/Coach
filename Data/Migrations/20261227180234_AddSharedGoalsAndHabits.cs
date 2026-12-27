using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSharedGoalsAndHabits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_HabitLogs_HabitId_LocalDate", table: "HabitLogs");

            migrationBuilder.AddColumn<int>(
                name: "SharingMode",
                table: "Habits",
                type: "int",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<Guid>(
                name: "LoggedByUserId",
                table: "HabitLogs",
                type: "uniqueidentifier",
                nullable: true
            );

            migrationBuilder.CreateTable(
                name: "GoalShares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvitedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RespondedAtUtc = table.Column<DateTimeOffset>(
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
                    table.PrimaryKey("PK_GoalShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GoalShares_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_GoalShares_Users_InvitedByUserId",
                        column: x => x.InvitedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_GoalShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "HabitShares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HabitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvitedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    RespondedAtUtc = table.Column<DateTimeOffset>(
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
                    table.PrimaryKey("PK_HabitShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HabitShares_Habits_HabitId",
                        column: x => x.HabitId,
                        principalTable: "Habits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "FK_HabitShares_Users_InvitedByUserId",
                        column: x => x.InvitedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id"
                    );
                    table.ForeignKey(
                        name: "FK_HabitShares_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id"
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitLogs_HabitId_UserId_LocalDate",
                table: "HabitLogs",
                columns: new[] { "HabitId", "UserId", "LocalDate" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitLogs_LoggedByUserId",
                table: "HabitLogs",
                column: "LoggedByUserId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_GoalShares_GoalId_UserId",
                table: "GoalShares",
                columns: new[] { "GoalId", "UserId" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_GoalShares_InvitedByUserId",
                table: "GoalShares",
                column: "InvitedByUserId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_GoalShares_UserId_Status",
                table: "GoalShares",
                columns: new[] { "UserId", "Status" }
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitShares_HabitId_UserId",
                table: "HabitShares",
                columns: new[] { "HabitId", "UserId" },
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitShares_InvitedByUserId",
                table: "HabitShares",
                column: "InvitedByUserId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_HabitShares_UserId_Status",
                table: "HabitShares",
                columns: new[] { "UserId", "Status" }
            );

            migrationBuilder.AddForeignKey(
                name: "FK_HabitLogs_Users_LoggedByUserId",
                table: "HabitLogs",
                column: "LoggedByUserId",
                principalTable: "Users",
                principalColumn: "Id"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HabitLogs_Users_LoggedByUserId",
                table: "HabitLogs"
            );

            migrationBuilder.DropTable(name: "GoalShares");

            migrationBuilder.DropTable(name: "HabitShares");

            migrationBuilder.DropIndex(
                name: "IX_HabitLogs_HabitId_UserId_LocalDate",
                table: "HabitLogs"
            );

            migrationBuilder.DropIndex(name: "IX_HabitLogs_LoggedByUserId", table: "HabitLogs");

            migrationBuilder.DropColumn(name: "SharingMode", table: "Habits");

            migrationBuilder.DropColumn(name: "LoggedByUserId", table: "HabitLogs");

            migrationBuilder.CreateIndex(
                name: "IX_HabitLogs_HabitId_LocalDate",
                table: "HabitLogs",
                columns: new[] { "HabitId", "LocalDate" },
                unique: true
            );
        }
    }
}
