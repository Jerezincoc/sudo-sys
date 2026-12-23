using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

namespace SudoSys.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SingleOffice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "offices",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    master_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    master_role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recovery_code_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offices", x => x.id);
                    table.ForeignKey(
                        name: "FK_offices_roles_master_role_id",
                        column: x => x.master_role_id,
                        principalSchema: "identity",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offices_users_id_master_user_id",
                        columns: x => new { x.id, x.master_user_id },
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offices_id_master_user_id",
                schema: "identity",
                table: "offices",
                columns: new[] { "id", "master_user_id" });

            migrationBuilder.CreateIndex(
                name: "IX_offices_master_role_id",
                schema: "identity",
                table: "offices",
                column: "master_role_id");

            // Uma instalação tem um escritório só (v1): índice único sobre uma constante.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_offices_single_row ON identity.offices ((true));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "offices",
                schema: "identity");
        }
    }
}
