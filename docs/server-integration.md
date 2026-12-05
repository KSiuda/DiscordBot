# Server integration (phase 1)

OazaBot augments the existing Discord server; it does not create replacement clubs, forums, roles or channels. This phase only configures existing targets and checks basic permissions. No messages are published and no roles are assigned by setting a target.

## Configuration

- Discord: /administracja → Integracje. Select a slot, then select an existing channel or role in the modal. Enter USUŃ without a selection to clear the slot. Saving requires Manage Server, including on the submitted modal. A bot-permission warning may be saved so the operator can fix it later.
- HTTPS operator dashboard: /admin/integrations, with existing operator authentication and CSRF protection. Select a target per slot; "Nie skonfigurowano" clears the slot.
- Settings are scoped to a guild and stored in the existing community core JSON payload (PostgreSQL or legacy JSON). Older data defaults to no integration targets. Existing club discussion, thread and access settings are not silently changed. Operator audit actor 0 means the independent web operator.

## Suggested mapping for Oaza

| Slot | Existing target |
| --- | --- |
| Club announcements | ogłoszenia-klub-książki |
| Current book | książka-miesiąca |
| Archive | archiwum-książek |
| Discussion | klub-chat |
| Voice | klub-talk |
| Club member role | klub książki |
| Club organizer role | existing role, if available |
| Buddy Read | buddy-read forum |
| Reviews | recenzje forum |
| Book discussions | co-sądzicie-o forum |
| Challenges | wyzwania-książkowe forum |
| TBR | to-be-read forum |
| Contests | promocje-i-konkursy |
| Book journal | book-journal |
| Daily question | pytanie-dnia |

No server snowflakes are embedded in code. Unset, removed and incompatible targets never silently fall back to another channel. Permission diagnostics are preliminary; later actions must revalidate their particular permissions at execution time, including access to the actual thread and user visibility.

## Roadmap / next phases

- Club 2.0: optional progress and library synchronization, proposals with one per person and previous winner cooldown, voting using the existing club role and honor system (no organizer eligibility list), meeting availability poll, approval and scheduled event, public cards and archive. Delegate club-specific operations to the configured organizer role only after auditing all entry points; the role mapping alone grants no privileges.
- Connected Books: explicit book-to-forum-post links (including existing posts), same-work editions, link access checked for each viewer, optional cards in existing threads. No bulk message indexing.
- Community 2.0: reader profiles and discovery across the existing server; do not duplicate Buddy Read.
- Reading events: connect existing challenges, bingo and optional digests.
- For future public cards, persist channel/message references, use idempotent operations, validate bot ownership before editing, handle deleted messages, and avoid repeated pings. Do not overwrite human-authored posts.

## Acceptance checks before activation

Check that saved configuration persists across restart in PostgreSQL, both admin interfaces show identical values, non-admin requests and forged IDs are rejected, deleted targets produce warnings, and clearing a target does not touch any Discord data. Exercise the native Discord channel/role selector in an actual test server. No production channels, roles, posts or messages should change during these checks.

This branch depends on the privacy lifecycle draft. Do not deploy it before that dependency and the independent erasure ledger have been verified.
