using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Backend.Migrations
{
    /// <inheritdoc />
    public partial class AddSignatureAttemptKeyIndex : Migration
    {
        private static readonly string[] s_indexColumns = ["AttemptKey", "SigneeId"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Signature_AttemptKey_SigneeId",
                table: "Signature",
                columns: s_indexColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Signature_AttemptKey_SigneeId",
                table: "Signature");
        }
    }
}
