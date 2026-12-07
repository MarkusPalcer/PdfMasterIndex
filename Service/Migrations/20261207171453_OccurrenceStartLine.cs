using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PdfMasterIndex.Service.Migrations
{
    /// <inheritdoc />
    public partial class OccurrenceStartLine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Line",
                table: "Occurrences",
                type: "int",
                nullable: true);

            migrationBuilder.Sql("UPDATE [Documents] SET [Hash] = ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Line",
                table: "Occurrences");
        }
    }
}
