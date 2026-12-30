using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300010_AddAudioOutputDevice")]
public sealed partial class AddAudioOutputDevice : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AudioOutputDeviceId",
            table: "PlayerStates",
            type: "TEXT",
            maxLength: 1024,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AudioOutputDeviceId",
            table: "PlayerStates");
    }
}
