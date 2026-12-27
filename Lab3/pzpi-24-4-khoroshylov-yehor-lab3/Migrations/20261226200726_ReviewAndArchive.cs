using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Thermal.Migrations
{
    /// <inheritdoc />
    public partial class ReviewAndArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Imported",
                table: "Series",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Setup",
                table: "Series",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "AuthorId",
                table: "Passports",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Remark",
                table: "Passports",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Snapshot",
                table: "Passports",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Blocked",
                table: "AspNetUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Passports_AuthorId",
                table: "Passports",
                column: "AuthorId");

            migrationBuilder.AddForeignKey(
                name: "FK_Passports_AspNetUsers_AuthorId",
                table: "Passports",
                column: "AuthorId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql("""
                UPDATE Passports SET AuthorId = (
                    SELECT min(s.UserId) FROM Links l JOIN Series s ON s.Id = l.SeriesId
                    WHERE l.PassportId = Passports.Id HAVING count(DISTINCT s.UserId) = 1);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Passports_AspNetUsers_AuthorId",
                table: "Passports");

            migrationBuilder.DropIndex(
                name: "IX_Passports_AuthorId",
                table: "Passports");

            migrationBuilder.DropColumn(
                name: "Imported",
                table: "Series");

            migrationBuilder.DropColumn(
                name: "Setup",
                table: "Series");

            migrationBuilder.DropColumn(
                name: "AuthorId",
                table: "Passports");

            migrationBuilder.DropColumn(
                name: "Remark",
                table: "Passports");

            migrationBuilder.DropColumn(
                name: "Snapshot",
                table: "Passports");

            migrationBuilder.DropColumn(
                name: "Blocked",
                table: "AspNetUsers");
        }
    }
}
