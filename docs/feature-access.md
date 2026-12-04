# Role and feature access

Use /uprawnienia or /administracja → Role i uprawnienia. Requires Manage Server. Configure on each Discord guild separately:

1. Set the club role first. Without an explicit role, club access is denied to everyone, including administrators. All other user modules are disabled by default (including on upgrade). Explicitly enable each feature by selecting a threshold or everyone. Administration, policy configuration, navigation, and privacy withdrawal remain accessible.
2. Map each leveling role ID to the lowest level it represents (e.g. ROOKIE 1, NEW 2, BABY 11, READER 21). The highest mapped role wins, not the sum. No leveling bot API or name matching.
3. For each of the nine other features choose everyone, a mapped threshold, or disabled. Removing mappings never lowers a previously configured threshold. Deleted roles cease to grant access; remove old mappings in the panel.
4. Test with non-admin members, accumulated roles, removed roles and a member with only the club role. Admin configuration stays available without level/club role; there is no administrator access bypass.
5. The policy is stored in existing guild-scoped JSON/PostgreSQL payload, copied into snapshots, and consulted in memory. Discord.Net updates member roles from guild interaction payloads; DM voting and restricted reminder delivery use REST member lookups. A role is checked at interaction execution; an operation already in flight is not rolled back.
6. Existing user data is not erased on access removal. A restricted private reminder is paused when the scheduler encounters a member without access; it can be resumed after regaining access. Global disable stops reminder deliveries and contest announcements. Club DM subscriptions are preserved, but unauthorized members are not notified/voted. Privacy revocation, erasure, DM unsubscribe and acknowledgement remain available.
7. TBR, Bingo and Buddy Read are separate modules with scoped access to the user's own library entries required for their operation; they do not grant full library management. Contest reminders additionally require Reminders access. Statistics opt-in is gated by statistics access.
8. Published club cards, results and scheduled events are visible according to Discord channel/event permissions. Configure a role-private discussion/voting channel if nonmembers must not see them; the bot denies nonmember voting regardless of channel visibility. Previously delivered messages cannot be recalled by removing roles.

Acceptance: validate real Discord role-select modal payloads and freshly changed member roles on TestowaOaza. No privileged GuildMembers intent needed.
