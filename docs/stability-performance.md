# OazaBot 0.4 — Stability & Performance

Target: a community of 2,500 members, approximately 100 simultaneously active users, stress scenarios at 250 users. A member count is not an interaction throughput measurement.

## Changes and boundaries

- Bounded dispatcher: 128 regular and 16 external interaction slots, up to 2 active operations and 15 accepted interactions per 10-second window per Discord user. Duplicate interaction IDs suppressed for 15 minutes within one process. Overloaded requests are rejected rather than left waiting until the Discord interaction expires. Modal opening remains a direct initial response; mutations defer before most storage/network work. These are process-local controls, not distributed locks or exactly-once semantics for distinct interactions.
- PostgreSQL via EF Core/Npgsql 10.0.3: guild-scoped state, separate records for books, reminders and reminder deliveries, indexed by owner. Updates persist deltas inside a transaction with optimistic revision fencing. Legacy service layer still uses in-memory snapshots and synchronous, serialized writes. The adapter is deliberately transitional: no full relational query refactor, no multi-instance gateway support, no multi-guild runtime yet. Application must run as one instance. PostgreSQL table scope is not a substitute for application-level tenant isolation.
- JSON mode still works, but reads no longer serialize the entire state. Immutable record references and detached collection copies are used. JSON writes still rewrite the file.
- Catalog: four active searches/edition calls, four-second wait budget, per-provider timeout, in-flight coalescing for identical searches, bounded cache, transient retry, provider cooldown, HTTP Retry-After support. Import parsing has three concurrent slots and at most 16 pending previews; deduplication uses indexes rather than pairwise comparisons.
- Reminder delivery: persisted schedule, batches of up to 50, four concurrent deliveries, five-second polling after each cycle; separate club notification worker with persisted pending jobs and bounded retries. Discord delivery is best effort, not exactly once. A process crash between external delivery and committing its result can duplicate a notification. A revoked permission or disabled DM can prevent delivery. A daily question still shares the reminder loop.
- Health and monitoring: /health/live and /health/ready (including PostgreSQL revision check). /health/metrics is disabled unless Monitoring__Key is configured; provide X-Monitoring-Key over HTTPS. Includes process memory, cumulative CPU seconds, thread count, dispatcher counters, and p95/p99 of measured deferred ACKs (last 2,048 samples, not all interaction types). The failure counter covers unhandled/no-response dispatcher failures, not all business errors. .NET Meter histograms for external observability. No external monitoring dashboard or alert delivery configured.
- Logical backups: opt-in Storage__BackupPath (private absolute directory outside the deployed application), on start and every six hours, retaining 28 per guild. Backup includes community state and enabled channels; not a PostgreSQL PITR backup. In JSON mode the two collections may represent slightly different moments. Native managed PostgreSQL backups and off-host copies are still required for production.

## Safe migration on a test environment first

1. Provision a dedicated PostgreSQL database reachable from the host, with TLS and least-privilege application credentials sufficient for initial schema creation and DML. Check network access and actual hosting resource limits. Do not put credentials in the repository or chat.
2. Stop the old instance before migrating. Copy both Storage__Path (channels) and Storage__Path + ".community.json" to a private, versioned backup. Confirm that these files belong to the configured Discord guild.
3. Deploy the new build to a test instance (never simultaneously run two instances using the same bot token). Set Storage__Provider=Postgres and ConnectionStrings__OazaBot to the secret connection string. For existing JSON data, explicitly set Storage__ImportLegacyJson=true and Storage__LegacyGuildId to the verified original guild ID. Keep Discord__GuildId unchanged. For a fresh isolated database and no legacy files, leave import disabled.
4. Start once. Startup creates the schema and imports in a transaction only if the guild scope is empty; it validates identifiers, does not overwrite existing PostgreSQL state, and does not delete the original files. Failure stops startup; it does not silently revert to JSON.
5. Check readiness, book and vote counts, reminders, enabled channels, club configuration and a restart. Disable Storage__ImportLegacyJson after successful migration. Enable monitoring and backup path as appropriate.
6. Do not revert Storage__Provider to Json after PostgreSQL writes without restoring/exporting up-to-date state. Original legacy files are only a pre-migration backup. Test restore separately. Do not change GuildId while importing a different guild's legacy files.

Example environment keys (values are placeholders, not real secrets):

    Storage__Provider=Postgres
    ConnectionStrings__OazaBot=Host=...;Database=...;Username=...;Password=...;SSL Mode=VerifyFull
    Storage__ImportLegacyJson=true
    Storage__LegacyGuildId=<original guild ID>
    Storage__BackupPath=<absolute private backup directory>
    Monitoring__Key=<random secret>

JSON remains default for compatibility. The existing production service is not migrated by a branch commit.

## Verification

CI runs a PostgreSQL 17 service isolated from production. StoragePerformanceTests migrates 25,000 synthetic book records across 2,500 users and runs bursts of 10, 50, 100 and 250 votes, checking persistence, revision fencing, channel migration and scope separation. Per-operation times measure the storage call after the test task starts, not Discord ACK latency; total batch time includes scheduling. These tests are not a host capacity guarantee. CatalogConcurrencyTests checks coalescing and rate-limit cooldown with fake providers.

Remaining before general availability: dedicated host-side benchmark with realistic library sizes (e.g. 250,000–750,000 entries), mixed read/write/import and notification workloads, Discord end-to-end testing with consent/test guild, measured p95/p99 and overload behavior, 24-hour soak, backup/restore drill, async per-aggregate relational repositories, full multi-guild isolation and permission review. Do not run load against Discord's public API or the production guild without appropriate safeguards. 
