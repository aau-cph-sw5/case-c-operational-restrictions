using Backend.Data;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861

namespace Backend.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261130100000_AddOperatorRequiredSignatures")]
public partial class AddOperatorRequiredSignatures : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "RestrictionVersion",
            table: "Signature",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.Sql(
            """
            UPDATE "Signature" AS signature
            SET "RestrictionVersion" = restriction."Version"
            FROM "OperationalRestrictions" AS restriction
            WHERE signature."OperationalRestrictionId" = restriction."RestrictionId";
            """);

        migrationBuilder.CreateTable(
            name: "RequiresSignatures",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OperationalRestrictionId = table.Column<Guid>(type: "uuid", nullable: false),
                SigneeId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                OpenedAt = table.Column<DateTime?>(type: "timestamp with time zone", nullable: true),
                RequiresSignatureStatus = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RequiresSignatures", row => row.Id);
                table.ForeignKey(
                    name: "FK_RequiresSignatures_OperationalRestrictions_OperationalRestrictionId",
                    column: row => row.OperationalRestrictionId,
                    principalTable: "OperationalRestrictions",
                    principalColumn: "RestrictionId",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_RequiresSignatures_Users_SigneeId",
                    column: row => row.SigneeId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RequiresSignatures_OperationalRestrictionId_SigneeId",
            table: "RequiresSignatures",
            columns: new[] { "OperationalRestrictionId", "SigneeId" },
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_RequiresSignatures_SigneeId",
            table: "RequiresSignatures",
            column: "SigneeId");

        migrationBuilder.CreateTable(
            name: "RequiredSignatureOverrideEvents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                ActorRole = table.Column<string>(type: "text", nullable: false),
                OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<string>(type: "text", nullable: false),
                PendingCount = table.Column<int>(type: "integer", nullable: false),
                PendingRestrictionIds = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RequiredSignatureOverrideEvents", row => row.Id);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "RequiredSignatureOverrideEvents");
        migrationBuilder.DropTable(name: "RequiresSignatures");
        migrationBuilder.DropColumn(name: "RestrictionVersion", table: "Signature");
    }
}
