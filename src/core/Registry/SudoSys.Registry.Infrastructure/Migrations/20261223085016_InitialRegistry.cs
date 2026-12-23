using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

namespace SudoSys.Registry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialRegistry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "registry");

            migrationBuilder.CreateTable(
                name: "companies",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    legal_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    cnpj = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_companies", x => x.id);
                    table.UniqueConstraint("AK_companies_office_id_id", x => new { x.office_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "people",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    cpf = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_people", x => x.id);
                    table.UniqueConstraint("AK_people_office_id_id", x => new { x.office_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "employments",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    person_id = table.Column<Guid>(type: "uuid", nullable: false),
                    admission_date = table.Column<DateOnly>(type: "date", nullable: false),
                    base_salary = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    job_title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employments", x => x.id);
                    table.CheckConstraint("ck_employments_base_salary", "base_salary > 0");
                    table.ForeignKey(
                        name: "FK_employments_companies_office_id_company_id",
                        columns: x => new { x.office_id, x.company_id },
                        principalSchema: "registry",
                        principalTable: "companies",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employments_people_office_id_person_id",
                        columns: x => new { x.office_id, x.person_id },
                        principalSchema: "registry",
                        principalTable: "people",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_companies_office_cnpj",
                schema: "registry",
                table: "companies",
                columns: new[] { "office_id", "cnpj" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_employments_office_id_person_id",
                schema: "registry",
                table: "employments",
                columns: new[] { "office_id", "person_id" });

            migrationBuilder.CreateIndex(
                name: "ux_employments_office_company_person_admission",
                schema: "registry",
                table: "employments",
                columns: new[] { "office_id", "company_id", "person_id", "admission_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_people_office_cpf",
                schema: "registry",
                table: "people",
                columns: new[] { "office_id", "cpf" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "employments",
                schema: "registry");

            migrationBuilder.DropTable(
                name: "companies",
                schema: "registry");

            migrationBuilder.DropTable(
                name: "people",
                schema: "registry");
        }
    }
}
