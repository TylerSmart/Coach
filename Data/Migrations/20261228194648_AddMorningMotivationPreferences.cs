using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMorningMotivationPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EnableMorningMotivationPush",
                table: "UserCoachPreferences",
                type: "bit",
                nullable: false,
                defaultValue: true
            );

            migrationBuilder.AddColumn<DateOnly>(
                name: "LastMorningMotivationLocalDate",
                table: "UserCoachPreferences",
                type: "date",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "MorningMotivationTimeLocal",
                table: "UserCoachPreferences",
                type: "nvarchar(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "07:00"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EnableMorningMotivationPush",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "LastMorningMotivationLocalDate",
                table: "UserCoachPreferences"
            );

            migrationBuilder.DropColumn(
                name: "MorningMotivationTimeLocal",
                table: "UserCoachPreferences"
            );
        }
    }
}
