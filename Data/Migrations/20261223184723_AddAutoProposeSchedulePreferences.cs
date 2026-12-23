using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAutoProposeSchedulePreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AutoProposeHorizonDays",
                table: "UserCoachPreferences",
                type: "int",
                nullable: false,
                defaultValue: 7
            );

            migrationBuilder.AddColumn<bool>(
                name: "AutoProposeScheduleEnabled",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: true
            );

            migrationBuilder.AddColumn<string>(
                name: "AutoProposeTimeLocal",
                table: "UserCoachPreferences",
                type: "nvarchar(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "07:00"
            );

            migrationBuilder.AddColumn<bool>(
                name: "EnableAutoProposePush",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: true
            );

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastAutoProposedAtUtc",
                table: "UserCoachPreferences",
                type: "datetimeoffset",
                nullable: true
            );

            migrationBuilder.AddColumn<DateOnly>(
                name: "LastAutoProposedLocalDate",
                table: "UserCoachPreferences",
                type: "date",
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AutoProposeHorizonDays",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "AutoProposeScheduleEnabled",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "AutoProposeTimeLocal",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "EnableAutoProposePush",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "LastAutoProposedAtUtc",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "LastAutoProposedLocalDate",
                table: "UserCoachPreferences"
            );
        }
    }
}
