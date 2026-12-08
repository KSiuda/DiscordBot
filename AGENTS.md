# OazaBot engineering standards

Treat OazaBot as a production service and a senior .NET engineering portfolio, not a throwaway Discord script.

## Before changing code

- Read the relevant module, its callers, persistence and existing tests. Understand current behavior before replacing it.
- Preserve guild isolation, owner-scoped access, privacy consent, authorization, command IDs, stored data compatibility and the single-instance hosting contract.
- Choose the smallest coherent change. Optimize based on observed or reproducible constraints, not hypothetical load; preserve a simple single-process deployment. Prefer clear, typed contracts and cohesive feature boundaries over generic frameworks, excessive interfaces or speculative abstractions.
- Keep Discord and HTTP presentation separate from business rules wherever practical. Infrastructure is for technical adapters, not an unrestricted home for feature code.

## Implementation and review

- Follow .editorconfig. Use normal readable C# formatting, meaningful names and small methods; avoid compressed multi-statement lines.
- Make ownership, transaction boundaries, cancellation, timeouts, failure behavior and external side effects explicit. Do not promise exactly-once delivery when the external API cannot provide it.
- Validate authorization at the operation boundary, not just in menu visibility. Never log secrets or private reader content.
- Add meaningful regression tests for new behavior and failure paths. A missing test dependency must not be reported as a successful scenario.
- Keep formatting-only changes separate from behavior, schema and architectural changes. Preserve real production data and contracts; document and test necessary migrations and rollback constraints. Do not retain compatibility with disposable prototypes or synthetic test data without a concrete requirement.
- Do not silently suppress warnings, weaken assertions, or disable security controls to obtain a green build.

## Delivery

- Use small, coherent commits with English Conventional Commit-style subjects, e.g. `fix(privacy): reject incomplete erasure ledgers`.
- Use a pull request for reviewable work; describe intent, risk, verification, limitations and any operational steps.
- Verify with appropriate CI and tests before merging. Distinguish build success, deployment success and real Discord acceptance. Do not claim tests were run if they were not.
- Never commit secrets, real user records or production backups. Do not expose production data in test fixtures.
- Update the active documentation and architecture roadmap when behavior or operational constraints change.

Before each commit ask: would an ambitious senior developer who still cares about their craft be proud of this change, and could they explain the trade-offs in a review?
