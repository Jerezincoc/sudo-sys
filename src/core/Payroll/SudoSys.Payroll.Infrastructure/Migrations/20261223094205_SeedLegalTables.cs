using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SudoSys.Payroll.Infrastructure.Migrations
{
    /// <summary>
    /// Primeira carga das tabelas legais. Fontes citadas na própria linha; valores conferidos só por resumo de
    /// página (docs/proposals/PROP-004-calculo-mensal.md), por isso <c>officially_verified = false</c>.
    /// Correção ou vigência nova entra em outra migration: esta não se reescreve (OD-022).
    /// </summary>
    public partial class SeedLegalTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            INSERT INTO payroll.inss_tables (effective_from, source, officially_verified) VALUES
                ('2025-01-01', 'Portaria Interministerial MPS/MF nº 6, de 10/1/2025', false),
                ('2026-01-01', 'Portaria Interministerial MPS/MF nº 13, de 9/1/2026', false);

            INSERT INTO payroll.inss_bands (effective_from, up_to, rate) VALUES
                ('2025-01-01', 1518.00, 0.075), ('2025-01-01', 2793.88, 0.09),
                ('2025-01-01', 4190.83, 0.12), ('2025-01-01', 8157.41, 0.14),
                ('2026-01-01', 1621.00, 0.075), ('2026-01-01', 2902.84, 0.09),
                ('2026-01-01', 4354.27, 0.12), ('2026-01-01', 8475.55, 0.14);

            INSERT INTO payroll.irrf_tables (
                effective_from, source, officially_verified, dependent_deduction, simplified_discount,
                withholding_waiver_limit, reduction_full_up_to, reduction_max, reduction_phase_out_up_to,
                reduction_intercept, reduction_slope)
            VALUES
                ('2025-05-01', 'Lei nº 15.191/2025', false, 189.59, 607.20, 10.00, NULL, NULL, NULL, NULL, NULL),
                ('2026-01-01', 'Leis nº 15.191/2025 e 15.270/2025', false, 189.59, 607.20, 10.00,
                    5000.00, 312.89, 7350.00, 978.62, 0.133145);

            INSERT INTO payroll.irrf_bands (effective_from, position, up_to, rate, deduction)
            SELECT vigencia.effective_from, faixa.position, faixa.up_to, faixa.rate, faixa.deduction
            FROM (VALUES (DATE '2025-05-01'), (DATE '2026-01-01')) AS vigencia (effective_from)
            CROSS JOIN (VALUES
                (1, 2428.80, 0, 0),
                (2, 2826.65, 0.075, 182.16),
                (3, 3751.05, 0.15, 394.16),
                (4, 4664.68, 0.225, 675.49),
                (5, NULL, 0.275, 908.73)) AS faixa (position, up_to, rate, deduction);

            INSERT INTO payroll.fgts_tables (effective_from, source, officially_verified, rate) VALUES
                ('1990-05-01', 'Lei nº 8.036/1990, art. 15', false, 0.08);
            """);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            DELETE FROM payroll.inss_tables WHERE effective_from IN ('2025-01-01', '2026-01-01');
            DELETE FROM payroll.irrf_tables WHERE effective_from IN ('2025-05-01', '2026-01-01');
            DELETE FROM payroll.fgts_tables WHERE effective_from = '1990-05-01';
            """);
    }
}
