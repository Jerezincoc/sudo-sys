using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudoSys.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UserAdministrationAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "details",
                schema: "identity",
                table: "access_events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "role_id",
                schema: "identity",
                table: "access_events",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "details",
                schema: "identity",
                table: "access_events");

            migrationBuilder.DropColumn(
                name: "role_id",
                schema: "identity",
                table: "access_events");
        }
    }
}
