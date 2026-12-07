# Four-day implementation plan

Deliver Must requirements first. Evaluate Should and Could work only after recording mandatory acceptance results. The milestones below are planned work.

Before Day 1, confirm a Docker-capable development or verification environment for PostgreSQL Testcontainers. Resolve session and initial deal authorization choices before building those flows. Resolve the stock-adjustment policy before enabling the endpoint and the payment timing and replay contract before implementing checkout. Prepare the load-account provisioning strategy before the final acceptance run.

| Day | Ordered milestones | Acceptance |
| --- | --- | --- |
| 1 | Set dependency versions and project boundaries. Build schema and migrations, Identity, sessions, CSRF and server policies. Add health, logging and configuration foundations. Implement deal creation and scheduling rules. | Project references follow architecture. Real PostgreSQL migrations and initial seed run. Verify role, ownership and state policies, rate limiting and immediate revocation. Verify deal transitions. |
| 2 | Implement inventory ledger and reservation use cases, replay records, cancel and expiration, Worker scheduling, and reconciliation reporting. | PostgreSQL tests verify last-unit and customer-limit contention, duplicate keys, payload mismatch, duplicate expiry and rollback on ledger failure. Ledger totals equal current balances. |
| 3 | Implement PaymentMock and the two-transaction Pay flow, durable recovery, orders and payment queries. Connect customer and staff Angular flows as endpoints stabilize. | Verify test-card outcomes, provider idempotency, duplicate submissions and finalization, payment versus expiry and cancellation, pending stock protection, and recovery after approval before local commit. Verify customer and staff flows with role-appropriate access and clear error messages. |
| 4 | Finish staff and customer screens, OpenAPI, reviewer seed and deployment. Verify Compose with Nginx, HTTPS and health checks. Run automated suites and k6 and capture submission evidence. | Compose starts all six services. Verify one reviewer per role, 50 seeded customers and three required deal states. Capture 1,000-customer/50-unit results with rejection reasons, final stock, limit violations, duplicate allocations and charges, reconciliation and latency. Record executed checks and outstanding failures. |

## Open decisions

| Decision | Status |
| --- | --- |
| Frontend toolchain | Angular and Angular Material 21 are selected. Node.js 24 LTS is recommended. The frontend lockfile records the resolved dependencies. |
| Configured currency | Open. Sample API payloads use USD for illustration. |
| Local HTTPS certificate setup | Open. Secure cookie and same-origin flows require a working HTTPS setup. |
| Admin stock-adjustment boundaries | Open. Clarify allowed roles, states and adjustment limits, including Deal Manager permissions. |
| Manual deal ending | Open. The specified transitions describe scheduled ending. |
| Detailed session implementation | Task 5.9 uses opaque revocable cookies with an eight-hour absolute default. Bootstrap a fresh CSRF token before registration or login and after login or logout. |
| Reconciliation backoff and alert thresholds | Open. Five seconds is the proposed outbound API timeout. |
| Optional waitlist inventory design | Deferred. Exclusive offers need a stock-allocation decision before implementation. |
| Post-activation edits | Clarify the protected fields, which changes Admin can make and how direct Scheduled-to-SoldOut activation affects editing. |
| Payment replay and timing | Confirm safe provider resubmission parameters, pending replay responses, randomized scenario precedence and how a claim validated before expiry but committed after it is handled. |
| Timeout simulation | Confirm the eventual outcome of the timeout test card and the charge status visible to lookup during the 15-second response delay. |
| Idempotency lifecycle | Confirm key limits, retention, replay handling while work is in flight, and which rejected requests retain their result. |
| API access and reporting | Confirm anonymous browsing, Admin creation, and the scope of mandatory Admin analytics versus Should analytics and date filtering. |
| Deal editing and visibility | Confirm which Scheduled edits are allowed, who can schedule, and whether sold-out or ended deals are visible through customer detail routes. |
| Reviewer and load accounts | Task 5.9 seeds 53 accounts on a fresh development database. This includes three reviewer accounts and 50 additional Customers. Provisioning 1,000 distinct load accounts remains open. |

Docker Desktop and the local Compose configuration are available for the infrastructure milestone. Review the documentation and render the Mermaid diagrams before submission. Run the acceptance checks once their corresponding features exist.

The persistence milestone adds two PostgreSQL migration paths and isolated database tests. Authentication behavior, reviewer seeding, API business use cases, and transactional concurrency tests remain in their respective milestones.
