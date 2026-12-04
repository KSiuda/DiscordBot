# Security hardening — first increment

Explicit panel/legacy command operation registry fails closed on unknown routes, even for administration. Administration-only operations are identified before dispatch; module methods repeat feature checks for shared slash/panel execution. Catalogue sessions, social routes and DM ownership checks retain their independent context validation.

Access policy edits and bounded audit entries are saved in the same guild-scoped community transaction. /uprawnienia → Historia zmian shows the last 25 changes; up to 500 records are retained per guild. Records contain timestamp, actor ID, target, previous/new threshold or role ID only. No content logging. Existing guild configurations are preserved. Audit currently covers permission configuration, not every administrative action.

Remaining: full administrative action audit, full export/deletion across library/community and backup retention, tests of all live Discord interaction payloads, and review of access to public messages/events. This increment does not remove previously delivered messages or guarantee atomicity between a Discord API side effect and database persistence.
