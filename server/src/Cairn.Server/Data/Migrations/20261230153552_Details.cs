using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cairn.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class Details : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "own_player",
                table: "tapes",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "player_key",
                table: "server_state",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "details_by",
                table: "runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[][]>(
                name: "players",
                table: "run_files",
                type: "bytea[]",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "run_details",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seat_from = table.Column<short>(type: "smallint", nullable: false),
                    own_player = table.Column<byte[]>(type: "bytea", nullable: true),
                    not_mine = table.Column<bool>(type: "boolean", nullable: false),
                    character = table.Column<string>(type: "text", nullable: true),
                    ended_by = table.Column<string>(type: "text", nullable: true),
                    cards = table.Column<int>(type: "integer", nullable: true),
                    relics = table.Column<int>(type: "integer", nullable: true),
                    badges = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_run_details", x => x.run_id);
                    table.UniqueConstraint("ak_run_details_user_id_run_id", x => new { x.user_id, x.run_id });
                    table.ForeignKey(
                        name: "fk_run_details_runs_user_id_run_id",
                        columns: x => new { x.user_id, x.run_id },
                        principalTable: "runs",
                        principalColumns: new[] { "user_id", "run_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "run_items",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<short>(type: "smallint", nullable: false),
                    how = table.Column<short>(type: "smallint", nullable: false),
                    what = table.Column<string>(type: "text", nullable: false),
                    floor = table.Column<int>(type: "integer", nullable: true),
                    upgrade = table.Column<int>(type: "integer", nullable: false),
                    extra = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_run_items", x => new { x.user_id, x.run_id, x.number });
                    table.ForeignKey(
                        name: "fk_run_items_run_details_user_id_run_id",
                        columns: x => new { x.user_id, x.run_id },
                        principalTable: "run_details",
                        principalColumns: new[] { "user_id", "run_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "run_rooms",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    floor = table.Column<int>(type: "integer", nullable: false),
                    act = table.Column<int>(type: "integer", nullable: false),
                    point = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    what = table.Column<string>(type: "text", nullable: false),
                    turns = table.Column<int>(type: "integer", nullable: false),
                    damage_taken = table.Column<int>(type: "integer", nullable: true),
                    hp = table.Column<int>(type: "integer", nullable: true),
                    max_hp = table.Column<int>(type: "integer", nullable: true),
                    gold = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_run_rooms", x => new { x.user_id, x.run_id, x.number });
                    table.ForeignKey(
                        name: "fk_run_rooms_run_details_user_id_run_id",
                        columns: x => new { x.user_id, x.run_id },
                        principalTable: "run_details",
                        principalColumns: new[] { "user_id", "run_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_runs_details_by",
                table: "runs",
                column: "details_by");

            migrationBuilder.CreateIndex(
                name: "ix_run_items_user_id_kind_what_how_run_id",
                table: "run_items",
                columns: new[] { "user_id", "kind", "what", "how", "run_id" });

            migrationBuilder.CreateIndex(
                name: "ix_run_rooms_user_id_what_run_id",
                table: "run_rooms",
                columns: new[] { "user_id", "what", "run_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "run_items");

            migrationBuilder.DropTable(
                name: "run_rooms");

            migrationBuilder.DropTable(
                name: "run_details");

            migrationBuilder.DropIndex(
                name: "ix_runs_details_by",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "own_player",
                table: "tapes");

            migrationBuilder.DropColumn(
                name: "player_key",
                table: "server_state");

            migrationBuilder.DropColumn(
                name: "details_by",
                table: "runs");

            migrationBuilder.DropColumn(
                name: "players",
                table: "run_files");
        }
    }
}
