using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DealDrop.PaymentMock.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPaymentMockSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "public");

            migrationBuilder.CreateTable(
                name: "charges",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    reservation_reference = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    card_last_four = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    scenario = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    resolved_outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    request_fingerprint = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolve_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_charges", x => x.id);
                    table.CheckConstraint("ck_charges_amount_positive", "amount > 0 AND amount <> 'NaN'::numeric");
                    table.CheckConstraint("ck_charges_card_last_four", "card_last_four ~ '^[0-9]{4}$'");
                    table.CheckConstraint("ck_charges_currency", "currency ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_charges_resolved_outcome", "resolved_outcome IN ('Approved', 'Declined')");
                    table.CheckConstraint("ck_charges_status", "status IN ('Pending', 'Approved', 'Declined')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_charges_pending_resolve_at",
                schema: "public",
                table: "charges",
                column: "resolve_at",
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ux_charges_idempotency_key",
                schema: "public",
                table: "charges",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.Sql("""
                DO $grant$
                DECLARE
                    runtime_role text := current_setting('dealdrop.runtime_role', true);
                BEGIN
                    IF runtime_role IS NULL OR runtime_role = '' OR runtime_role = current_user
                        OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = runtime_role AND rolcanlogin AND NOT rolsuper) THEN
                        RAISE EXCEPTION 'Set dealdrop.runtime_role to an existing, separate PaymentMock runtime login.';
                    END IF;

                    IF NOT has_database_privilege(runtime_role, current_database(), 'CONNECT')
                        OR NOT has_schema_privilege(runtime_role, 'public', 'USAGE')
                        OR has_schema_privilege(runtime_role, 'public', 'CREATE') THEN
                        RAISE EXCEPTION 'The PaymentMock runtime login must have database CONNECT and schema USAGE without CREATE.';
                    END IF;

                    EXECUTE format('GRANT SELECT, INSERT, UPDATE ON TABLE public.charges TO %I', runtime_role);
                END;
                $grant$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "charges",
                schema: "public");
        }
    }
}
