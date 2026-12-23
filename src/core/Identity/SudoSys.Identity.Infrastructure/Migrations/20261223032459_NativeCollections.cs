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
            // Sem o bloqueio, uma revogação ainda não confirmada escaparia da cópia e a permissão voltaria.
            // As conferências vêm antes de tudo: se falharem, nenhuma tabela antiga é apagada.
            migrationBuilder.Sql("""
                LOCK TABLE identity.users, identity.roles, identity.user_company_scope, identity.role_permissions
                    IN ACCESS EXCLUSIVE MODE;

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM identity.role_permissions AS p
                               JOIN identity.roles AS r ON r.id = p.role_id
                               WHERE p.office_id IS DISTINCT FROM r.office_id) THEN
                        RAISE EXCEPTION 'identity.role_permissions.office_id differs from its role';
                    END IF;

                    IF EXISTS (SELECT 1 FROM identity.user_company_scope AS s
                               JOIN identity.users AS u ON u.id = s.user_id
                               WHERE s.office_id IS DISTINCT FROM u.office_id) THEN
                        RAISE EXCEPTION 'identity.user_company_scope.office_id differs from its user';
                    END IF;

                    IF EXISTS (SELECT 1 FROM identity.users AS u
                               LEFT JOIN identity.roles AS r ON r.id = u.role_id
                               WHERE r.id IS NULL
                                  OR (NOT r.is_system AND r.office_id IS DISTINCT FROM u.office_id)) THEN
                        RAISE EXCEPTION 'identity.users.role_id is missing or belongs to another office';
                    END IF;
                END $$;
                """);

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
