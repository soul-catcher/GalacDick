using System;
using System.Collections.Generic;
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
                    ChatId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    LogLength = table.Column<double>(type: "double precision", nullable: false),
                    MaxLogLength = table.Column<double>(type: "double precision", nullable: false),
                    LastMeasuredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    BeyondUniverseArmed = table.Column<bool>(type: "boolean", nullable: false),
                    TotalMeasurements = table.Column<int>(type: "integer", nullable: false),
                    TotalFalls = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecentPhraseIds = table.Column<List<string>>(type: "text[]", nullable: false),
                    RecentComparisonIds = table.Column<List<string>>(type: "text[]", nullable: false)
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
