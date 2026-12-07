# Social storage v2

Profiles, Buddy Read, bingo board definitions, challenges and contest-watch settings are persisted in five separately serialized PostgreSQL partitions. Bingo entries remain individual rows. Each ordinary social write serializes and upserts only affected partitions. Changes and the existing guild revision remain in one database transaction. Single-instance fencing, JSON mode and the logical backup format remain intact.

On first load, existing social-v1 payload is split in the same repeatable-read transaction, the old payload is removed and the guild revision advanced. The social-v2 marker makes older builds fail closed. Back up before deployment; downgrade requires compatible restore, not an old binary on migrated data. Backup and restore reconstruct the complete SocialData structure.

This is storage partitioning, not independently concurrent writes: the guild write gate and revision remain shared for correctness. Full in-memory snapshots and contention on large mutations still need measured optimization. Tests cover partition changes, legacy migration, profile isolation, bingo data and backup export. Hosting acceptance and restoration into a separate test database remain required.
