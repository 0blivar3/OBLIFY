using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300002_AddLibraryFolders")]
public sealed class AddLibraryFolders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LibraryFolders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Path = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                DisplayName = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                DateAddedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                LastScannedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_LibraryFolders", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_LibraryFolders_Path",
            table: "LibraryFolders",
            column: "Path",
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "LibraryFolders");
    }
}
