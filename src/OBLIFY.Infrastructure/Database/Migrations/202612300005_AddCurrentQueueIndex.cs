using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
[Migration("202612300005_AddCurrentQueueIndex")]
public sealed class AddCurrentQueueIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<int>(
            name: "CurrentQueueIndex",
            table: "PlayerStates",
            type: "INTEGER",
            nullable: false,
            defaultValue: -1);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "CurrentQueueIndex", table: "PlayerStates");
}
