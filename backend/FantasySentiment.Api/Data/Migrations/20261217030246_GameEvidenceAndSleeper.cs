using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FantasySentiment.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class GameEvidenceAndSleeper : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SleeperId",
                table: "Players",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResolutionIssue",
                table: "DiscussionComments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PostgameMinutes",
                table: "AnalysisSnapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Players_SleeperId",
                table: "Players",
                column: "SleeperId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Players_SleeperId",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "SleeperId",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "ResolutionIssue",
                table: "DiscussionComments");

            migrationBuilder.DropColumn(
                name: "PostgameMinutes",
                table: "AnalysisSnapshots");
        }
    }
}
