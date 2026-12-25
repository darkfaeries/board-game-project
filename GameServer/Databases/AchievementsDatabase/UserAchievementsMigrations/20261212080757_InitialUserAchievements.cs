using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameServer.Databases.AchievementsDatabase.UserAchievementsMigrations
{
    /// <inheritdoc />
    public partial class InitialUserAchievements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UserAchievements",
                columns: table => new
                {
                    Username = table.Column<string>(type: "text", nullable: false),
                    AchievementCode = table.Column<string>(type: "text", nullable: false),
                    CurrentCount = table.Column<int>(type: "integer", nullable: false),
                    IsUnlocked = table.Column<bool>(type: "boolean", nullable: false),
                    UnlockedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAchievements", x => new { x.Username, x.AchievementCode });
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserAchievements_AchievementCode",
                table: "UserAchievements",
                column: "AchievementCode");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserAchievements");
        }
    }
}
