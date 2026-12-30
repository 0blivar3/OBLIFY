using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300004_AddListeningAndPlayerState")]
public sealed class AddListeningAndPlayerState : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TrackFavorites",
            columns: table => new
            {
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false),
                AddedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TrackFavorites", x => x.TrackId);
                table.ForeignKey("FK_TrackFavorites_Tracks_TrackId", x => x.TrackId, "Tracks", "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ListeningHistory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false),
                PlayedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                ListenedMilliseconds = table.Column<long>(type: "INTEGER", nullable: false),
                Completed = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ListeningHistory", x => x.Id);
                table.ForeignKey("FK_ListeningHistory_Tracks_TrackId", x => x.TrackId, "Tracks", "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PlayerStates",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                QueueTrackIdsJson = table.Column<string>(type: "TEXT", nullable: false),
                CurrentTrackId = table.Column<Guid>(type: "TEXT", nullable: true),
                PositionMilliseconds = table.Column<long>(type: "INTEGER", nullable: false),
                VolumePercent = table.Column<double>(type: "REAL", nullable: false),
                ShuffleEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                RepeatMode = table.Column<int>(type: "INTEGER", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_PlayerStates", x => x.Id));

        migrationBuilder.CreateIndex("IX_ListeningHistory_TrackId_PlayedAtUtc", "ListeningHistory", new[] { "TrackId", "PlayedAtUtc" });
        migrationBuilder.CreateIndex("IX_ListeningHistory_PlayedAtUtc", "ListeningHistory", "PlayedAtUtc");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("ListeningHistory");
        migrationBuilder.DropTable("PlayerStates");
        migrationBuilder.DropTable("TrackFavorites");
    }
}
