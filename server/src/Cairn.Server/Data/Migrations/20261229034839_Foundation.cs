using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cairn.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class Foundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "files",
                columns: table => new
                {
                    sha256 = table.Column<byte[]>(type: "bytea", nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_files", x => x.sha256);
                    table.CheckConstraint("ck_files_sha256", "length(sha256) = 32");
                    table.CheckConstraint("ck_files_size_bytes", "size_bytes >= 0");
                });

            migrationBuilder.CreateTable(
                name: "server_state",
                columns: table => new
                {
                    only_row = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    server_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cleanup_paused_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_server_state", x => x.only_row);
                    table.CheckConstraint("ck_server_state_only_row", "only_row");
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issuer = table.Column<string>(type: "text", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    is_admin = table.Column<bool>(type: "boolean", nullable: false),
                    blocked = table.Column<bool>(type: "boolean", nullable: false),
                    limit_bytes = table.Column<long>(type: "bigint", nullable: true),
                    change_counter = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    last_sign_in_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.user_id);
                    table.CheckConstraint("ck_users_limit_bytes", "limit_bytes >= 0");
                });

            migrationBuilder.CreateTable(
                name: "computers",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    computer_id = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_computers", x => new { x.user_id, x.computer_id });
                    table.ForeignKey(
                        name: "fk_computers_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_files",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sha256 = table.Column<byte[]>(type: "bytea", nullable: false),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    computer_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_files", x => new { x.user_id, x.sha256 });
                    table.ForeignKey(
                        name: "fk_user_files_files_sha256",
                        column: x => x.sha256,
                        principalTable: "files",
                        principalColumn: "sha256");
                    table.ForeignKey(
                        name: "fk_user_files_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tokens",
                columns: table => new
                {
                    token_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    personal_name = table.Column<string>(type: "text", nullable: true),
                    client_name = table.Column<string>(type: "text", nullable: true),
                    client_version = table.Column<string>(type: "text", nullable: true),
                    computer_id = table.Column<string>(type: "text", nullable: true),
                    profile_key = table.Column<string>(type: "text", nullable: true),
                    profile_label = table.Column<string>(type: "text", nullable: true),
                    rights = table.Column<short[]>(type: "smallint[]", nullable: false),
                    admin_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    last_used_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tokens", x => x.token_id);
                    table.CheckConstraint("ck_tokens_kind", "(personal_name is null) = (computer_id is not null and client_name is not null and profile_key is not null)");
                    table.CheckConstraint("ck_tokens_token_hash", "length(token_hash) = 32");
                    table.ForeignKey(
                        name: "fk_tokens_computers_user_id_computer_id",
                        columns: x => new { x.user_id, x.computer_id },
                        principalTable: "computers",
                        principalColumns: new[] { "user_id", "computer_id" });
                    table.ForeignKey(
                        name: "fk_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tokens_token_hash",
                table: "tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tokens_user_id_computer_id_client_name_profile_key",
                table: "tokens",
                columns: new[] { "user_id", "computer_id", "client_name", "profile_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_files_sha256",
                table: "user_files",
                column: "sha256");

            migrationBuilder.CreateIndex(
                name: "ix_users_issuer_subject",
                table: "users",
                columns: new[] { "issuer", "subject" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "server_state");

            migrationBuilder.DropTable(
                name: "tokens");

            migrationBuilder.DropTable(
                name: "user_files");

            migrationBuilder.DropTable(
                name: "computers");

            migrationBuilder.DropTable(
                name: "files");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
