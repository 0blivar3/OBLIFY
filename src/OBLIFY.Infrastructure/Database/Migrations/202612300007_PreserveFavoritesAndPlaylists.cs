using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300007_PreserveFavoritesAndPlaylists")]
public sealed partial class PreserveFavoritesAndPlaylists : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "TrackFavorites_new" (
                "TrackId" TEXT NOT NULL CONSTRAINT "PK_TrackFavorites" PRIMARY KEY,
                "AddedAtUtc" TEXT NOT NULL,
                "TrackTitle" TEXT NOT NULL,
                "TrackArtist" TEXT NOT NULL,
                "TrackAlbum" TEXT NOT NULL,
                "TrackGenre" TEXT NULL
            );

            INSERT INTO "TrackFavorites_new"
                ("TrackId", "AddedAtUtc", "TrackTitle", "TrackArtist", "TrackAlbum", "TrackGenre")
            SELECT f."TrackId", f."AddedAtUtc", t."Title", t."Artist", t."Album", t."Genre"
            FROM "TrackFavorites" AS f
            INNER JOIN "Tracks" AS t ON t."Id" = f."TrackId";

            DROP TABLE "TrackFavorites";
            ALTER TABLE "TrackFavorites_new" RENAME TO "TrackFavorites";

            CREATE TABLE "PlaylistTracks_new" (
                "PlaylistId" TEXT NOT NULL,
                "TrackId" TEXT NOT NULL,
                "Position" INTEGER NOT NULL,
                "DateAddedUtc" TEXT NOT NULL,
                "TrackTitle" TEXT NOT NULL,
                "TrackArtist" TEXT NOT NULL,
                "TrackAlbum" TEXT NOT NULL,
                "TrackGenre" TEXT NULL,
                CONSTRAINT "PK_PlaylistTracks" PRIMARY KEY ("PlaylistId", "TrackId"),
                CONSTRAINT "FK_PlaylistTracks_Playlists_PlaylistId"
                    FOREIGN KEY ("PlaylistId") REFERENCES "Playlists" ("Id") ON DELETE CASCADE
            );

            INSERT INTO "PlaylistTracks_new"
                ("PlaylistId", "TrackId", "Position", "DateAddedUtc",
                 "TrackTitle", "TrackArtist", "TrackAlbum", "TrackGenre")
            SELECT p."PlaylistId", p."TrackId", p."Position", p."DateAddedUtc",
                   t."Title", t."Artist", t."Album", t."Genre"
            FROM "PlaylistTracks" AS p
            INNER JOIN "Tracks" AS t ON t."Id" = p."TrackId";

            DROP TABLE "PlaylistTracks";
            ALTER TABLE "PlaylistTracks_new" RENAME TO "PlaylistTracks";

            CREATE UNIQUE INDEX "IX_PlaylistTracks_PlaylistId_Position"
                ON "PlaylistTracks" ("PlaylistId", "Position");
            CREATE INDEX "IX_PlaylistTracks_TrackId"
                ON "PlaylistTracks" ("TrackId");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "TrackFavorites_old" (
                "TrackId" TEXT NOT NULL CONSTRAINT "PK_TrackFavorites" PRIMARY KEY,
                "AddedAtUtc" TEXT NOT NULL,
                CONSTRAINT "FK_TrackFavorites_Tracks_TrackId"
                    FOREIGN KEY ("TrackId") REFERENCES "Tracks" ("Id") ON DELETE CASCADE
            );

            INSERT INTO "TrackFavorites_old" ("TrackId", "AddedAtUtc")
            SELECT "TrackId", "AddedAtUtc" FROM "TrackFavorites"
            WHERE EXISTS (SELECT 1 FROM "Tracks" WHERE "Tracks"."Id" = "TrackFavorites"."TrackId");

            DROP TABLE "TrackFavorites";
            ALTER TABLE "TrackFavorites_old" RENAME TO "TrackFavorites";

            CREATE TABLE "PlaylistTracks_old" (
                "PlaylistId" TEXT NOT NULL,
                "TrackId" TEXT NOT NULL,
                "Position" INTEGER NOT NULL,
                "DateAddedUtc" TEXT NOT NULL,
                CONSTRAINT "PK_PlaylistTracks" PRIMARY KEY ("PlaylistId", "TrackId"),
                CONSTRAINT "FK_PlaylistTracks_Playlists_PlaylistId"
                    FOREIGN KEY ("PlaylistId") REFERENCES "Playlists" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_PlaylistTracks_Tracks_TrackId"
                    FOREIGN KEY ("TrackId") REFERENCES "Tracks" ("Id") ON DELETE CASCADE
            );

            INSERT INTO "PlaylistTracks_old" ("PlaylistId", "TrackId", "Position", "DateAddedUtc")
            SELECT p."PlaylistId", p."TrackId", p."Position", p."DateAddedUtc"
            FROM "PlaylistTracks" AS p
            WHERE EXISTS (SELECT 1 FROM "Tracks" WHERE "Tracks"."Id" = p."TrackId");

            DROP TABLE "PlaylistTracks";
            ALTER TABLE "PlaylistTracks_old" RENAME TO "PlaylistTracks";
            CREATE UNIQUE INDEX "IX_PlaylistTracks_PlaylistId_Position"
                ON "PlaylistTracks" ("PlaylistId", "Position");
            CREATE INDEX "IX_PlaylistTracks_TrackId" ON "PlaylistTracks" ("TrackId");
            """);
    }
}
