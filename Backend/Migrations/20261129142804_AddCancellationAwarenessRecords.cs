using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Backend.Migrations
{
    /// <inheritdoc />
    public partial class AddCancellationAwarenessRecords : Migration
    {
        private static readonly string[] AwarenessIndexColumns =
        [
            "OriginalRestrictionId",
            "ImplementationSignerId"
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CancellationAwarenessRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginalRestrictionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImplementationSignerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImplementationSignerName = table.Column<string>(type: "text", nullable: false),
                    Outcome = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: true),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorName = table.Column<string>(type: "text", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CancellationAwarenessRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CancellationAwarenessRecords_Restriction",
                        column: x => x.OriginalRestrictionId,
                        principalTable: "OperationalRestrictions",
                        principalColumn: "RestrictionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CancellationAwarenessRecords_Restriction_Signer",
                table: "CancellationAwarenessRecords",
                columns: AwarenessIndexColumns,
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CancellationAwarenessRecords");
        }
    }
}
