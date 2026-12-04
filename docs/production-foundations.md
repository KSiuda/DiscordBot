# Production Foundations (0.5 technical iteration)

## Deployment order
Version 0.4 was merged and deployed with the existing JSON configuration. This branch is a separate technical iteration. JSON remains supported for a single guild. Multi-guild requires PostgreSQL.

1. Provision an isolated PostgreSQL database and verify the host can connect over TLS. Keep secrets in hosting environment variables.
2. Stop the old instance; retain private backups of both original JSON files. Confirm the original guild ID.
3. Set Storage__Provider=Postgres and ConnectionStrings__OazaBot. For legacy JSON use Storage__ImportLegacyJson=true and Storage__LegacyGuildId=<original guild>. Keep Discord__GuildId unchanged. Remove the import flag after successful migration.
4. If upgrading a 0.4 PostgreSQL database, the library v2 schema migration runs transactionally during startup. Existing book IDs remain valid for each owner. A schema marker and revision bump prevent old binaries from silently ignoring the moved libraries. Do not downgrade to 0.4 after migration without a tested reverse migration or restoring a pre-upgrade backup into an isolated database.
5. For multiple guilds, set Discord__AdditionalGuildIds to a comma-separated explicit allowlist (maximum ten guilds including the primary). Install the bot on each allowed guild with the documented minimum permissions. Additional guild scopes start independently and never import primary legacy data. This is not open public onboarding.
6. Verify /health/ready and protected /health/metrics. Test slash commands, private panels, club voting, reminders, auto threads and configuration on both guilds. Ensure permissions and DM routing work for the same Discord user on both servers.

## Storage
Libraries use asynchronous per-owner transactions, row keys (scope, owner, id), and owner-specific counters, preserving deleted-ID high-water marks. Book details are fetched by indexed key. Lists and import deduplication operate on one user's library. Community state has a separate asynchronous serialized transaction gate per guild; reminders and club state still use that aggregate. JSON mode still serializes its full file on writes. There is one gateway instance and no distributed worker leasing. Library rows contain serialized book payloads, not fully normalized book metadata.

Guild runtime instances isolate feature sessions, queues, settings, reminder and club workers. New DM component identifiers include guild ID; legacy DM identifiers route only to the original primary guild. The catalog cache and admission controls are shared. Do not change the primary guild ID while old DM components are in use. Real end-to-end Discord acceptance remains required.

## Backup and restore
In PostgreSQL mode a logical backup reads community state, library rows and owner counters in one repeatable-read transaction. JSON mode still uses separate snapshots for channel and community configuration. Backup files contain personal data; store in a private off-host location. Native PostgreSQL backups/PITR remain recommended.

Restore to an **empty** PostgreSQL guild scope only; never run against the production scope as a test. Keep the bot stopped. Set ConnectionStrings__OazaBot and Storage__RestoreGuildId to the verified matching backup guild ID, then run:

    dotnet OazaBot.dll --restore-backup /private/path/backup.json

The offline restore does not start Discord. Versions 1 and 2 are supported; version 2 includes per-owner book ID counters. Existing destination data and mismatched guild IDs are rejected. Validate readiness and restored counts on isolated infrastructure before promoting a restored database. Backups preserve scheduled work; restored overdue notifications may be processed on restart.

## Load and soak
CI uses an isolated PostgreSQL service. The mixed load test generates synthetic libraries for 2,500 readers at 100 and 300 books per reader. Work includes reads, edits, votes, import previews/commits and reminders, with 24 active operation slots. It validates ownership, counters, restart and cross-scope isolation. Timings are runner-side storage timings including local queueing, not Discord end-to-end latency or MonsterASP capacity.

The optional paced storage soak harness (32 workers, 100 synthetic readers) requires a dedicated test database, not production. Set OAZA_TEST_POSTGRES to the test connection string and OAZA_SOAK_SECONDS=86400 for a 24-hour run, then use:

    dotnet test tests/OazaBot.Tests/OazaBot.Tests.csproj -c Release --filter FullyQualifiedName~StorageSoakTests --logger "console;verbosity=detailed"

A short run can be selected with a smaller seconds value. This does not call Discord or external book providers. No 24-hour result is implied by ordinary CI. Measure real gateway ACKs, CPU/RAM, disk, PostgreSQL connection limits and errors on a test deployment; perform controlled end-to-end acceptance without load against public Discord API.

## Remaining
Host/database provisioning and migration, live two-guild acceptance, 24-hour soak and host-side monitoring are not completed by a branch commit. Durable exactly-once external delivery is not guaranteed. General public onboarding, fully normalized remaining community aggregates, privacy controls/data erasure, off-host backup retention and alerting remain further work.
