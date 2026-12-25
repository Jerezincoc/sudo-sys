using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // arrays constantes no código gerado pelo EF

namespace SudoSys.Registry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Termination : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "termination_date",
                schema: "registry",
                table: "employments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "termination_reason",
                schema: "registry",
                table: "employments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "termination_changes",
                schema: "registry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    office_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date_before = table.Column<DateOnly>(type: "date", nullable: true),
                    date_after = table.Column<DateOnly>(type: "date", nullable: true),
                    reason_before = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reason_after = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_termination_changes", x => x.id);
                    table.ForeignKey(
                        name: "FK_termination_changes_employments_office_id_employment_id",
                        columns: x => new { x.office_id, x.employment_id },
                        principalSchema: "registry",
                        principalTable: "employments",
                        principalColumns: new[] { "office_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_employments_termination",
                schema: "registry",
                table: "employments",
                sql: "(termination_date IS NULL) = (termination_reason IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_employments_termination_date",
                schema: "registry",
                table: "employments",
                sql: "termination_date >= admission_date");

            migrationBuilder.CreateIndex(
                name: "IX_termination_changes_office_id_employment_id",
                schema: "registry",
                table: "termination_changes",
                columns: new[] { "office_id", "employment_id" });

            // A trilha do desligamento só aceita inserção (PD-019).
            migrationBuilder.Sql("""
                CREATE FUNCTION registry.refuse_termination_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'registry.termination_changes is append-only' USING ERRCODE = 'restrict_violation';
                END $$;
                CREATE TRIGGER tr_termination_changes_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON registry.termination_changes
                    FOR EACH STATEMENT EXECUTE FUNCTION registry.refuse_termination_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Voltar perde os desligamentos e a trilha deles (OD-006: fazer backup antes).
            migrationBuilder.DropTable(
                name: "termination_changes",
                schema: "registry");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employments_termination",
                schema: "registry",
                table: "employments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employments_termination_date",
                schema: "registry",
                table: "employments");

            migrationBuilder.DropColumn(
                name: "termination_date",
                schema: "registry",
                table: "employments");

            migrationBuilder.DropColumn(
                name: "termination_reason",
                schema: "registry",
                table: "employments");

            migrationBuilder.Sql("DROP FUNCTION registry.refuse_termination_change();");
        }
    }
}
