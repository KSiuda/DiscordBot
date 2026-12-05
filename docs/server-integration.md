# Server integration (phase 1)

OazaBot augments the existing Discord server; it does not create replacement clubs, forums, roles or channels. This phase configures existing targets, checks basic permissions, and supports explicit moderator linking of existing forum posts to books. No messages are published and no roles are assigned by setting a target.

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

## Existing book posts and private book detail

In /administracja → Integracje, use "Powiąż post z książką" to paste a Discord post/message link and enter the title, author and optional ISBN. The forum must be mapped to exactly one of Buddy Read, Reviews, Book discussions or TBR. The bot verifies the same guild, forum, cached post and both viewer/bot permissions. The administrator can remove an association without deleting the actual post, including an orphaned association. This is metadata maintained by moderators, not a new group or a copy of the conversation.

In a user's private library book detail, "Ta książka w Oazie" displays only matching references with current forum and thread visibility. The forum must still be mapped to its original integration. Archived or otherwise uncached posts are omitted; reopen them to link or discover them in this phase. The link parser does not fetch arbitrary URLs. Explicit ISBN matches take precedence; if either ISBN is unavailable, title/author matching is exact after normalization. Cross-edition/series matching needs explicit identity work in a later phase.

The persisted guild state includes up to 1000 forum references and 500 card references; the latter use compare-and-set semantics to reject stale writers, require matching configured text targets, and prevent reuse of one message for multiple keys. The monthly club card publisher is now available in the Book Club 2.0 branch; other card publishers are not activated. Future publishers must fetch and verify bot authorship, handle lost/deleted messages, and use idempotent retry/reconciliation; the database reference alone is not proof of ownership and does not guarantee exactly-once delivery.

## Roadmap / next phases

The complete release sequence and mandatory final documentation gate are in [release-roadmap.md](release-roadmap.md).

- Club 2.0: optional progress and library synchronization, proposals with one per person and previous winner cooldown, voting using the existing club role and honor system (no organizer eligibility list), meeting availability poll, approval and scheduled event, public cards and archive. Delegate club-specific operations to the configured organizer role only after auditing all entry points; the role mapping alone grants no privileges.
- Connected Books: extend the existing explicit moderator links and private library discovery with a context menu for post authors, explicit same-work editions/series, archived post lookup, and optional cards in existing threads. No bulk message indexing.
- Community 2.0: reader profiles and discovery across the existing server; do not duplicate Buddy Read.
- Reading events: connect existing challenges, bingo and optional digests.
- For future public cards, persist channel/message references, use idempotent operations, validate bot ownership before editing, handle deleted messages, and avoid repeated pings. Do not overwrite human-authored posts.

## Acceptance checks before activation

Check that saved configuration persists across restart in PostgreSQL, both admin interfaces show identical values, non-admin requests and forged IDs are rejected, deleted targets produce warnings, and clearing a target does not touch any Discord data. Exercise the native Discord channel/role selector and forum-link modal in an actual test server. Check a linked book in a private library, then revoke access to the forum and verify that the link disappears. Ensure unlinking does not delete the original post. No production channels, roles, posts or messages should change during these checks.

This branch depends on the privacy lifecycle draft. Do not deploy it before that dependency and the independent erasure ledger have been verified.


### Club organizer delegation (Book Club 2.0, phase 1)

Configure the existing club membership access rule and map the existing organizer role in /administracja → Integracje. The organizer role permits club management only when the member already has access to the BookClub feature; a disabled module remains disabled for everyone. Organizers can manage rounds, voting, proposal moderation, result visibility and current-book selection. They do not gain server administration, role management, integration settings, group reminders or daily-question permissions. Existing commands that publish to arbitrary channels, configure discussion channels or create events remain restricted to server administrators until replaced by configured-channel operations. The monthly reading card can be published by club organizers to its mapped channel only. Removing the organizer role or its mapping revokes delegated access. No user eligibility approval list or compulsory progress tracking is introduced.

Live acceptance: test a member with both roles, a normal member, a role without club membership, and a removed organizer role; confirm the organizer cannot use unrelated administrative routes or publish to arbitrary channels. 


### Monthly reading card and proposal rules

In /klub → Zarządzaj klubem, select "Opublikuj / odśwież książkę miesiąca", or use /klub-komendy karta-miesiaca. The target must be an existing mapped text channel, with view/history/send/embed permissions for the bot and view/history for the initiating organizer. First publication is explicit; a periodic worker only edits an existing, owned, marked message on its currently mapped channel when the book or meeting changes. Neither an unconfigured target nor a missing existing card triggers automatic publication. A manually initiated publication can recreate a missing card. A channel remap requires explicit publication on the new channel; the old message is left untouched.

A durable reservation precedes sending. If publication is interrupted, the administrator must check the actual channel before doing anything else. Use /klub-komendy odzyskaj-karte with the bot message ID to attach a sent card, or /klub-komendy zwolnij-karte with USUŃ only after confirming that no new card was sent. A reservation is never silently discarded. Recovery verifies message authorship and a guild-specific marker; it does not edit human posts. The process assumes a single running bot writer for the guild; the database reservation reduces ambiguity but does not guarantee exactly-once Discord delivery. Automatic refresh does not recreate deleted cards. No personal votes, private notes or participant identifiers are published on this card.

During collecting, both manual proposals and catalog proposals enforce a single proposal per participant, duplicate normalized title/author detection, and the previous selected reading owner's cooldown. Existing proposals are not retroactively removed. If a former winner's owner ID has been anonymized under erasure, the cooldown cannot be enforced for that person. The selected reading remains the cooldown reference until another reading is selected; an exceptional override or manually imported historical winner is not yet implemented.

Acceptance: test first publication, repeated explicit refresh, changed reading/meeting, deleted message, wrong author/marker, channel remap, interrupted send/recovery, revoked organizer role, disabled module, restart and normal club membership. Verify that a normal participant cannot publish and that human-authored posts remain unchanged. Live Discord verification is required before production.


### Candidate cards and meeting availability

The club panel's proposal list opens paged book cards with title, author, optional catalog cover, phase, the viewer's own vote and vote totals only when existing result-visibility rules allow. During voting, the button records a single vote using the existing voting rules and rejects stale round IDs. Existing slash commands and menus remain available.

Organizers open an availability poll in /klub → Zarządzaj klubem → Otwórz ankietę terminów, entering 2–10 future dates, one per line (YYYY-MM-DD HH:mm, Warsaw time; explicit offsets for DST ambiguity). Members use /klub → Ankieta terminów spotkania and can choose multiple options, replace their selection or withdraw. Only counts and the viewer's own choices appear. Organizers choose a future date or cancel after confirmation; selecting a date closes voting, deletes personal votes and retains counts. Changing the current reading drops its poll. While voting is open, individual availability is included in personal export and erased with Club data (including restore sanitation). No attendance list is collected. 

The existing monthly card displays the open-poll notice or selected date on its periodic refresh. No separate public poll message is sent. Event creation remains an explicit server-admin operation; it must use the chosen date if a poll has been closed, and cannot proceed with an open poll. Configured voice-channel event creation, public announcement cards, reminders and archive are still future work. No new Discord channels or duplicate clubs are created.

Acceptance: test multi-select replacement and withdrawal on desktop/mobile, stale poll and candidate controls, hidden counts, unauthorized users, poll cancellation and selection, privacy export/erase, restore, and the monthly card refresh. Live Discord verification remains outstanding.


### Independent opt-in settings

The server administrator can configure optional features in /administracja → Integracje → Opcjonalne funkcje or the authenticated web operator page /admin/integrations. Both interfaces write the same guild-scoped configuration, one validated setting at a time; channel mappings alone do not enable new publication. Organizer delegation remains separately configured by the organizer role and the existing module access policy. New candidate cards, availability polls, monthly card publication, monthly automatic refresh, winner cooldown and linked-content discovery default to off. The legacy proposal limit defaults to five per member and can be set from 0 (no personal limit) to 30; the independent 30-proposal round capacity remains. Existing opt-in club DM notifications remain available by default, with a server-wide off switch. A server-wide DM switch does not subscribe anyone.

Turning a feature off preserves its configuration and data, hides its controls and blocks new actions; stale controls are checked at the handler or transactional boundary. Disabling availability polling freezes the poll; personal export and erasure remain available. Re-enabling resumes the poll for the current reading (expired options cannot be selected). Disabled candidate cards fall back to the original proposal list. Disabling monthly publication stops new publishes and refreshes; disabling only automatic refresh permits manual publishing. Previously published Discord messages are not removed automatically; an operation already in flight can finish. Administrative recovery of a previously interrupted card remains available even when publication is disabled. Linked-content discovery is hidden when off; administrative associations remain intact. Voice-channel meetings have their own disabled-by-default switch. External meetings remain available to server administrators, with the same durable publication safeguards.

Acceptance: toggle each setting independently, confirm web/Discord configuration consistency, test stale controls, old-data defaults, restart/backup restore, disabled scheduled delivery, re-enable with data intact and no unexpected public publication. Verify all permissions on a live test server before deploying.


### Configured voice meetings

Enable the voice-event option and map ClubVoice to an existing ordinary voice channel. In /klub → Zarządzaj klubem choose Utwórz spotkanie głosowe. Duration is required (15–1440 min); name and start are optional when a date was selected in the enabled availability poll. Without a selected date, enter a future date manually. The organizer must have club management and view/connect access to the configured channel; the bot must have view/connect and Create Events permission. No event is created automatically when the poll closes. The old external-event action remains server-admin-only. Both actions now reserve publication durably before calling Discord; one linked meeting per current reading is allowed. During a pending reservation, changing the reading or choosing a different poll date is blocked. An administrator may recover a pending event by its ID after verifying the marker, creator, guild, channel, type and start, or release the reservation explicitly after checking Discord. To replace a linked event, an administrator must deliberately detach it (ODŁĄCZ); this does not delete the actual Discord event. Existing linked meeting cards keep the recorded start; edits to native events are not synchronized back automatically in this phase. Announcements and reminders are separate optional operations described below; archival publication remains future work. Test voice creation, external legacy operation, permission denial, interruption, recovery, detachment, and disabled settings on a live server before rollout.


### Meeting announcements and reminders

Map the existing ClubAnnouncements text channel. Enable MeetingAnnouncements to allow an organizer to explicitly publish one meeting announcement per linked Discord event. Set MeetingReminderMinutes independently (0 disables; 1–10080 minutes before the event) to allow one automatic public reminder per linked event. No role pings or individual DM subscriptions are involved. Both options default off. The announcement does not depend on the reminder being enabled or vice versa. A reminder is eligible during the 15 minutes after its configured due time, never at or after the event start; after a longer outage it is skipped, rather than producing a late burst. The worker checks once a minute and verifies that the current book, linked event, event status and recorded start remain consistent with Discord. A native event edited or cancelled outside the bot is not announced with stale details.

Each publication is reserved in the database before sending, with a unique marker and a durable reference per event/type after success. No ambiguous send is automatically retried. Server administrators can recover a sent announcement or reminder using its message ID, or explicitly clear the reservation after inspecting the original channel. Recovering a message after remapping requires restoring the original mapping. Disabling features preserves existing cards, reservations and data. A message already in flight can finish; previously sent announcements are not retroactively edited or deleted. Existing public announcement and reminder references count toward the guild card-reference limit. Confirm real event visibility and the intended announcement channel audience before enabling automation. Live acceptance includes opt-in settings, permissions, old/deleted/cancelled events, changed times, repeated manual publication, restart, recovery and no role pings.


### Reading archive (first increment)

Enable ReadingArchive to browse a separate archive of actual club readings in /klub and to allow organizers to import historical books by title, author, month (YYYY-MM) and optional cover URL. The legacy voting history remains unchanged. Enable AutoArchiveReading independently to capture the previous selected book when the next book is selected. Capture uses the matching meeting date, otherwise the recorded poll date, closed round month, or current Warsaw month as fallback. It records only aggregate round counts, not proposer/voter/attendee IDs. A manual historical entry does not invent a meeting or vote total. Duplicate book/month and proposal references are suppressed. At the 500-entry safety limit automatic capture skips rather than blocking selection; manual import reports the limit. Turning archive features off does not delete records. Publication on the existing archive channel, correction/removal, explicit month overrides and final club panel UX remain future work; no public archive messages are emitted yet.


### Archive management and club panel

Organizers can edit metadata (title, author, month, cover) and remove an archive entry after confirmation. Existing aggregate results and meeting information are preserved by edits. Stale controls reject changes by entry revision. Removing an entry does not delete any Discord message or voting history. An explicitly enabled PublishArchive option allows the organizer to publish or refresh the entry on the configured ClubArchive text channel. First publication uses a durable reservation and unique marker; uncertain sends are not retried automatically. An administrator can recover a sent card by message ID or release the reservation after inspecting the original channel. Refresh verifies the original bot author and entry marker. A deleted or moved card is not automatically recreated; channel changes require restoring the original mapping for updates. Editing data does not silently edit public cards; use the explicit refresh action. Existing references are retained on removal and count toward the shared safety limit. No bulk publishing or historical message scanning.

The organizer panel groups actions into rounds/voting, reading/meetings, archive/history and server-administrator-only recovery. Disabled or inapplicable operations are omitted; empty sections remain navigable. The participant dashboard prioritizes the selected reading, cover, meeting and permitted discussion link, then the voting state and voluntary notifications. The configured discussion mapping takes priority over the legacy link. Actual Discord desktop/mobile acceptance is still required.


### Connected Books: author self-service and edition matching

AuthorBookLinks is a separate disabled-by-default option. When enabled, a member with library access can use /biblioteczka → Powiąż własny post z książką or Odłącz własny post. Paste an existing Discord forum post URL and enter title, author and optional ISBN. The bot checks the actual thread owner, guild, current unique forum mapping and both member/bot visibility again before persisting. Members cannot link another author's post, overwrite an existing association, or change the Discord post itself. To change an association, unlink then link it again. Administrators retain their separate existing link management controls. No thread owner ID or content is copied to the association, and author operations do not create an audit record with the member ID. This is shared forum metadata, not a private library entry; deletion of personal library data does not delete the shared association. Disable AuthorBookLinks to stop new author changes, independently of discovery.

MatchBookEditions is a separate disabled-by-default option. Exact ISBN equality remains a match; when two known ISBNs differ, the option allows a match only when normalized title and author are equal. This heuristic does not identify translated titles, series or verified work IDs and can conflate distinct works with identical titles and authors. LinkedDiscovery must still be enabled to show links in private book details, and forum/thread visibility is checked. Archived or uncached posts still need reopening; archive retrieval is not implemented. A message context-menu shortcut (Apps → Powiąż post z książką) opens a private association panel in the author's own existing forum thread, without copying its URL. The command is registered for the guild; disabled settings reject its use, rather than dynamically unregistering it. Only metadata and channel/thread identity are used, not message content. Both the shortcut and library actions enforce the same owner, access, unique mapping and visibility checks. Live acceptance: try own and foreign posts, wrong guild, remapped and inaccessible forums, disabled options and stale controls; verify that no message is created or changed and that different editions are only linked under the opt-in rule.



### From a forum post to the reader's library

PostLibraryShortcut is disabled by default and independent of AuthorBookLinks and LinkedDiscovery. In a linked, visible forum post choose Apps → Zobacz książkę w poście. Any member with library access and live member/bot visibility can open the private book panel and choose Chcę przeczytać. The operation rechecks the current guild, forum mapping, association fingerprint, switch and library access before adding the title, author and optional ISBN to the reader's own TBR. Page count is unknown (0); no catalog cover or page count is invented. Existing duplicates are opened rather than overwritten, retaining status, progress, notes and ratings. No public message, post edit or change to someone else's library occurs. The existing per-reader library limit and personal-operation gate apply. The registered context command can remain visible while disabled but rejects use. As with other actions, changes already in flight may finish; archived uncached posts require reopening. Live Discord acceptance remains outstanding.


### Private discussion discovery by shelf

ShelfDiscussionDiscovery is disabled by default and independent of LinkedDiscovery, AuthorBookLinks and PostLibraryShortcut. In /biblioteczka choose Odkrywaj dyskusje do moich lektur. The private panel defaults to planned books, with reading and all-books filters and five links per page. It reads only the requesting member's library, uses the existing ISBN/title-author matching policy, returns each matching post at most once and checks current guild, configured mapping and member/bot visibility on every render. Matching and visibility are recomputed without persisting a personal recommendation index. No automatic messages, content scanning, other members' private data or spoiler classification. Archived uncached posts remain unavailable until reopened. Turning the option off rejects old controls without deleting associations. Test actual Discord navigation and visibility on mobile and desktop before production.


### Optional public cards in existing forum posts

ThreadBookCards defaults to off and is independent of author linking, shelf discovery and the post-to-library shortcut. An author of a linked post or server administrator with library access can select Apps → Opublikuj kartę książki and confirm in a private panel. The bot checks current mapping, ownership, member/bot visibility, send-in-thread and embed permissions, and rejects archived or locked threads. It publishes only title, author and optional ISBN in that existing thread; no channel creation, role mentions, private library data or content scanning. A durable per-thread reservation precedes sending; at most 500 recorded/pending cards per guild. Subsequent publication updates only the stored bot-authored, marked message; missing messages are not recreated automatically. The optional public button opens a private book panel only if PostLibraryShortcut is enabled, after checking the stored message ID, bot author/marker, guild/thread and association fingerprint. It does not write to the reader's library until a separate deliberate private action. Disabling features stops new use, but leaves old messages intact. Unlinking leaves the old card visible; its button rejects the stale link, and relinking allows explicit refresh. An uncertain first send blocks association changes until an administrator uses Integracje → Odzyskaj kartę postu with the original post URL and actual bot message ID, or USUŃ only after confirming no message was sent. No automatic retries or deletion of public messages. All cards contain shared metadata only; no author ID is persisted. Actual Discord acceptance, including permission checks and recovery, is still required.


### Community 2.0 — opt-in discovery home

CommunityDiscoveryHome is disabled by default. When enabled the existing /spolecznosc entry and main menu open Odkrywaj Oazę, a private dashboard with the current club reading and meeting (only with club access), links to the member's library/profile, shelf discussion discovery if separately enabled, community statistics if allowed, and a tools section containing the legacy social operations. Nothing is deleted or automatically published. CommunityPlaceLinks is independently disabled by default; enabling it exposes configured existing forums/channels, even from the legacy menu. Club destinations additionally require club access. Every listed destination is validated against its expected type and current member/bot visibility and history permissions; duplicate destination IDs are omitted. No private profile data or other members' shelves are read on the dashboard. Disabling the new home restores the old menu. Live desktop/mobile and permission acceptance is still required. Reader profile redesign and directory are next.


### Reader cards and directory

ReaderCards and ReaderDirectory are independent disabled-by-default options. The enhanced private profile card shows a manually entered biography, interests (200 characters) and up to five favorite books (one per line, 100 characters each). These are explicitly provided profile fields, not copies of private library entries. Shared profiles expose these fields only while ReaderCards is enabled; hiding the profile hides all of them. Existing library and statistics consent stays separate. The old visibility controls remain accessible. The directory additionally requires explicit per-user ListInDirectory opt-in, not merely ShareProfile; withdrawing profile consent also clears directory and library consent. The directory only lists available non-bot cached guild members who still have profile access, never other members' private data. Directory pages/selection check current settings and consent; the existing direct profile lookup is independent. Fields persist inside the existing profile, so personal profile export and erasure include them, including restore sanitation. Disabling features preserves fields and consent but stops the associated views and edits. No DMs, public messages or automatic matching are added. Live desktop/mobile acceptance remains required; uncached guild members may be absent from the directory.


### Common readings (opt-in)

CommonReadingDiscovery defaults to off and is independent of directory listing and reader cards. Each participant must explicitly enable ShareCommonReadings as well as sharing their profile and shelves. Hiding either the profile or shelves clears matching consent. Both members need current profile and library access, and candidate membership is checked from the Discord cache. The panel compares concrete titles, not personality or taste scores; it pages through at most ten other consenting readers per query and reports matches only within that page. It uses the configured edition matching policy, excludes abandoned books, and projects only title, author, ISBN and shelf status from the selected owners (no notes, dates, ratings or progress). Consent and access are rechecked after loading before displaying results. No persistent matching index, messages, rankings of users or exposure of nonconsenting shelves. Revocation remains available if the feature is disabled; already viewed results cannot be recalled. The consent is included in existing profile export and erasure. Live acceptance required; cached membership may omit readers.


### Aggregate reading trends

ReadingTrends is an independent disabled-by-default option. Stats → Trendy czytelnicze offers the current calendar year through its last completed month and the preceding calendar year. Each contributor must explicitly consent to ShareReadingTrends in addition to the existing ShareStats consent; neither profile nor shelf sharing is necessary. Revoking ShareStats clears trend consent and withdrawal remains available when the new option is disabled. Only consenting, currently cached non-bot guild members with statistics access contribute. A single bounded-time query returns aggregate buckets, not individual library data, and the consent cohort and access are checked again before rendering. Each month, title-author pair, and author must have at least five distinct contributing readers. Monthly activity counts finished library entries; top ten titles/authors are sorted by distinct readers, never individuals. Blank/suppressed buckets are not zeros. Names are grouped by trimmed, case-folded title and author (not ISBN; database collation and Unicode casing can affect matching). Current partial months are excluded. Results are not a representative survey of the whole server; minimum cohort thresholds reduce disclosure but do not guarantee anonymity against auxiliary knowledge or repeated queries. No automatic publications or persistent trend cache. Verify actual PostgreSQL query and Discord panel before rollout.


### Grouped optional settings and Community 2.0 navigation

Discord's optional setting selector is now split into five categories: club rounds/readings, club meetings/notifications, club archive, books/discussions, and community/profiles. Every existing option belongs to one category; each category has fewer than 25 entries. Admin checks apply to navigation and edits, and category controls reject options belonging to a different category. Older admin option controls still work; saving returns to the matching category. No stored option values or defaults change. The web settings remain independently editable. When the discovery home is enabled, social tools are grouped into reading activities and writing/contests, with a shortcut back to the library (random TBR remains available there and via its existing command; the tools menu preserves a fallback for users with TBR access but without Library access). Older direct commands and routes remain available; when the new home is disabled the original menu remains. No legacy Buddy Read groups or other stored activities are removed. Live mobile/desktop acceptance and hosting rollout remain outstanding.


### Reading Events — Challenges 2.0

AdvancedChallenges is a separate disabled-by-default option under Wydarzenia czytelnicze. The existing quick creator remains. The optional advanced creator accepts exact inclusive dates (yyyy-MM-dd / yyyy-MM-dd), a period of at most one year, and a start no more than one year before/after today; the period must not already have ended. Personal and group challenges can count books or pages. Two additional criteria are personal only: distinct normalized author strings (not individual co-author identities) and distinct dates on which books were completed, not days spent reading. Completion-day targets cannot exceed the period length. The optional list filters show active, upcoming, ended, all or own-created challenges, and progress displays a bar and goal state. Future completion dates are not counted; early closure fixes an upper date cutoff even for a not-yet-started event. Progress is recomputed from library entries and may change if books or group membership change; it is not a permanent achievement snapshot. Existing challenges and participation continue to work after disabling advanced creation/filters. New optional fields are part of existing challenge records and existing export/erasure rules. No automatic messages, new channels, new group participation or individual leaderboard. Live Discord acceptance remains outstanding.


### Bingo 2.0

AdvancedBingo defaults to off and lives under Wydarzenia czytelnicze. Administrators with Bingo access can choose a blank board or editable general, fantasy and 25-cell annual templates. The modal saves exact inclusive dates (same validation as advanced challenges), 9 or 25 unique categories and an explicit Oaza, Night or Paper graphic palette. Existing boards and entries remain valid; templates are only editable before creation, so no change silently invalidates assignments. The list optionally filters active, upcoming and ended boards. The detail has a private completion grid; book selection skips titles already assigned to other cells and future completion dates are rejected by assignment validation. Graphics remain self-contained SVG files with actual catalog covers when supported by the existing bounded downloader, and fallback artwork otherwise. No external publication, no new channels, no new consent or participant tracking. Theme remains stored on the board if the advanced creator is disabled. User entries stay within the existing personal-data export and erasure scope. Live Discord acceptance and visual checks of real exported graphics remain outstanding.
