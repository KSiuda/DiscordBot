# Privacy and data lifecycle

## User and operator interfaces

/prywatnosc and the Privacy button in /oaza are available independently of reader-module roles. Export remains private. Selected or full erasure requires typing USUŃ; users must reopen panels afterwards. Legacy social erase buttons redirect to this panel.

The operator uses authenticated HTTPS /admin/privacy. No browsing of private records. One configured guild, exact user snowflake (including former members), repeated ID, mutually exclusive full/category selection, USUŃ and operator password. CSRF validation, body limits and login rate limits apply. The service is shared with Discord.

## Storage semantics

Erasure runs in a guild transaction including owner-scoped PostgreSQL book rows. Full erasure cancels authored group reminders; library erasure also removes derived personal bingo copies. Shared owned groups transfer to the remaining participant with lowest Discord ID, or are removed when empty. Current/archived club results retain titles and aggregate counts without the proposer ID. Full erasure anonymizes direct audit actor links. Minimal user ID/cutoff and owner high-water counters remain for integrity. No guarantee of removing personal details embedded in shared free text or previously delivered Discord messages.

The owner-wide admission gate excludes concurrent Discord handlers and reminder/club delivery jobs. Old personal panels/modals are rejected by persisted cutoff, catalogue/import/search sessions are invalidated, and aggregate statistics cache generation changes. Public club vote cards remain valid for deliberate new votes. Other users' already-running reads or previously delivered messages cannot be retracted.

## Independent erasure ledger and restore

New production erasure requests default to disabled. Set Storage__ErasureLedgerPath to an explicit absolute, private, independently protected directory AND Storage__ErasureLedgerVerified=true only after the hosting acceptance checks below, including independent backups and actual write/replay. Existing intents are still loaded and replayed with the switch off (including the existing private sibling of wwwroot, private/erasures, if no explicit path is configured). Do not change or remove an existing ledger when disabling new requests. A missing or unsuitable directory cannot enable erasure. Write-ahead intent is flushed before the database transaction; pending intents are reapplied before guilds are published on startup. Users with pending intents cannot use normal modules. Logical restore requires the original intact ledger directory, explicitly configured via Storage__ErasureLedgerPath; older backups are sanitized by replay before insertion. After native PostgreSQL restore, keep the same independent ledger and restart before allowing access. Never restore an old copy of the ledger alongside the old database.

Ledger records include only operation ID, guild ID, user ID, categories and timestamp; protect with host ACLs and independent backups. Retention is intentionally conservative: no automatic pruning until the maximum age of all restorable copies is established. This retains minimal identifiers and is not a promise of complete anonymization. External host backups and previously sent Discord messages are not erased by this workflow. Single-instance deployment only. If the ledger is lost or corrupt, stop and resolve before restoring data; an empty substitute does not prove that there were no deletions.

## Acceptance

Test actual Discord component/modal origin timestamps, confirmed selective and full deletion, former-member operator request, isolation, interrupted database write and replay, and restore with a separate test database. Confirm private directory permissions, persistence across deployments and independent ledger backup before enabling Storage__ErasureLedgerVerified. Until then export remains available, but new selective and full erasure requests are disabled in both Discord and the operator panel. Requests to remove data must be handled through a verified operator process; do not silently discard them. CI tests are not a substitute for these hosting checks.
