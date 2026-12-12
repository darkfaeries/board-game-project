using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameServer.Databases.AchievementsDatabase.UserStatsMigrations
{
    /// <inheritdoc />
    public partial class AddResourceCollectionStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TotalBoneCollected",
                table: "Stats",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TotalFlintCollected",
                table: "Stats",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TotalHidesCollected",
                table: "Stats",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TotalMeatCollected",
                table: "Stats",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TotalBoneCollected",
                table: "Stats");

            migrationBuilder.DropColumn(
                name: "TotalFlintCollected",
                table: "Stats");

            migrationBuilder.DropColumn(
                name: "TotalHidesCollected",
                table: "Stats");

            migrationBuilder.DropColumn(
                name: "TotalMeatCollected",
                table: "Stats");
        }
    }
}
