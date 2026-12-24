using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

namespace SudoSys.Registry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RecordHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "record_changes",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    record_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: true),
                    operation = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    field = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    value_before = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    value_after = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_record_changes", x => x.id);
                    table.CheckConstraint("ck_record_changes_operation", "operation IN ('created', 'updated') AND (operation = 'created') = (value_before IS NULL)");
                    table.CheckConstraint("ck_record_changes_record_type", "record_type IN ('company', 'person', 'employment')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_record_changes_office_id_company_id",
                schema: "registry",
                table: "record_changes",
                columns: new[] { "office_id", "company_id" });

            migrationBuilder.CreateIndex(
                name: "IX_record_changes_office_id_record_type_record_id",
                schema: "registry",
                table: "record_changes",
                columns: new[] { "office_id", "record_type", "record_id" });

            // Só inserção (PD-019); e uma visão única, por campo, que junta as trilhas já existentes sem copiá-las.
            migrationBuilder.Sql("""
                CREATE FUNCTION registry.refuse_record_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'registry.record_changes is append-only' USING ERRCODE = 'restrict_violation';
                END $$;
                CREATE TRIGGER tr_record_changes_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON registry.record_changes
                    FOR EACH STATEMENT EXECUTE FUNCTION registry.refuse_record_change();

                CREATE VIEW registry.history_entries AS
                SELECT c.id, c.office_id, 'record' AS source, c.record_type::text AS record_type, c.record_id, c.company_id,
                       CASE WHEN c.record_type = 'employment' THEN c.record_id END AS employment_id,
                       c.operation::text AS operation, c.field::text AS field,
                       c.value_before::text AS value_before, c.value_after::text AS value_after,
                       c.changed_by, c.changed_at
                FROM registry.record_changes c
                UNION ALL
                SELECT s.id, s.office_id, 'salary_correction', 'salary', s.salary_record_id, e.company_id,
                       s.employment_id, 'updated', f.field, f.value_before, f.value_after, s.changed_by, s.changed_at
                FROM registry.salary_corrections s
                JOIN registry.employments e ON e.office_id = s.office_id AND e.id = s.employment_id
                CROSS JOIN LATERAL (VALUES
                    ('effectiveFrom', to_char(s.effective_from_before, 'MM/YYYY'), to_char(s.effective_from_after, 'MM/YYYY')),
                    ('baseSalary', s.base_salary_before::text, s.base_salary_after::text),
                    ('jobTitle', s.job_title_before::text, s.job_title_after::text),
                    ('reason', s.reason_before::text, s.reason_after::text)
                ) AS f(field, value_before, value_after)
                WHERE f.value_before IS DISTINCT FROM f.value_after
                UNION ALL
                SELECT t.id, t.office_id, 'termination', 'termination', t.employment_id, e.company_id,
                       t.employment_id, 'updated', f.field, f.value_before, f.value_after, t.changed_by, t.changed_at
                FROM registry.termination_changes t
                JOIN registry.employments e ON e.office_id = t.office_id AND e.id = t.employment_id
                CROSS JOIN LATERAL (VALUES
                    ('terminationDate', to_char(t.date_before, 'YYYY-MM-DD'), to_char(t.date_after, 'YYYY-MM-DD')),
                    ('terminationReason', t.reason_before::text, t.reason_after::text)
                ) AS f(field, value_before, value_after)
                WHERE f.value_before IS DISTINCT FROM f.value_after;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Voltar perde a trilha do cadastro (OD-006: fazer backup antes).
            migrationBuilder.Sql("DROP VIEW registry.history_entries;");

            migrationBuilder.DropTable(
                name: "record_changes",
                schema: "registry");

            migrationBuilder.Sql("DROP FUNCTION registry.refuse_record_change();");
        }
    }
}
