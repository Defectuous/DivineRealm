using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DivineRealm.Server.Storage.Migrations
{
    /// <inheritdoc />
    public partial class NpcGods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastRaidedUtc",
                table: "Realms",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "NpcRealms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: false),
                    StateJson = table.Column<string>(type: "text", nullable: false),
                    Stage = table.Column<int>(type: "integer", nullable: false),
                    AttackPower = table.Column<double>(type: "double precision", nullable: false),
                    DefencePower = table.Column<double>(type: "double precision", nullable: false),
                    Soldiers = table.Column<int>(type: "integer", nullable: false),
                    Aggression = table.Column<double>(type: "double precision", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FallenUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FallenToAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NpcRealms", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NpcRealms_FallenUtc",
                table: "NpcRealms",
                column: "FallenUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NpcRealms");

            migrationBuilder.DropColumn(
                name: "LastRaidedUtc",
                table: "Realms");
        }
    }
}
