using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DealDrop.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialDealDropSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "public");

            migrationBuilder.CreateTable(
                name: "roles",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    concurrency_stamp = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_roles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_name = table.Column<string>(type: "text", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    deactivated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    normalized_user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    email_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    security_stamp = table.Column<string>(type: "text", nullable: true),
                    concurrency_stamp = table.Column<string>(type: "text", nullable: true),
                    phone_number = table.Column<string>(type: "text", nullable: true),
                    phone_number_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                    two_factor_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    lockout_end = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    lockout_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    access_failed_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "role_claims",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    claim_type = table.Column<string>(type: "text", nullable: true),
                    claim_value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_role_claims", x => x.id);
                    table.ForeignKey(
                        name: "fk_role_claims_roles",
                        column: x => x.role_id,
                        principalSchema: "public",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deals",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    image_url = table.Column<string>(type: "text", nullable: false),
                    original_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    deal_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    go_live_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    customer_limit = table.Column<int>(type: "integer", nullable: false),
                    hold_duration_seconds = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deals", x => x.id);
                    table.CheckConstraint("ck_deals_currency", "currency COLLATE \"C\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_deals_limits", "customer_limit > 0 AND hold_duration_seconds > 0");
                    table.CheckConstraint("ck_deals_period", "end_at > go_live_at");
                    table.CheckConstraint("ck_deals_prices", "deal_price > 0 AND deal_price < original_price AND original_price <> 'NaN'::numeric");
                    table.CheckConstraint("ck_deals_status", "status IN ('Draft', 'Scheduled', 'Live', 'SoldOut', 'Ended')");
                    table.ForeignKey(
                        name: "fk_deals_creator",
                        column: x => x.created_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_token_hash = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sessions", x => x.id);
                    table.CheckConstraint("ck_sessions_expiry", "expires_at > created_at");
                    table.ForeignKey(
                        name: "fk_sessions_users",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_claims",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    claim_type = table.Column<string>(type: "text", nullable: true),
                    claim_value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_claims", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_claims_users",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_logins",
                schema: "public",
                columns: table => new
                {
                    login_provider = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    provider_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    provider_display_name = table.Column<string>(type: "text", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_logins", x => new { x.login_provider, x.provider_key });
                    table.ForeignKey(
                        name: "fk_user_logins_users",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_roles",
                schema: "public",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_roles", x => new { x.user_id, x.role_id });
                    table.ForeignKey(
                        name: "fk_user_roles_roles",
                        column: x => x.role_id,
                        principalSchema: "public",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_user_roles_users",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_tokens",
                schema: "public",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    login_provider = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_tokens", x => new { x.user_id, x.login_provider, x.name });
                    table.ForeignKey(
                        name: "fk_user_tokens_users",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "deal_inventory",
                schema: "public",
                columns: table => new
                {
                    deal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    total_stock = table.Column<int>(type: "integer", nullable: false),
                    available_stock = table.Column<int>(type: "integer", nullable: false),
                    held_stock = table.Column<int>(type: "integer", nullable: false),
                    sold_stock = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deal_inventory", x => x.deal_id);
                    table.CheckConstraint("ck_deal_inventory_balance", "total_stock = available_stock::bigint + held_stock + sold_stock");
                    table.CheckConstraint("ck_deal_inventory_nonnegative", "total_stock >= 0 AND available_stock >= 0 AND held_stock >= 0 AND sold_stock >= 0");
                    table.ForeignKey(
                        name: "fk_deal_inventory_deals",
                        column: x => x.deal_id,
                        principalSchema: "public",
                        principalTable: "deals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservations",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    deal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    expired_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservations", x => x.id);
                    table.UniqueConstraint("ak_reservations_deal_id_id", x => new { x.deal_id, x.id });
                    table.CheckConstraint("ck_reservations_currency", "currency COLLATE \"C\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_reservations_expiry", "expires_at > created_at");
                    table.CheckConstraint("ck_reservations_quantity", "quantity > 0");
                    table.CheckConstraint("ck_reservations_status", "status IN ('Held', 'PaymentPending', 'Confirmed', 'Cancelled', 'Expired')");
                    table.CheckConstraint("ck_reservations_total", "quantity * unit_price <= 9999999999999999.99");
                    table.CheckConstraint("ck_reservations_unit_price", "unit_price > 0 AND unit_price <> 'NaN'::numeric");
                    table.ForeignKey(
                        name: "fk_reservations_customer",
                        column: x => x.customer_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservations_deals",
                        column: x => x.deal_id,
                        principalSchema: "public",
                        principalTable: "deals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_attempts",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_key = table.Column<string>(type: "varchar", nullable: false),
                    provider_charge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    card_last_four = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    mock_scenario = table.Column<string>(type: "varchar", nullable: false),
                    failure_reason = table.Column<string>(type: "text", nullable: true),
                    reconciliation_attempts = table.Column<int>(type: "integer", nullable: false),
                    next_reconciliation_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_attempts", x => x.id);
                    table.UniqueConstraint("ak_payment_attempts_reservation_id_id", x => new { x.reservation_id, x.id });
                    table.CheckConstraint("ck_payment_attempts_amount", "amount > 0 AND amount <> 'NaN'::numeric");
                    table.CheckConstraint("ck_payment_attempts_card_last_four", "card_last_four COLLATE \"C\" ~ '^[0-9]{4}$'");
                    table.CheckConstraint("ck_payment_attempts_currency", "currency COLLATE \"C\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_payment_attempts_reconciliation", "reconciliation_attempts >= 0 AND (status <> 'Pending' OR next_reconciliation_at IS NOT NULL)");
                    table.CheckConstraint("ck_payment_attempts_status", "status IN ('Pending', 'Approved', 'Declined')");
                    table.ForeignKey(
                        name: "fk_payment_attempts_reservations",
                        column: x => x.reservation_id,
                        principalSchema: "public",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reservation_status_history",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    new_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_type = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservation_status_history", x => x.id);
                    table.CheckConstraint("ck_reservation_status_history_actor", "(actor_type = 'User' AND actor_user_id IS NOT NULL) OR (actor_type = 'System' AND actor_user_id IS NULL)");
                    table.CheckConstraint("ck_reservation_status_history_new_status", "new_status IN ('Held', 'PaymentPending', 'Confirmed', 'Cancelled', 'Expired')");
                    table.CheckConstraint("ck_reservation_status_history_previous_status", "previous_status IN ('Held', 'PaymentPending', 'Confirmed', 'Cancelled', 'Expired')");
                    table.ForeignKey(
                        name: "fk_reservation_status_history_actor",
                        column: x => x.actor_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reservation_status_history_reservations",
                        column: x => x.reservation_id,
                        principalSchema: "public",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_ledger",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    deal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_type = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    movement_type = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    total_delta = table.Column<int>(type: "integer", nullable: false),
                    available_delta = table.Column<int>(type: "integer", nullable: false),
                    held_delta = table.Column<int>(type: "integer", nullable: false),
                    sold_delta = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_ledger", x => x.id);
                    table.CheckConstraint("ck_stock_ledger_actor", "(actor_type = 'User' AND actor_user_id IS NOT NULL) OR (actor_type = 'System' AND actor_user_id IS NULL)");
                    table.CheckConstraint("ck_stock_ledger_balance", "total_delta = available_delta::bigint + held_delta + sold_delta");
                    table.CheckConstraint("ck_stock_ledger_movement_type", "movement_type IN ('InitialStock', 'Reserve', 'Cancel', 'Expire', 'Confirm', 'Adjustment')");
                    table.ForeignKey(
                        name: "fk_stock_ledger_actor",
                        column: x => x.actor_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_ledger_deals",
                        column: x => x.deal_id,
                        principalSchema: "public",
                        principalTable: "deals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_ledger_reservation_and_deal",
                        columns: x => new { x.deal_id, x.reservation_id },
                        principalSchema: "public",
                        principalTable: "reservations",
                        principalColumns: new[] { "deal_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "idempotency_records",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation = table.Column<string>(type: "varchar", nullable: false),
                    idempotency_key = table.Column<string>(type: "varchar", nullable: false),
                    request_fingerprint = table.Column<string>(type: "text", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_attempt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    response_status = table.Column<int>(type: "integer", nullable: true),
                    response_body = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_idempotency_records", x => x.id);
                    table.CheckConstraint("ck_idempotency_records_payment_reservation", "payment_attempt_id IS NULL OR reservation_id IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_idempotency_records_payment_and_reservation",
                        columns: x => new { x.reservation_id, x.payment_attempt_id },
                        principalSchema: "public",
                        principalTable: "payment_attempts",
                        principalColumns: new[] { "reservation_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_idempotency_records_reservations",
                        column: x => x.reservation_id,
                        principalSchema: "public",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_idempotency_records_users",
                        column: x => x.user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_orders", x => x.id);
                    table.CheckConstraint("ck_orders_currency", "currency COLLATE \"C\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_orders_total_amount", "total_amount > 0 AND total_amount <> 'NaN'::numeric");
                    table.ForeignKey(
                        name: "fk_orders_payment_attempt_and_reservation",
                        columns: x => new { x.reservation_id, x.payment_attempt_id },
                        principalSchema: "public",
                        principalTable: "payment_attempts",
                        principalColumns: new[] { "reservation_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_orders_reservations",
                        column: x => x.reservation_id,
                        principalSchema: "public",
                        principalTable: "reservations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_deals_creator",
                schema: "public",
                table: "deals",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_deals_status_end_at",
                schema: "public",
                table: "deals",
                columns: new[] { "status", "end_at" });

            migrationBuilder.CreateIndex(
                name: "ix_deals_status_go_live_at",
                schema: "public",
                table: "deals",
                columns: new[] { "status", "go_live_at" });

            migrationBuilder.CreateIndex(
                name: "ix_idempotency_records_reservation_payment",
                schema: "public",
                table: "idempotency_records",
                columns: new[] { "reservation_id", "payment_attempt_id" });

            migrationBuilder.CreateIndex(
                name: "ux_idempotency_records_user_operation_key",
                schema: "public",
                table: "idempotency_records",
                columns: new[] { "user_id", "operation", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_orders_payment_attempt_id",
                schema: "public",
                table: "orders",
                column: "payment_attempt_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_orders_reservation_id",
                schema: "public",
                table: "orders",
                column: "reservation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_attempts_pending_due",
                schema: "public",
                table: "payment_attempts",
                column: "next_reconciliation_at",
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ux_payment_attempts_approved_reservation",
                schema: "public",
                table: "payment_attempts",
                column: "reservation_id",
                unique: true,
                filter: "status = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "ux_payment_attempts_pending_reservation",
                schema: "public",
                table: "payment_attempts",
                column: "reservation_id",
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ux_payment_attempts_provider_charge_id",
                schema: "public",
                table: "payment_attempts",
                column: "provider_charge_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_payment_attempts_provider_key",
                schema: "public",
                table: "payment_attempts",
                column: "provider_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reservation_status_history_actor",
                schema: "public",
                table: "reservation_status_history",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservation_status_history_reservation_created_at",
                schema: "public",
                table: "reservation_status_history",
                columns: new[] { "reservation_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_customer_created_at",
                schema: "public",
                table: "reservations",
                columns: new[] { "customer_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_deal_created_at",
                schema: "public",
                table: "reservations",
                columns: new[] { "deal_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_deal_customer_status",
                schema: "public",
                table: "reservations",
                columns: new[] { "deal_id", "customer_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_held_expires_at",
                schema: "public",
                table: "reservations",
                column: "expires_at",
                filter: "status = 'Held'");

            migrationBuilder.CreateIndex(
                name: "ix_role_claims_role_id",
                schema: "public",
                table: "role_claims",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ux_roles_normalized_name",
                schema: "public",
                table: "roles",
                column: "normalized_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sessions_expires_at",
                schema: "public",
                table: "sessions",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_user_id",
                schema: "public",
                table: "sessions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_sessions_token_hash",
                schema: "public",
                table: "sessions",
                column: "session_token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_ledger_actor",
                schema: "public",
                table: "stock_ledger",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_ledger_deal_created_at",
                schema: "public",
                table: "stock_ledger",
                columns: new[] { "deal_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_ledger_deal_reservation",
                schema: "public",
                table: "stock_ledger",
                columns: new[] { "deal_id", "reservation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_user_claims_user_id",
                schema: "public",
                table: "user_claims",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_logins_user_id",
                schema: "public",
                table: "user_logins",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_roles_role_id",
                schema: "public",
                table: "user_roles",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ux_user_roles_user_id",
                schema: "public",
                table: "user_roles",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_users_normalized_email",
                schema: "public",
                table: "users",
                column: "normalized_email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_users_normalized_user_name",
                schema: "public",
                table: "users",
                column: "normalized_user_name",
                unique: true);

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

                    EXECUTE format(
                        'GRANT SELECT, INSERT, UPDATE ON TABLE public.users, public.roles, public.sessions, public.deals, public.deal_inventory, public.reservations, public.payment_attempts, public.idempotency_records TO %I',
                        runtime_role);
                    EXECUTE format(
                        'GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.user_roles, public.user_claims, public.role_claims, public.user_logins, public.user_tokens TO %I',
                        runtime_role);
                    EXECUTE format(
                        'GRANT SELECT, INSERT ON TABLE public.orders, public.stock_ledger, public.reservation_status_history TO %I',
                        runtime_role);
                    EXECUTE format(
                        'GRANT USAGE ON SEQUENCE public.user_claims_id_seq, public.role_claims_id_seq TO %I',
                        runtime_role);
                END;
                $grant$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "deal_inventory",
                schema: "public");

            migrationBuilder.DropTable(
                name: "idempotency_records",
                schema: "public");

            migrationBuilder.DropTable(
                name: "orders",
                schema: "public");

            migrationBuilder.DropTable(
                name: "reservation_status_history",
                schema: "public");

            migrationBuilder.DropTable(
                name: "role_claims",
                schema: "public");

            migrationBuilder.DropTable(
                name: "sessions",
                schema: "public");

            migrationBuilder.DropTable(
                name: "stock_ledger",
                schema: "public");

            migrationBuilder.DropTable(
                name: "user_claims",
                schema: "public");

            migrationBuilder.DropTable(
                name: "user_logins",
                schema: "public");

            migrationBuilder.DropTable(
                name: "user_roles",
                schema: "public");

            migrationBuilder.DropTable(
                name: "user_tokens",
                schema: "public");

            migrationBuilder.DropTable(
                name: "payment_attempts",
                schema: "public");

            migrationBuilder.DropTable(
                name: "roles",
                schema: "public");

            migrationBuilder.DropTable(
                name: "reservations",
                schema: "public");

            migrationBuilder.DropTable(
                name: "deals",
                schema: "public");

            migrationBuilder.DropTable(
                name: "users",
                schema: "public");
        }
    }
}
