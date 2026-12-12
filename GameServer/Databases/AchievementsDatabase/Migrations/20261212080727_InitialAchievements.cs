using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace GameServer.Databases.AchievementsDatabase.Migrations
{
    /// <inheritdoc />
    public partial class InitialAchievements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Achievements",
                columns: table => new
                {
                    Code = table.Column<string>(type: "text", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    TargetCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Achievements", x => x.Code);
                });

            migrationBuilder.InsertData(
                table: "Achievements",
                columns: new[] { "Code", "Description", "TargetCount", "Title" },
                values: new object[,]
                {
                    { "camps_10", "Build ten camps.", 10, "Builder" },
                    { "explorers_10", "Create ten explorers.", 10, "Explorer" },
                    { "paths_100", "Travel one hundred paths.", 100, "Long-distance traveller" },
                    { "resource_hoarder", "Hold at least ten of every resource at once.", 10, "Well supplied" },
                    { "wins_1", "Win one game.", 1, "First victory" },
                    { "wins_10", "Win ten games.", 10, "Veteran" },
                    { "wins_50", "Win fifty games.", 50, "Legend" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Achievements");
        }
    }
}
