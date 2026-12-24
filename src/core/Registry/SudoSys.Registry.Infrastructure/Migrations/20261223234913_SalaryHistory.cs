using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

namespace SudoSys.Registry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SalaryHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "salary_revision",
                schema: "registry",
                table: "employments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_employments_office_id_id",
                schema: "registry",
                table: "employments",
                columns: new[] { "office_id", "id" });

            migrationBuilder.CreateTable(
                name: "salary_records",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    base_salary = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    job_title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salary_records", x => x.id);
                    table.UniqueConstraint("AK_salary_records_office_id_id", x => new { x.office_id, x.id });
                    table.CheckConstraint("ck_salary_records_base_salary", "base_salary > 0");
                    table.CheckConstraint("ck_salary_records_month", "EXTRACT(DAY FROM effective_from) = 1");
                    table.ForeignKey(
                        name: "FK_salary_records_employments_office_id_employment_id",
                        columns: x => new { x.office_id, x.employment_id },
                        principalSchema: "registry",
                        principalTable: "employments",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "salary_corrections",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    salary_record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from_before = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_from_after = table.Column<DateOnly>(type: "date", nullable: false),
                    base_salary_before = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    base_salary_after = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    job_title_before = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    job_title_after = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    reason_before = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reason_after = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salary_corrections", x => x.id);
                    table.ForeignKey(
                        name: "FK_salary_corrections_employments_office_id_employment_id",
                        columns: x => new { x.office_id, x.employment_id },
                        principalSchema: "registry",
                        principalTable: "employments",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_salary_corrections_salary_records_office_id_salary_record_id",
                        columns: x => new { x.office_id, x.salary_record_id },
                        principalSchema: "registry",
                        principalTable: "salary_records",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_salary_corrections_office_id_employment_id",
                schema: "registry",
                table: "salary_corrections",
                columns: new[] { "office_id", "employment_id" });

            migrationBuilder.CreateIndex(
                name: "IX_salary_corrections_office_id_salary_record_id",
                schema: "registry",
                table: "salary_corrections",
                columns: new[] { "office_id", "salary_record_id" });

            migrationBuilder.CreateIndex(
                name: "ux_salary_records_office_employment_month",
                schema: "registry",
                table: "salary_records",
                columns: new[] { "office_id", "employment_id", "effective_from" },
                unique: true);

            // Um registro por vínculo existente, na competência da admissão; sem autor, porque não se sabe quem digitou.
            migrationBuilder.Sql("""
                INSERT INTO registry.salary_records
                    (id, office_id, employment_id, effective_from, base_salary, job_title, reason, created_by, created_at)
                SELECT gen_random_uuid(), office_id, id,
                    make_date(extract(year FROM admission_date)::int, extract(month FROM admission_date)::int, 1),
                    base_salary, job_title, 'Valor que já estava no cadastro antes do histórico salarial.', NULL, now()
                FROM registry.employments;
                """);

            // A trilha de correções só aceita inserção, mesmo para quem acessa o banco pela aplicação (PD-019).
            migrationBuilder.Sql("""
                CREATE FUNCTION registry.refuse_salary_correction_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'registry.salary_corrections is append-only' USING ERRCODE = 'restrict_violation';
                END $$;
                CREATE TRIGGER tr_salary_corrections_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON registry.salary_corrections
                    FOR EACH STATEMENT EXECUTE FUNCTION registry.refuse_salary_correction_change();
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_employments_base_salary",
                schema: "registry",
                table: "employments");

            migrationBuilder.DropColumn(
                name: "base_salary",
                schema: "registry",
                table: "employments");

            migrationBuilder.DropColumn(
                name: "job_title",
                schema: "registry",
                table: "employments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // As colunas voltam com o valor vigente hoje; o histórico e a trilha são perdidos.
            migrationBuilder.AddColumn<decimal>(
                name: "base_salary",
                schema: "registry",
                table: "employments",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "job_title",
                schema: "registry",
                table: "employments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""
                UPDATE registry.employments e SET base_salary = r.base_salary, job_title = r.job_title
                FROM (
                    SELECT DISTINCT ON (employment_id) employment_id, base_salary, job_title
                    FROM registry.salary_records
                    ORDER BY employment_id, effective_from > (now() AT TIME ZONE 'America/Sao_Paulo')::date,
                        CASE WHEN effective_from <= (now() AT TIME ZONE 'America/Sao_Paulo')::date THEN (now() AT TIME ZONE 'America/Sao_Paulo')::date - effective_from
                             ELSE effective_from - (now() AT TIME ZONE 'America/Sao_Paulo')::date END
                ) r
                WHERE r.employment_id = e.id;
                """);

            migrationBuilder.DropTable(
                name: "salary_corrections",
                schema: "registry");

            migrationBuilder.DropTable(
                name: "salary_records",
                schema: "registry");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_employments_office_id_id",
                schema: "registry",
                table: "employments");

            migrationBuilder.DropColumn(
                name: "salary_revision",
                schema: "registry",
                table: "employments");

            migrationBuilder.AddCheckConstraint(
                name: "ck_employments_base_salary",
                schema: "registry",
                table: "employments",
                sql: "base_salary > 0");

            migrationBuilder.Sql("DROP FUNCTION registry.refuse_salary_correction_change();");
        }
    }
}
