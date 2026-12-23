using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudoSys.Payroll.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialPayroll : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "payroll");

            migrationBuilder.CreateTable(
                name: "fgts_tables",
                schema: "payroll",
                columns: table => new
                {
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,6)", precision: 7, scale: 6, nullable: false),
                    source = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    officially_verified = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fgts_tables", x => x.effective_from);
                    table.CheckConstraint("ck_fgts_tables_first_day", "EXTRACT(DAY FROM effective_from) = 1");
                });

            migrationBuilder.CreateTable(
                name: "inss_tables",
                schema: "payroll",
                columns: table => new
                {
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    source = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    officially_verified = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inss_tables", x => x.effective_from);
                    table.CheckConstraint("ck_inss_tables_first_day", "EXTRACT(DAY FROM effective_from) = 1");
                });

            migrationBuilder.CreateTable(
                name: "irrf_tables",
                schema: "payroll",
                columns: table => new
                {
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    dependent_deduction = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    simplified_discount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    withholding_waiver_limit = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    reduction_full_up_to = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    reduction_max = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    reduction_phase_out_up_to = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    reduction_intercept = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    reduction_slope = table.Column<decimal>(type: "numeric(10,8)", precision: 10, scale: 8, nullable: true),
                    source = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    officially_verified = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_irrf_tables", x => x.effective_from);
                    table.CheckConstraint("ck_irrf_tables_first_day", "EXTRACT(DAY FROM effective_from) = 1");
                    table.CheckConstraint("ck_irrf_tables_reduction", "num_nulls(reduction_full_up_to, reduction_max, reduction_phase_out_up_to, reduction_intercept, reduction_slope) IN (0, 5)");
                });

            migrationBuilder.CreateTable(
                name: "inss_bands",
                schema: "payroll",
                columns: table => new
                {
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    up_to = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,6)", precision: 7, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inss_bands", x => new { x.effective_from, x.up_to });
                    table.ForeignKey(
                        name: "FK_inss_bands_inss_tables_effective_from",
                        column: x => x.effective_from,
                        principalSchema: "payroll",
                        principalTable: "inss_tables",
                        principalColumn: "effective_from",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "irrf_bands",
                schema: "payroll",
                columns: table => new
                {
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    up_to = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    rate = table.Column<decimal>(type: "numeric(7,6)", precision: 7, scale: 6, nullable: false),
                    deduction = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_irrf_bands", x => new { x.effective_from, x.position });
                    table.ForeignKey(
                        name: "FK_irrf_bands_irrf_tables_effective_from",
                        column: x => x.effective_from,
                        principalSchema: "payroll",
                        principalTable: "irrf_tables",
                        principalColumn: "effective_from",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fgts_tables",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "inss_bands",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "irrf_bands",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "inss_tables",
                schema: "payroll");

            migrationBuilder.DropTable(
                name: "irrf_tables",
                schema: "payroll");
        }
    }
}
