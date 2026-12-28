using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCoachImprovementsFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoWeeklyBriefEnabled",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: true
            );

            migrationBuilder.AddColumn<bool>(
                name: "HasCompletedOnboarding",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<DateOnly>(
                name: "LastAutoWeeklyBriefLocalDate",
                table: "UserCoachPreferences",
                type: "date",
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AutoWeeklyBriefEnabled",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "HasCompletedOnboarding",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "LastAutoWeeklyBriefLocalDate",
                table: "UserCoachPreferences"
            );
        }
    }
}
