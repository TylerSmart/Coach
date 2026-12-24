using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddScheduledBlockIgnoredConflicts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IgnoredConflictEventKeysJson",
                table: "ScheduledBlocks",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IgnoredConflictEventKeysJson",
                table: "ScheduledBlocks"
            );
        }
    }
}
