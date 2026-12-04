# DealDrop contributor instructions

- Work in small, independently verifiable tasks. Read the relevant design document before changing behavior, and run the relevant checks before reporting completion. State which checks ran and which remain pending.
- Keep the modular monolith boundaries. Domain has no application project dependencies. Application depends on Domain. Infrastructure depends on Application and Domain. API and Worker depend on Application and Infrastructure and share business rules. PaymentMock remains independent.
- Use PostgreSQL as the authority for inventory, allocations, idempotency and recovery. Follow the shared lock order and database deadline rules. Commit stock mutations and ledger entries together. Protect pending-payment stock until the provider outcome is definitive.
- Centralize server-side role, ownership and state checks. Validate revocable sessions and active accounts, protect state-changing requests against CSRF, and parameterize SQL. Store password hashes and session-token hashes. Exclude raw passwords, session tokens and full card data from persistence and logs.
- Verify concurrency with real PostgreSQL. Cover lifecycle, limits, idempotency, payment recovery, expiration races and authorization. Never report unexecuted tests as passing.
- Prioritize mandatory requirements within the four-working-day assignment. Preserve the architecture without adding generic repositories, CQRS frameworks, MediatR, event sourcing or distributed inventory locks.
- Use Conventional Commits. Keep stable releases on `main`, integrate completed work on `develop`, and branch features from `develop`. Use `feature/*`, `fix/*` and `docs/*` as appropriate. Preserve meaningful commits with non-fast-forward feature merges. Never squash, force push, rewrite shared history or commit secrets. Obtain explicit approval before committing, switching branches, merging or pushing.

See the [documentation index](README.md#documentation) for the detailed requirements and designs. Record material AI assistance in [AI_USAGE.md](AI_USAGE.md).
