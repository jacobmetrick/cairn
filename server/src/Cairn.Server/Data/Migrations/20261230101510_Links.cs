using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cairn.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class Links : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "ak_tapes_user_id_tape_id",
                table: "tapes",
                columns: new[] { "user_id", "tape_id" });

            migrationBuilder.CreateTable(
                name: "links",
                columns: table => new
                {
                    link_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tape_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_links", x => x.link_id);
                    table.ForeignKey(
                        name: "fk_links_tapes_user_id_tape_id",
                        columns: x => new { x.user_id, x.tape_id },
                        principalTable: "tapes",
                        principalColumns: new[] { "user_id", "tape_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_links_token",
                table: "links",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_links_user_id_tape_id",
                table: "links",
                columns: new[] { "user_id", "tape_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "links");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_tapes_user_id_tape_id",
                table: "tapes");
        }
    }
}
