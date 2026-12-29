using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Cairn.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class Runs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "purge_marks",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<short>(type: "smallint", nullable: false),
                    mark = table.Column<byte[]>(type: "bytea", nullable: false),
                    purged_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purge_marks", x => new { x.user_id, x.kind, x.mark });
                    table.CheckConstraint("ck_purge_marks_kind", "kind in (1, 2, 3)");
                    table.CheckConstraint("ck_purge_marks_mark", "length(mark) = 32");
                    table.ForeignKey(
                        name: "fk_purge_marks_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "purged_runs",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_number = table.Column<long>(type: "bigint", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    merged_into = table.Column<Guid>(type: "uuid", nullable: true),
                    purged_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purged_runs", x => new { x.user_id, x.change_number });
                    table.ForeignKey(
                        name: "fk_purged_runs_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "runs",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_number = table.Column<long>(type: "bigint", nullable: false),
                    trashed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    seed = table.Column<string>(type: "text", nullable: true),
                    start_time = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    characters = table.Column<string[]>(type: "text[]", nullable: true),
                    player_count = table.Column<int>(type: "integer", nullable: true),
                    ascension = table.Column<int>(type: "integer", nullable: true),
                    game_mode = table.Column<string>(type: "text", nullable: true),
                    custom = table.Column<bool>(type: "boolean", nullable: true),
                    acts = table.Column<string[]>(type: "text[]", nullable: true),
                    modifiers = table.Column<string[]>(type: "text[]", nullable: true),
                    result = table.Column<short>(type: "smallint", nullable: true),
                    floor = table.Column<int>(type: "integer", nullable: true),
                    score = table.Column<long>(type: "bigint", nullable: true),
                    run_time_seconds = table.Column<int>(type: "integer", nullable: true),
                    game_version = table.Column<string>(type: "text", nullable: true),
                    list_time = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    match_key = table.Column<byte[]>(type: "bytea", nullable: true),
                    branch_time = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    branch_source_file = table.Column<string>(type: "text", nullable: true),
                    branch_source_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    branch_source_run = table.Column<Guid>(type: "uuid", nullable: true),
                    branch_root_run = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_runs", x => x.run_id);
                    table.UniqueConstraint("ak_runs_user_id_run_id", x => new { x.user_id, x.run_id });
                    table.CheckConstraint("ck_runs_match_key", "length(match_key) = 32");
                    table.ForeignKey(
                        name: "fk_runs_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "upload_problems",
                columns: table => new
                {
                    problem_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    sha256 = table.Column<byte[]>(type: "bytea", nullable: true),
                    size_bytes = table.Column<long>(type: "bigint", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: false),
                    message = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_upload_problems", x => x.problem_id);
                    table.ForeignKey(
                        name: "fk_upload_problems_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "run_files",
                columns: table => new
                {
                    run_file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sha256 = table.Column<byte[]>(type: "bytea", nullable: false),
                    file_name = table.Column<string>(type: "text", nullable: false),
                    origin = table.Column<short>(type: "smallint", nullable: false),
                    not_mine = table.Column<bool>(type: "boolean", nullable: false),
                    uploaded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    read_by = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_run_files", x => x.run_file_id);
                    table.ForeignKey(
                        name: "fk_run_files_runs_user_id_run_id",
                        columns: x => new { x.user_id, x.run_id },
                        principalTable: "runs",
                        principalColumns: new[] { "user_id", "run_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_run_files_user_files_user_id_sha256",
                        columns: x => new { x.user_id, x.sha256 },
                        principalTable: "user_files",
                        principalColumns: new[] { "user_id", "sha256" });
                });

            migrationBuilder.CreateTable(
                name: "tapes",
                columns: table => new
                {
                    tape_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sha256 = table.Column<byte[]>(type: "bytea", nullable: false),
                    file_name = table.Column<string>(type: "text", nullable: false),
                    content_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    state = table.Column<short>(type: "smallint", nullable: false),
                    recompressed = table.Column<bool>(type: "boolean", nullable: false),
                    seat = table.Column<int>(type: "integer", nullable: true),
                    not_mine = table.Column<bool>(type: "boolean", nullable: false),
                    without_account_ids = table.Column<bool>(type: "boolean", nullable: false),
                    recorder_version = table.Column<string>(type: "text", nullable: false),
                    computer_id = table.Column<string>(type: "text", nullable: true),
                    uploaded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    read_by = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tapes", x => x.tape_id);
                    table.CheckConstraint("ck_tapes_content_hash", "length(content_hash) = 32");
                    table.ForeignKey(
                        name: "fk_tapes_runs_user_id_run_id",
                        columns: x => new { x.user_id, x.run_id },
                        principalTable: "runs",
                        principalColumns: new[] { "user_id", "run_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_tapes_user_files_user_id_sha256",
                        columns: x => new { x.user_id, x.sha256 },
                        principalTable: "user_files",
                        principalColumns: new[] { "user_id", "sha256" });
                });

            migrationBuilder.CreateIndex(
                name: "ix_run_files_read_by",
                table: "run_files",
                column: "read_by");

            migrationBuilder.CreateIndex(
                name: "ix_run_files_user_id_run_id",
                table: "run_files",
                columns: new[] { "user_id", "run_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_run_files_user_id_sha256",
                table: "run_files",
                columns: new[] { "user_id", "sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runs_branch_root_run",
                table: "runs",
                column: "branch_root_run",
                filter: "branch_root_run is not null");

            migrationBuilder.CreateIndex(
                name: "ix_runs_branch_source_run",
                table: "runs",
                column: "branch_source_run",
                filter: "branch_source_run is not null");

            migrationBuilder.CreateIndex(
                name: "ix_runs_match_key_start_time",
                table: "runs",
                columns: new[] { "match_key", "start_time" },
                filter: "match_key is not null");

            migrationBuilder.CreateIndex(
                name: "ix_runs_user_id_branch_source_hash",
                table: "runs",
                columns: new[] { "user_id", "branch_source_hash" },
                filter: "branch_source_hash is not null");

            migrationBuilder.CreateIndex(
                name: "ix_runs_user_id_change_number",
                table: "runs",
                columns: new[] { "user_id", "change_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_runs_user_id_list_time_run_id",
                table: "runs",
                columns: new[] { "user_id", "list_time", "run_id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_tapes_read_by",
                table: "tapes",
                column: "read_by");

            migrationBuilder.CreateIndex(
                name: "ix_tapes_user_id_content_hash",
                table: "tapes",
                columns: new[] { "user_id", "content_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tapes_user_id_run_id",
                table: "tapes",
                columns: new[] { "user_id", "run_id" });

            migrationBuilder.CreateIndex(
                name: "ix_tapes_user_id_sha256",
                table: "tapes",
                columns: new[] { "user_id", "sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_upload_problems_at",
                table: "upload_problems",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_upload_problems_user_id",
                table: "upload_problems",
                column: "user_id");

            // By hand: EF Core can't clear one column of a foreign key and keep the other. Needs Postgres 15.
            foreach (string column in new[] { "branch_source_run", "branch_root_run" })
                migrationBuilder.Sql($"alter table runs add constraint fk_runs_{column} foreign key (user_id, {column}) references runs (user_id, run_id) on delete set null ({column})");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "purge_marks");

            migrationBuilder.DropTable(
                name: "purged_runs");

            migrationBuilder.DropTable(
                name: "run_files");

            migrationBuilder.DropTable(
                name: "tapes");

            migrationBuilder.DropTable(
                name: "upload_problems");

            migrationBuilder.DropTable(
                name: "runs");
        }
    }
}
