using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudoSys.Identity.Infrastructure.Migrations
{
    /// <summary>Um role_id sem perfil correspondente faz a migration falhar: o dado precisa ser corrigido antes.</summary>
    public partial class UserRoleForeignKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_users_role_id",
                schema: "identity",
                table: "users",
                column: "role_id");

            migrationBuilder.AddForeignKey(
                name: "FK_users_roles_role_id",
                schema: "identity",
                table: "users",
                column: "role_id",
                principalSchema: "identity",
                principalTable: "roles",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_users_roles_role_id",
                schema: "identity",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_users_role_id",
                schema: "identity",
                table: "users");
        }
    }
}
