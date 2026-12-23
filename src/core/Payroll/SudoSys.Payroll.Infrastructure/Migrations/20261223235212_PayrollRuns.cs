using System;
using Microsoft.EntityFrameworkCore.Migrations;

#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

#nullable disable

namespace SudoSys.Payroll.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PayrollRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "runs",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    competence = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    payment_month = table.Column<DateOnly>(type: "date", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_runs", x => x.id);
                    table.UniqueConstraint("AK_runs_office_id_id", x => new { x.office_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "movements",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dependents = table.Column<int>(type: "integer", nullable: false),
                    month_salary = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    month_salary_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    off_payroll = table.Column<bool>(type: "boolean", nullable: false),
                    off_payroll_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movements", x => x.id);
                    table.UniqueConstraint("AK_movements_office_id_id", x => new { x.office_id, x.id });
                    table.CheckConstraint("ck_movements_dependents", "dependents BETWEEN 0 AND 99");
                    table.ForeignKey(
                        name: "FK_movements_runs_office_id_run_id",
                        columns: x => new { x.office_id, x.run_id },
                        principalSchema: "payroll",
                        principalTable: "runs",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "movement_changes",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    before_dependents = table.Column<int>(type: "integer", nullable: true),
                    before_month_salary = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    before_month_salary_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    before_off_payroll = table.Column<bool>(type: "boolean", nullable: true),
                    before_off_payroll_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    after_dependents = table.Column<int>(type: "integer", nullable: false),
                    after_month_salary = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    after_month_salary_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    after_off_payroll = table.Column<bool>(type: "boolean", nullable: false),
                    after_off_payroll_reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movement_changes", x => x.id);
                    table.ForeignKey(
                        name: "FK_movement_changes_movements_office_id_movement_id",
                        columns: x => new { x.office_id, x.movement_id },
                        principalSchema: "payroll",
                        principalTable: "movements",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "movement_entries",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    inss = table.Column<bool>(type: "boolean", nullable: false),
                    irrf = table.Column<bool>(type: "boolean", nullable: false),
                    fgts = table.Column<bool>(type: "boolean", nullable: false),
                    movement_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movement_entries", x => x.id);
                    table.CheckConstraint("ck_movement_entries_amount", "amount > 0");
                    table.ForeignKey(
                        name: "FK_movement_entries_movements_movement_id",
                        column: x => x.movement_id,
                        principalSchema: "payroll",
                        principalTable: "movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "movement_change_entries",
                schema: "payroll",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_id = table.Column<Guid>(type: "uuid", nullable: false),
                    before_change = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    inss = table.Column<bool>(type: "boolean", nullable: false),
                    irrf = table.Column<bool>(type: "boolean", nullable: false),
                    fgts = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_movement_change_entries", x => x.id);
                    table.ForeignKey(
                        name: "FK_movement_change_entries_movement_changes_change_id",
                        column: x => x.change_id,
                        principalSchema: "payroll",
                        principalTable: "movement_changes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_movement_change_entries_change_id",
                schema: "payroll",
                table: "movement_change_entries",
                column: "change_id");

            migrationBuilder.CreateIndex(
                name: "IX_movement_changes_office_id_movement_id",
                schema: "payroll",
                table: "movement_changes",
                columns: new[] { "office_id", "movement_id" });

            migrationBuilder.CreateIndex(
                name: "IX_movement_entries_movement_id",
                schema: "payroll",
                table: "movement_entries",
                column: "movement_id");

            migrationBuilder.CreateIndex(
                name: "ux_movements_run_employment",
                schema: "payroll",
                table: "movements",
                columns: new[] { "office_id", "run_id", "employment_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_runs_scope",
                schema: "payroll",
                table: "runs",
                columns: new[] { "office_id", "company_id", "competence", "kind" },
                unique: true);

            // A trilha do movimento é só de inserção, também para quem escreve direto no banco (PD-019).
            migrationBuilder.Sql("""
                CREATE FUNCTION payroll.reject_history_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'The movement history is append-only.';
                END $$;

                CREATE TRIGGER movement_changes_append_only BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON payroll.movement_changes FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_history_change();
                CREATE TRIGGER movement_change_entries_append_only BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON payroll.movement_change_entries FOR EACH STATEMENT EXECUTE FUNCTION payroll.reject_history_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "movement_change_entries",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "movement_entries",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "movement_changes",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "movements",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "runs",
                schema: "payroll");

            migrationBuilder.Sql("DROP FUNCTION payroll.reject_history_change();");
        }
    }
}
