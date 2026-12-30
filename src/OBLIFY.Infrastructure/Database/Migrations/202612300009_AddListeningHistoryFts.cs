using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300009_AddListeningHistoryFts")]
public sealed partial class AddListeningHistoryFts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE VIRTUAL TABLE "ListeningHistoryFts" USING fts5(
                "HistoryId" UNINDEXED,
                "TrackTitle",
                "TrackArtist",
                "TrackAlbum",
                tokenize = 'unicode61 remove_diacritics 2'
            );

            INSERT INTO "ListeningHistoryFts"("HistoryId", "TrackTitle", "TrackArtist", "TrackAlbum")
            SELECT CAST("Id" AS TEXT), "TrackTitle", "TrackArtist", "TrackAlbum"
            FROM "ListeningHistory";

            CREATE TRIGGER "TR_ListeningHistory_Fts_Insert"
            AFTER INSERT ON "ListeningHistory"
            BEGIN
                INSERT INTO "ListeningHistoryFts"("HistoryId", "TrackTitle", "TrackArtist", "TrackAlbum")
                VALUES (CAST(new."Id" AS TEXT), new."TrackTitle", new."TrackArtist", new."TrackAlbum");
            END;

            CREATE TRIGGER "TR_ListeningHistory_Fts_Delete"
            AFTER DELETE ON "ListeningHistory"
            BEGIN
                DELETE FROM "ListeningHistoryFts" WHERE "HistoryId" = CAST(old."Id" AS TEXT);
            END;

            CREATE TRIGGER "TR_ListeningHistory_Fts_Update"
            AFTER UPDATE OF "TrackTitle", "TrackArtist", "TrackAlbum" ON "ListeningHistory"
            BEGIN
                DELETE FROM "ListeningHistoryFts" WHERE "HistoryId" = CAST(old."Id" AS TEXT);
                INSERT INTO "ListeningHistoryFts"("HistoryId", "TrackTitle", "TrackArtist", "TrackAlbum")
                VALUES (CAST(new."Id" AS TEXT), new."TrackTitle", new."TrackArtist", new."TrackAlbum");
            END;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS "TR_ListeningHistory_Fts_Insert";
            DROP TRIGGER IF EXISTS "TR_ListeningHistory_Fts_Delete";
            DROP TRIGGER IF EXISTS "TR_ListeningHistory_Fts_Update";
            DROP TABLE IF EXISTS "ListeningHistoryFts";
            """);
    }
}
