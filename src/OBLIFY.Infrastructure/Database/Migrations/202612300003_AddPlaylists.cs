using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300003_AddPlaylists")]
public sealed class AddPlaylists : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Playlists",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                Description = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                DateCreatedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                DateModifiedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_Playlists", x => x.Id));

        migrationBuilder.CreateTable(
            name: "PlaylistTracks",
            columns: table => new
            {
                PlaylistId = table.Column<Guid>(type: "TEXT", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                DateAddedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PlaylistTracks", x => new { x.PlaylistId, x.TrackId });
                table.ForeignKey(
                    name: "FK_PlaylistTracks_Playlists_PlaylistId",
                    column: x => x.PlaylistId,
                    principalTable: "Playlists",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_PlaylistTracks_Tracks_TrackId",
                    column: x => x.TrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(name: "IX_Playlists_Name", table: "Playlists", column: "Name");
        migrationBuilder.CreateIndex(
            name: "IX_PlaylistTracks_PlaylistId_Position",
            table: "PlaylistTracks",
            columns: new[] { "PlaylistId", "Position" },
            unique: true);
        migrationBuilder.CreateIndex(name: "IX_PlaylistTracks_TrackId", table: "PlaylistTracks", column: "TrackId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "PlaylistTracks");
        migrationBuilder.DropTable(name: "Playlists");
    }
}
