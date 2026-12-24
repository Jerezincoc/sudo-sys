using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudoSys.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UniqueRoleName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Sobre lower(name), que o modelo do EF não descreve. Antes desta versão só existia o MASTER.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_roles_office_name ON identity.roles (office_id, lower(name));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX identity.ux_roles_office_name;");
        }
    }
}
