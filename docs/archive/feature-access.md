# Direct role and feature access

Use /uprawnienia or /administracja → Role i uprawnienia. Requires Manage Server. Select a feature and choose:
- Administration only (default).
- Everyone (except the book club, which keeps its role-only policy).
- Selected roles: native Discord role picker, up to 25 selections; any one matching role grants access.
- Disabled for everyone, including administration.

No leveling bot integration, numeric role mapping or role order assumptions. Discord IDs are authoritative; renames do not affect access. The role picker includes server roles, but @everyone is rejected (choose Everyone instead). Existing role assignments are replaced when the form is submitted. Cancel leaves current configuration unchanged. Administration bypasses role requirements but not explicit disable. Ordinary users do not see unavailable feature buttons; administration sees disabled buttons. Direct slash commands, old components and DM actions remain guarded. Privacy revocation, deletion of social data, personal export and acknowledgement remain available.

Legacy policy migration is deterministic: for a positive threshold, include every previously mapped role with value at least that threshold (not only the lowest role). If none qualifies, administration only. Everyone, disabled and club role retain their meaning. On load the in-memory policy is normalized; the next committed state write persists it. The original numeric fields are retained only for old JSON/backup deserialization. New writes do not maintain a reverse numeric mapping; do not downgrade to an older version without restoring a compatible backup. Audit records include role IDs and modes. No schema change.

Existing published messages and Discord scheduled events retain Discord channel visibility. In-flight operations cannot be rolled back. Validate native multi-role modal submission, changing/deleting roles, and ordinary/admin accounts on TestowaOaza before production use.
