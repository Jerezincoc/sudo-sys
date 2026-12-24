using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

#nullable disable

namespace SudoSys.Payroll.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PayrollCalculation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "jobs",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    selection_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    previous_state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    calculated = table.Column<int>(type: "integer", nullable: false),
                    unchanged = table.Column<int>(type: "integer", nullable: false),
                    blocked = table.Column<int>(type: "integer", nullable: false),
                    off_payroll = table.Column<int>(type: "integer", nullable: false),
                    error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jobs", x => x.id);
                    table.UniqueConstraint("AK_jobs_office_id_id", x => new { x.office_id, x.id });
                    table.ForeignKey(
                        name: "FK_jobs_runs_office_id_run_id",
                        columns: x => new { x.office_id, x.run_id },
                        principalSchema: "payroll",
                        principalTable: "runs",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "calculations",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    salary = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    month_salary_informed = table.Column<bool>(type: "boolean", nullable: false),
                    dependents = table.Column<int>(type: "integer", nullable: false),
                    payment_month = table.Column<DateOnly>(type: "date", nullable: false),
                    admission_date = table.Column<DateOnly>(type: "date", nullable: false),
                    rounding_decimals = table.Column<int>(type: "integer", nullable: false),
                    rounding_mode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    engine_version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    used_simplified_discount = table.Column<bool>(type: "boolean", nullable: false),
                    earnings = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    deductions = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    inss = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    irrf = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    net = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    fgts = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    inss_base = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    irrf_base = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    fgts_base = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    inss_table_from = table.Column<DateOnly>(type: "date", nullable: false),
                    inss_table_source = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    irrf_table_from = table.Column<DateOnly>(type: "date", nullable: false),
                    irrf_table_source = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    fgts_table_from = table.Column<DateOnly>(type: "date", nullable: false),
                    fgts_table_source = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    replaced_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_calculations", x => x.id);
                    table.UniqueConstraint("AK_calculations_office_id_id", x => new { x.office_id, x.id });
                    table.ForeignKey(
                        name: "FK_calculations_jobs_office_id_job_id",
                        columns: x => new { x.office_id, x.job_id },
                        principalSchema: "payroll",
                        principalTable: "jobs",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_calculations_runs_office_id_run_id",
                        columns: x => new { x.office_id, x.run_id },
                        principalSchema: "payroll",
                        principalTable: "runs",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "calculation_lines",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    calculation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    inss = table.Column<bool>(type: "boolean", nullable: true),
                    irrf = table.Column<bool>(type: "boolean", nullable: true),
                    fgts = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_calculation_lines", x => x.id);
                    table.ForeignKey(
                        name: "FK_calculation_lines_calculations_calculation_id",
                        column: x => x.calculation_id,
                        principalSchema: "payroll",
                        principalTable: "calculations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "calculation_steps",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    calculation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    tax = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    @base = table.Column<decimal>(name: "base", type: "numeric", nullable: false),
                    rate = table.Column<decimal>(type: "numeric", nullable: true),
                    value = table.Column<decimal>(type: "numeric", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_calculation_steps", x => x.id);
                    table.ForeignKey(
                        name: "FK_calculation_steps_calculations_calculation_id",
                        column: x => x.calculation_id,
                        principalSchema: "payroll",
                        principalTable: "calculations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "checks",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    calculation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    @checked = table.Column<bool>(name: "checked", type: "boolean", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checks", x => x.id);
                    table.ForeignKey(
                        name: "FK_checks_calculations_office_id_calculation_id",
                        columns: x => new { x.office_id, x.calculation_id },
                        principalSchema: "payroll",
                        principalTable: "calculations",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_calculation_lines_calculation_id",
                schema: "payroll",
                table: "calculation_lines",
                column: "calculation_id");

            migrationBuilder.CreateIndex(
                name: "IX_calculation_steps_calculation_id",
                schema: "payroll",
                table: "calculation_steps",
                column: "calculation_id");

            migrationBuilder.CreateIndex(
                name: "IX_calculations_office_id_job_id",
                schema: "payroll",
                table: "calculations",
                columns: new[] { "office_id", "job_id" });

            migrationBuilder.CreateIndex(
                name: "ux_calculations_current",
                schema: "payroll",
                table: "calculations",
                columns: new[] { "office_id", "run_id", "employment_id" },
                unique: true,
                filter: "replaced_at_utc IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_checks_office_id_calculation_id",
                schema: "payroll",
                table: "checks",
                columns: new[] { "office_id", "calculation_id" });

            migrationBuilder.CreateIndex(
                name: "ux_jobs_key",
                schema: "payroll",
                table: "jobs",
                columns: new[] { "office_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_jobs_running",
                schema: "payroll",
                table: "jobs",
                columns: new[] { "office_id", "run_id" },
                unique: true,
                filter: "status = 'Running'");

            // Resultado, memória e conferência não se reescrevem, nem por quem grava direto no banco (PD-019).
            // O único update aceito num resultado é marcá-lo como substituído, uma vez.
            migrationBuilder.Sql("""
                CREATE FUNCTION payroll.reject_calculation_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Calculation results and checks are append-only.';
                END $$;

                CREATE FUNCTION payroll.allow_only_replacement() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.replaced_at_utc IS NOT NULL OR NEW.replaced_at_utc IS NULL
                        OR to_jsonb(OLD) - 'replaced_at_utc' <> to_jsonb(NEW) - 'replaced_at_utc' THEN
                        RAISE EXCEPTION 'A calculation can only be marked as replaced.';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE TRIGGER calculations_only_replacement BEFORE UPDATE
                    ON payroll.calculations FOR EACH ROW EXECUTE FUNCTION payroll.allow_only_replacement();
                CREATE TRIGGER calculations_append_only BEFORE DELETE OR TRUNCATE
                    ON payroll.calculations FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_calculation_change();
                CREATE TRIGGER calculation_lines_append_only BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON payroll.calculation_lines FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_calculation_change();
                CREATE TRIGGER calculation_steps_append_only BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON payroll.calculation_steps FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_calculation_change();
                CREATE TRIGGER checks_append_only BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON payroll.checks FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_calculation_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "calculation_lines",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "calculation_steps",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "checks",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "calculations",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "jobs",
                schema: "payroll");

            migrationBuilder.Sql("""
                DROP FUNCTION payroll.reject_calculation_change();
                DROP FUNCTION payroll.allow_only_replacement();
                """);
        }
    }
}
