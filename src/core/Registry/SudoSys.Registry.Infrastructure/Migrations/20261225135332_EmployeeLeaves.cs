using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

namespace SudoSys.Registry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EmployeeLeaves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_record_changes_record_type",
                schema: "registry",
                table: "record_changes");

            migrationBuilder.AddColumn<int>(
                name: "leave_revision",
                schema: "registry",
                table: "employments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "leaves",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    acquisition_start = table.Column<DateOnly>(type: "date", nullable: true),
                    acquisition_end = table.Column<DateOnly>(type: "date", nullable: true),
                    sold_days = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leaves", x => x.id);
                    table.CheckConstraint("ck_leaves_period", "end_date >= start_date");
                    table.CheckConstraint("ck_leaves_sold_days", "sold_days BETWEEN 0 AND 10");
                    table.CheckConstraint("ck_leaves_vacation", "(reason = '15') = (acquisition_start IS NOT NULL AND acquisition_end IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_leaves_employments_office_id_employment_id",
                        columns: x => new { x.office_id, x.employment_id },
                        principalSchema: "registry",
                        principalTable: "employments",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_record_changes_record_type",
                schema: "registry",
                table: "record_changes",
                sql: "record_type IN ('company', 'person', 'employment', 'leave')");

            migrationBuilder.CreateIndex(
                name: "IX_leaves_office_id_employment_id",
                schema: "registry",
                table: "leaves",
                columns: new[] { "office_id", "employment_id" });

            // A trilha de férias e afastamentos aparece na do empregado.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW registry.history_entries AS
                SELECT c.id, c.office_id, 'record' AS source, c.record_type::text AS record_type, c.record_id, c.company_id,
                       CASE c.record_type
                           WHEN 'employment' THEN c.record_id
                           WHEN 'leave' THEN (SELECT l.employment_id FROM registry.leaves l WHERE l.id = c.record_id)
                       END AS employment_id,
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
            // Voltar perde férias e afastamentos (OD-006: fazer backup antes).
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW registry.history_entries AS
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

            migrationBuilder.DropTable(
                name: "leaves",
                schema: "registry");

            migrationBuilder.DropCheckConstraint(
                name: "ck_record_changes_record_type",
                schema: "registry",
                table: "record_changes");

            migrationBuilder.DropColumn(
                name: "leave_revision",
                schema: "registry",
                table: "employments");

            // NOT VALID: a trilha é só de inserção e as linhas de afastamento continuam nela.
            migrationBuilder.Sql("""
                ALTER TABLE registry.record_changes ADD CONSTRAINT ck_record_changes_record_type
                    CHECK (record_type IN ('company', 'person', 'employment')) NOT VALID;
                """);
        }
    }
}
