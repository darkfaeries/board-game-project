using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameServer.Databases.AchievementsDatabase.UserStatsMigrations
{
    /// <inheritdoc />
    public partial class InitialUserStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Stats",
                columns: table => new
                {
                    Username = table.Column<string>(type: "text", nullable: false),
                    TotalGames = table.Column<int>(type: "integer", nullable: false),
                    Wins = table.Column<int>(type: "integer", nullable: false),
                    Losses = table.Column<int>(type: "integer", nullable: false),
                    TotalSettlementsBuilt = table.Column<int>(type: "integer", nullable: false),
                    TotalPathesTraveled = table.Column<int>(type: "integer", nullable: false),
                    TotalExplorersBuilt = table.Column<int>(type: "integer", nullable: false),
                    TotalHexesExplored = table.Column<int>(type: "integer", nullable: false),
                    TotalTradesCompleted = table.Column<int>(type: "integer", nullable: false),
                    CurrentWinStreak = table.Column<int>(type: "integer", nullable: false),
                    FriendsAdded = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Stats", x => x.Username);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Stats");
        }
    }
}
