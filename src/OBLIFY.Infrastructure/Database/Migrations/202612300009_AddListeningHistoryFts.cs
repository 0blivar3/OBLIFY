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
                "TrackTitle",
                "TrackArtist",
                "TrackAlbum",
                tokenize = 'unicode61 remove_diacritics 2'
            );

            INSERT INTO "ListeningHistoryFts"(rowid, "TrackTitle", "TrackArtist", "TrackAlbum")
            SELECT "Id", "TrackTitle", "TrackArtist", "TrackAlbum"
            FROM "ListeningHistory";

            CREATE TRIGGER "TR_ListeningHistory_Fts_Insert"
            AFTER INSERT ON "ListeningHistory"
            BEGIN
                INSERT INTO "ListeningHistoryFts"(rowid, "TrackTitle", "TrackArtist", "TrackAlbum")
                VALUES (new."Id", new."TrackTitle", new."TrackArtist", new."TrackAlbum");
            END;

            CREATE TRIGGER "TR_ListeningHistory_Fts_Delete"
            AFTER DELETE ON "ListeningHistory"
            BEGIN
                DELETE FROM "ListeningHistoryFts" WHERE rowid = old."Id";
            END;

            CREATE TRIGGER "TR_ListeningHistory_Fts_Update"
            AFTER UPDATE OF "TrackTitle", "TrackArtist", "TrackAlbum" ON "ListeningHistory"
            BEGIN
                DELETE FROM "ListeningHistoryFts" WHERE rowid = old."Id";
                INSERT INTO "ListeningHistoryFts"(rowid, "TrackTitle", "TrackArtist", "TrackAlbum")
                VALUES (new."Id", new."TrackTitle", new."TrackArtist", new."TrackAlbum");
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
