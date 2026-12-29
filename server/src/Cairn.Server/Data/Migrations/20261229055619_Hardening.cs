using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cairn.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class Hardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_upload_problems_user_id",
                table: "upload_problems");

            migrationBuilder.AddColumn<int>(
                name: "read_by",
                table: "upload_problems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "started_from",
                table: "sign_ins",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "ix_upload_problems_user_id_sha256",
                table: "upload_problems",
                columns: new[] { "user_id", "sha256" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_upload_problems_user_id_sha256",
                table: "upload_problems");

            migrationBuilder.DropColumn(
                name: "read_by",
                table: "upload_problems");

            migrationBuilder.DropColumn(
                name: "started_from",
                table: "sign_ins");

            migrationBuilder.CreateIndex(
                name: "ix_upload_problems_user_id",
                table: "upload_problems",
                column: "user_id");
        }
    }
}
