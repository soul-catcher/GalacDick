using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Galacdick.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "members",
                columns: table => new
                {
                    ChatId = table.Column<long>(type: "INTEGER", nullable: false),
                    UserId = table.Column<long>(type: "INTEGER", nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    LogLength = table.Column<double>(type: "REAL", nullable: false),
                    MaxLogLength = table.Column<double>(type: "REAL", nullable: false),
                    LastMeasuredOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    BeyondUniverseArmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    TotalMeasurements = table.Column<int>(type: "INTEGER", nullable: false),
                    TotalFalls = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    RecentPhraseIds = table.Column<string>(type: "TEXT", nullable: false),
                    RecentComparisonIds = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_members", x => new { x.ChatId, x.UserId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_members_ChatId_LogLength",
                table: "members",
                columns: new[] { "ChatId", "LogLength" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "members");
        }
    }
}
