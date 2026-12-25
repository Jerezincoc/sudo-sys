using System;
using Microsoft.EntityFrameworkCore.Migrations;

#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

#nullable disable

namespace SudoSys.Payroll.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Rubrics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rubrics",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rubrics", x => x.id);
                    table.UniqueConstraint("AK_rubrics_office_id_id", x => new { x.office_id, x.id });
                    table.CheckConstraint("ck_rubrics_code", "code BETWEEN 1 AND 999999");
                });

            migrationBuilder.CreateTable(
                name: "rubric_versions",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rubric_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    input = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    @class = table.Column<string>(name: "class", type: "character varying(30)", maxLength: 30, nullable: false),
                    nature = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    factor = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false),
                    formula = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    grammar_version = table.Column<int>(type: "integer", nullable: false),
                    inss = table.Column<bool>(type: "boolean", nullable: false),
                    irrf = table.Column<bool>(type: "boolean", nullable: false),
                    fgts = table.Column<bool>(type: "boolean", nullable: false),
                    vacation_average = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rubric_versions", x => x.id);
                    table.ForeignKey(
                        name: "FK_rubric_versions_rubrics_office_id_rubric_id",
                        columns: x => new { x.office_id, x.rubric_id },
                        principalSchema: "payroll",
                        principalTable: "rubrics",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_rubric_versions_office_id_rubric_id_revision",
                schema: "payroll",
                table: "rubric_versions",
                columns: new[] { "office_id", "rubric_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rubrics_office_id_code",
                schema: "payroll",
                table: "rubrics",
                columns: new[] { "office_id", "code" },
                unique: true);

            // Definição usada não se reescreve, nem por quem acessa o banco direto (PD-005).
            migrationBuilder.Sql("""
                CREATE FUNCTION payroll.reject_rubric_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Rubric definitions are append-only.';
                END $$;

                CREATE TRIGGER rubrics_append_only BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON payroll.rubrics FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_rubric_change();
                CREATE TRIGGER rubric_versions_append_only BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON payroll.rubric_versions FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_rubric_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rubric_versions",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "rubrics",
                schema: "payroll");

            migrationBuilder.Sql("DROP FUNCTION payroll.reject_rubric_change();");
        }
    }
}
