using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300006_DecoupleListeningHistory")]
public sealed class DecoupleListeningHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "ListeningHistory_new" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_ListeningHistory" PRIMARY KEY,
                "TrackId" TEXT NULL,
                "TrackTitle" TEXT NOT NULL,
                "TrackArtist" TEXT NOT NULL,
                "TrackAlbum" TEXT NOT NULL,
                "TrackGenre" TEXT NULL,
                "PlayedAtUtc" TEXT NOT NULL,
                "ListenedMilliseconds" INTEGER NOT NULL,
                "Completed" INTEGER NOT NULL,
                CONSTRAINT "FK_ListeningHistory_Tracks_TrackId"
                    FOREIGN KEY ("TrackId") REFERENCES "Tracks" ("Id") ON DELETE SET NULL
            );

            INSERT INTO "ListeningHistory_new"
                ("Id", "TrackId", "TrackTitle", "TrackArtist", "TrackAlbum", "TrackGenre",
                 "PlayedAtUtc", "ListenedMilliseconds", "Completed")
            SELECT h."Id", h."TrackId",
                COALESCE(t."Title", 'Unavailable track'),
                COALESCE(t."Artist", ''),
                COALESCE(t."Album", ''),
                t."Genre",
                h."PlayedAtUtc", h."ListenedMilliseconds", h."Completed"
            FROM "ListeningHistory" AS h
            LEFT JOIN "Tracks" AS t ON t."Id" = h."TrackId";

            DROP TABLE "ListeningHistory";
            ALTER TABLE "ListeningHistory_new" RENAME TO "ListeningHistory";

            CREATE INDEX "IX_ListeningHistory_PlayedAtUtc"
                ON "ListeningHistory" ("PlayedAtUtc");
            CREATE INDEX "IX_ListeningHistory_TrackId_PlayedAtUtc"
                ON "ListeningHistory" ("TrackId", "PlayedAtUtc");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "ListeningHistory_old" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_ListeningHistory" PRIMARY KEY,
                "TrackId" TEXT NOT NULL,
                "PlayedAtUtc" TEXT NOT NULL,
                "ListenedMilliseconds" INTEGER NOT NULL,
                "Completed" INTEGER NOT NULL,
                CONSTRAINT "FK_ListeningHistory_Tracks_TrackId"
                    FOREIGN KEY ("TrackId") REFERENCES "Tracks" ("Id") ON DELETE CASCADE
            );

            INSERT INTO "ListeningHistory_old"
                ("Id", "TrackId", "PlayedAtUtc", "ListenedMilliseconds", "Completed")
            SELECT "Id", "TrackId", "PlayedAtUtc", "ListenedMilliseconds", "Completed"
            FROM "ListeningHistory" WHERE "TrackId" IS NOT NULL;

            DROP TABLE "ListeningHistory";
            ALTER TABLE "ListeningHistory_old" RENAME TO "ListeningHistory";
            CREATE INDEX "IX_ListeningHistory_PlayedAtUtc"
                ON "ListeningHistory" ("PlayedAtUtc");
            CREATE INDEX "IX_ListeningHistory_TrackId_PlayedAtUtc"
                ON "ListeningHistory" ("TrackId", "PlayedAtUtc");
            """);
    }
}
