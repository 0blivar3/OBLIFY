using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300008_AddTrackFilePathIdentity")]
public sealed partial class AddTrackFilePathIdentity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "TrackFilePath",
            table: "TrackFavorites",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TrackFilePath",
            table: "PlaylistTracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TrackFilePath",
            table: "ListeningHistory",
            type: "TEXT",
            nullable: true);

        // Backfill paths while the corresponding library records still exist.
        migrationBuilder.Sql("""
            UPDATE "TrackFavorites"
            SET "TrackFilePath" = (
                SELECT "FilePath" FROM "Tracks"
                WHERE "Tracks"."Id" = "TrackFavorites"."TrackId"
            )
            WHERE EXISTS (
                SELECT 1 FROM "Tracks"
                WHERE "Tracks"."Id" = "TrackFavorites"."TrackId"
            );

            UPDATE "PlaylistTracks"
            SET "TrackFilePath" = (
                SELECT "FilePath" FROM "Tracks"
                WHERE "Tracks"."Id" = "PlaylistTracks"."TrackId"
            )
            WHERE EXISTS (
                SELECT 1 FROM "Tracks"
                WHERE "Tracks"."Id" = "PlaylistTracks"."TrackId"
            );

            UPDATE "ListeningHistory"
            SET "TrackFilePath" = (
                SELECT "FilePath" FROM "Tracks"
                WHERE "Tracks"."Id" = "ListeningHistory"."TrackId"
            )
            WHERE "TrackId" IS NOT NULL;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_TrackFavorites_TrackFilePath",
            table: "TrackFavorites",
            column: "TrackFilePath");

        migrationBuilder.CreateIndex(
            name: "IX_PlaylistTracks_TrackFilePath",
            table: "PlaylistTracks",
            column: "TrackFilePath");

        migrationBuilder.CreateIndex(
            name: "IX_ListeningHistory_TrackFilePath",
            table: "ListeningHistory",
            column: "TrackFilePath");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_TrackFavorites_TrackFilePath", table: "TrackFavorites");
        migrationBuilder.DropIndex(name: "IX_PlaylistTracks_TrackFilePath", table: "PlaylistTracks");
        migrationBuilder.DropIndex(name: "IX_ListeningHistory_TrackFilePath", table: "ListeningHistory");

        migrationBuilder.DropColumn(name: "TrackFilePath", table: "TrackFavorites");
        migrationBuilder.DropColumn(name: "TrackFilePath", table: "PlaylistTracks");
        migrationBuilder.DropColumn(name: "TrackFilePath", table: "ListeningHistory");
    }
}
