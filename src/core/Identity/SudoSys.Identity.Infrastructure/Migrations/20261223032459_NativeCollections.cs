using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudoSys.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Troca as tabelas filhas por arrays nativos. O scaffold do EF não copia dados, por isso a ordem é manual.
    /// ATENÇÃO: o DROP das tabelas filhas é destrutivo e exige backup antes de aplicar (OD-006).
    /// Dados inconsistentes violam o CHECK e desfazem a migration; nunca viram "todas as empresas".
    /// </summary>
    public partial class NativeCollections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid[]>(
                name: "company_ids",
                schema: "identity",
                table: "users",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string[]>(
                name: "permissions",
                schema: "identity",
                table: "roles",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.Sql("""
                UPDATE identity.users AS u SET company_ids = s.ids
                FROM (SELECT user_id, array_agg(company_id ORDER BY company_id) AS ids
                      FROM identity.user_company_scope GROUP BY user_id) AS s
                WHERE s.user_id = u.id;

                UPDATE identity.roles AS r SET permissions = p.names
                FROM (SELECT role_id, array_agg(permission::text ORDER BY permission COLLATE "C") AS names
                      FROM identity.role_permissions GROUP BY role_id) AS p
                WHERE p.role_id = r.id;

                ALTER TABLE identity.users ALTER COLUMN company_ids DROP DEFAULT;
                ALTER TABLE identity.roles ALTER COLUMN permissions DROP DEFAULT;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_company_scope",
                schema: "identity",
                table: "users",
                sql: "company_scope_all = (cardinality(company_ids) = 0)");

            migrationBuilder.DropTable(
                name: "role_permissions",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "user_company_scope",
                schema: "identity");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "role_permissions",
                schema: "identity",
                columns: table => new
                {
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permission = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_role_permissions", x => new { x.role_id, x.permission });
                    table.ForeignKey(
                        name: "FK_role_permissions_roles_role_id",
                        column: x => x.role_id,
                        principalSchema: "identity",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_company_scope",
                schema: "identity",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_company_scope", x => new { x.user_id, x.company_id });
                    table.ForeignKey(
                        name: "FK_user_company_scope_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_role_permissions_office_id",
                schema: "identity",
                table: "role_permissions",
                column: "office_id");

            migrationBuilder.CreateIndex(
                name: "IX_user_company_scope_office_id",
                schema: "identity",
                table: "user_company_scope",
                column: "office_id");

            migrationBuilder.Sql("""
                INSERT INTO identity.role_permissions (role_id, permission, office_id)
                SELECT id, unnest(permissions), office_id FROM identity.roles;

                INSERT INTO identity.user_company_scope (user_id, company_id, office_id)
                SELECT id, unnest(company_ids), office_id FROM identity.users;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_users_company_scope",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "company_ids",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "permissions",
                schema: "identity",
                table: "roles");
        }
    }
}
