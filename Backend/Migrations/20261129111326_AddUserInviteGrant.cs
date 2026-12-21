using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Backend.Migrations
{
    /// <inheritdoc />
    public partial class AddUserInviteGrant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO "Permissions" ("Id", "Name", "Description")
                VALUES ('20000000-0000-0000-0000-000000000002', 'User:Invite', 'Invite new users and assign their role')
                ON CONFLICT ("Name") DO NOTHING;

                INSERT INTO "RolePermissions" ("RoleId", "PermissionId")
                SELECT r."Id", p."Id"
                FROM "Roles" r CROSS JOIN "Permissions" p
                WHERE r."Name" = 'Betriebsleiter' AND p."Name" = 'User:Invite'
                ON CONFLICT ("RoleId", "PermissionId") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM "Permissions"
                WHERE "Id" = '20000000-0000-0000-0000-000000000002'
                  AND "Name" = 'User:Invite';
                """);
        }
    }
}
