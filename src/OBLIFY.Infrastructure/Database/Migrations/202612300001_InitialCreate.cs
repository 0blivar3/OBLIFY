using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300001_InitialCreate")]
public sealed class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Tracks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                FilePath = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                Artist = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                Album = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                AlbumArtist = table.Column<string>(type: "TEXT", nullable: true),
                Genre = table.Column<string>(type: "TEXT", nullable: true),
                Year = table.Column<int>(type: "INTEGER", nullable: true),
                TrackNumber = table.Column<int>(type: "INTEGER", nullable: true),
                Duration = table.Column<TimeSpan>(type: "TEXT", nullable: false),
                ArtworkPath = table.Column<string>(type: "TEXT", nullable: true),
                FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                BitrateKbps = table.Column<int>(type: "INTEGER", nullable: true),
                SampleRateHz = table.Column<int>(type: "INTEGER", nullable: true),
                BitDepth = table.Column<int>(type: "INTEGER", nullable: true),
                DateAddedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Tracks", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_Tracks_FilePath",
            table: "Tracks",
            column: "FilePath",
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Tracks");
    }
}
