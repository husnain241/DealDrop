# AI-assisted development

Use this document to record AI assistance that materially contributes to DealDrop, such as design decisions, code changes, tests, or documentation. Summarize what the tool contributed, what was adopted or revised, and how the result was verified. Keep credentials, private data, and sensitive prompt contents out of the record.

## Activity log

| Date | Tool | Task and AI contribution | Result | Review and verification |
| --- | --- | --- | --- | --- |
| 2026-12-04 | Codex | Created the README, Git ignore rules, EditorConfig settings, and this activity log for repository initialization. | Four root files added. | See the initialization summary for verification. |
| 2026-12-04 | Codex | Used the user-supplied specification to draft the project documentation, contributor instructions, and Git attributes, and updated the README and this log. | AI-generated documentation and configuration text added to the working tree. | Human review has not been recorded. |
| 2026-12-04 | Codex | Reviewed project documents against the supplied requirements and corrected consistency gaps in security, inventory, payment recovery and acceptance criteria. | Documentation revisions and open decisions recorded. | Checked local links, JSON examples and Mermaid syntax. Human review has not been recorded. |
| 2026-12-04 | Codex | Used official .NET SDK templates to scaffold nine projects and configured their references, build settings, process health endpoints, and Worker cancellation. | Added the backend solution foundation and updated the setup documentation. | Human review has not been recorded. |
| 2026-12-04 | Codex | Used Angular CLI 21 to scaffold the client app, then added responsive layouts, lazy feature routes, a Material theme, development proxy configuration, and routing tests. | Added the frontend foundation and updated the setup documentation. | Production build and six tests passed on Node.js 24. Proxy forwarding was smoke-tested locally. npm reported remaining advisories. Human review has not been recorded. |
| 2026-12-05 | Codex | Implemented deals, stock, reservations, payments, orders, and audit records in the Domain layer. Added deterministic xUnit cases for lifecycle rules, invalid operations, and late payment confirmation. | Added the domain model and clarified draft edits and zero-stock initialization in the business rules. | Restore and solution build succeeded with zero warnings and errors. All 139 Domain unit cases passed. Human review has not been recorded. |
