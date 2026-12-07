# Performance & Scalability — hot-path projections

Remove full-guild snapshot copies from reminder polling/validation, club notification polling/validation, profile reads, consent sets, and contest-watch reads. Published data remains immutable by convention; explicit projections return immutable records or detached collections. No public raw-state callback was added. Existing write serialization and transactional revision fencing are unchanged.

Regression test uses 2,500 profiles and 25,000 reminders, compares allocated bytes for 100 reminder validation reads and checks ownership, disabled feature handling, detached consent sets and private profile protection. The test is an allocation comparison, not a MonsterASP latency benchmark. No Discord API load.

Remaining: separate relational aggregates and write contention, indexes for large reminder and bingo collections, tests for mass concurrent community writes, live host measurements, extended soak. This branch is a first increment, not a claim that the full scalability backlog is completed.
