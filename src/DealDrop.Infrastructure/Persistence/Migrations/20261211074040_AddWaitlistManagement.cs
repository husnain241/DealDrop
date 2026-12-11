using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DealDrop.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWaitlistManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_ledger_movement_type",
                schema: "public",
                table: "stock_ledger");

            migrationBuilder.AlterColumn<string>(
                name: "movement_type",
                schema: "public",
                table: "stock_ledger",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(12)",
                oldMaxLength: 12);

            migrationBuilder.AddColumn<Guid>(
                name: "waitlist_entry_id",
                schema: "public",
                table: "stock_ledger",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_reservations_deal_id_customer_id_id",
                schema: "public",
                table: "reservations",
                columns: new[] { "deal_id", "customer_id", "id" });

            migrationBuilder.CreateTable(
                name: "waitlist_entries",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    deal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    queue_sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    status = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    offered_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    offer_expires_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    claimed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    reason = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_waitlist_entries", x => x.id);
                    table.UniqueConstraint("ak_waitlist_entries_deal_id_id", x => new { x.deal_id, x.id });
                    table.CheckConstraint("ck_waitlist_entries_claim", "(status = 'Claimed' AND reservation_id IS NOT NULL AND claimed_at IS NOT NULL AND\n claimed_at >= offered_at AND claimed_at < offer_expires_at AND claimed_at <= updated_at) OR\n(status <> 'Claimed' AND reservation_id IS NULL AND claimed_at IS NULL)");
                    table.CheckConstraint("ck_waitlist_entries_offer_time", "updated_at >= created_at AND\n((offered_at IS NULL AND offer_expires_at IS NULL) OR\n (offered_at IS NOT NULL AND offer_expires_at IS NOT NULL AND\n  offered_at >= created_at AND offered_at <= updated_at AND offer_expires_at > offered_at))");
                    table.CheckConstraint("ck_waitlist_entries_state", "(status = 'Waiting' AND offered_at IS NULL AND reason IS NULL) OR\n(status = 'Offered' AND offered_at IS NOT NULL AND reason IS NULL) OR\n(status = 'Claimed' AND offered_at IS NOT NULL AND reason IS NULL) OR\n(status = 'Expired' AND offered_at IS NOT NULL AND updated_at >= offer_expires_at AND\n reason IS NOT NULL AND reason IN ('OfferExpired', 'DealEnded')) OR\n(status = 'Cancelled' AND reason IS NOT NULL AND\n reason IN ('CustomerIneligible', 'CustomerLimitReached', 'DealEnded', 'LeftWaitlist', 'OfferDeclined'))");
                    table.ForeignKey(
                        name: "fk_waitlist_entries_customer",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_waitlist_entries_deals",
                        column: x => x.deal_id,
                        principalSchema: "public",
                        principalTable: "deals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_waitlist_entries_reservation_customer_deal",
                        columns: x => new { x.deal_id, x.customer_id, x.reservation_id },
                        principalSchema: "public",
                        principalTable: "reservations",
                        principalColumns: new[] { "deal_id", "customer_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_stock_ledger_waitlist_completion",
                schema: "public",
                table: "stock_ledger",
                column: "waitlist_entry_id",
                unique: true,
                filter: "movement_type IN ('WaitlistRelease', 'WaitlistClaim')");

            migrationBuilder.CreateIndex(
                name: "ux_stock_ledger_waitlist_movement",
                schema: "public",
                table: "stock_ledger",
                columns: new[] { "waitlist_entry_id", "movement_type" },
                unique: true,
                filter: "waitlist_entry_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_ledger_movement_type",
                schema: "public",
                table: "stock_ledger",
                sql: "movement_type IN ('InitialStock', 'Reserve', 'Cancel', 'Expire', 'Confirm', 'Adjustment', 'WaitlistOffer', 'WaitlistRelease', 'WaitlistClaim')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_ledger_waitlist",
                schema: "public",
                table: "stock_ledger",
                sql: "(waitlist_entry_id IS NULL AND movement_type NOT IN ('WaitlistOffer', 'WaitlistRelease', 'WaitlistClaim')) OR\n(waitlist_entry_id IS NOT NULL AND total_delta = 0 AND sold_delta = 0 AND\n ((movement_type = 'WaitlistOffer' AND reservation_id IS NULL AND available_delta = -1 AND held_delta = 1) OR\n  (movement_type = 'WaitlistRelease' AND reservation_id IS NULL AND available_delta = 1 AND held_delta = -1) OR\n  (movement_type = 'WaitlistClaim' AND reservation_id IS NOT NULL AND available_delta = 0 AND held_delta = 0)))");

            migrationBuilder.CreateIndex(
                name: "ix_waitlist_entries_customer_sequence",
                schema: "public",
                table: "waitlist_entries",
                columns: new[] { "customer_id", "queue_sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_waitlist_entries_deal_fifo",
                schema: "public",
                table: "waitlist_entries",
                columns: new[] { "deal_id", "created_at", "queue_sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_waitlist_entries_deal_offered_at",
                schema: "public",
                table: "waitlist_entries",
                columns: new[] { "deal_id", "offered_at" },
                filter: "offered_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_waitlist_entries_offers_expiry",
                schema: "public",
                table: "waitlist_entries",
                columns: new[] { "offer_expires_at", "deal_id" },
                filter: "status = 'Offered'");

            migrationBuilder.CreateIndex(
                name: "ux_waitlist_entries_active_customer_deal",
                schema: "public",
                table: "waitlist_entries",
                columns: new[] { "deal_id", "customer_id" },
                unique: true,
                filter: "status IN ('Waiting', 'Offered')");

            migrationBuilder.CreateIndex(
                name: "ux_waitlist_entries_reservation",
                schema: "public",
                table: "waitlist_entries",
                column: "reservation_id",
                unique: true,
                filter: "reservation_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_stock_ledger_waitlist_entry_deal",
                schema: "public",
                table: "stock_ledger",
                columns: new[] { "deal_id", "waitlist_entry_id" },
                principalSchema: "public",
                principalTable: "waitlist_entries",
                principalColumns: new[] { "deal_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                DO $grant$
                DECLARE
                    runtime_role text := current_setting('dealdrop.runtime_role', true);
                BEGIN
                    IF runtime_role IS NULL OR runtime_role = '' OR runtime_role = current_user
                        OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = runtime_role AND rolcanlogin AND NOT rolsuper) THEN
                        RAISE EXCEPTION 'Set dealdrop.runtime_role to the DealDrop runtime login before running migrations.';
                    END IF;

                    IF NOT has_database_privilege(runtime_role, current_database(), 'CONNECT')
                        OR NOT has_schema_privilege(runtime_role, 'public', 'USAGE')
                        OR has_schema_privilege(runtime_role, 'public', 'CREATE') THEN
                        RAISE EXCEPTION 'The DealDrop runtime login must have CONNECT and schema USAGE without schema CREATE.';
                    END IF;

                    EXECUTE format('GRANT SELECT, INSERT, UPDATE ON TABLE public.waitlist_entries TO %I', runtime_role);
                    EXECUTE format('GRANT USAGE ON SEQUENCE public.waitlist_entries_queue_sequence_seq TO %I', runtime_role);
                END;
                $grant$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$
                BEGIN
                    LOCK TABLE public.waitlist_entries IN ACCESS EXCLUSIVE MODE;
                    IF EXISTS (SELECT 1 FROM public.waitlist_entries) THEN
                        RAISE EXCEPTION 'The waitlist migration cannot be reverted while waitlist history exists.';
                    END IF;
                END;
                $guard$;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_stock_ledger_waitlist_entry_deal",
                schema: "public",
                table: "stock_ledger");

            migrationBuilder.DropTable(
                name: "waitlist_entries",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "ux_stock_ledger_waitlist_completion",
                schema: "public",
                table: "stock_ledger");

            migrationBuilder.DropIndex(
                name: "ux_stock_ledger_waitlist_movement",
                schema: "public",
                table: "stock_ledger");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_ledger_movement_type",
                schema: "public",
                table: "stock_ledger");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_ledger_waitlist",
                schema: "public",
                table: "stock_ledger");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_reservations_deal_id_customer_id_id",
                schema: "public",
                table: "reservations");

            migrationBuilder.DropColumn(
                name: "waitlist_entry_id",
                schema: "public",
                table: "stock_ledger");

            migrationBuilder.AlterColumn<string>(
                name: "movement_type",
                schema: "public",
                table: "stock_ledger",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_ledger_movement_type",
                schema: "public",
                table: "stock_ledger",
                sql: "movement_type IN ('InitialStock', 'Reserve', 'Cancel', 'Expire', 'Confirm', 'Adjustment')");
        }
    }
}
