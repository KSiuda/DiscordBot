# Discord native text search — integration spike (not enabled)

Official contract: https://docs.discord.com/developers/resources/message#search-guild-messages
Query array format: https://docs.discord.com/developers/reference#array-query-strings

Adapter returns only guild, channel, message and author IDs. It never retains content or global counts. Explicit allowlist required, bounded results and response, no redirects or automatic retry; 202 and 429 signal retry delay. Test fixtures use synthetic data and fake HTTP only. No runtime registration or MESSAGE_CONTENT change in this draft.

Before integration: independently verify requester/bot channel permissions before request and again for every result; reject private, age-restricted, unknown and unmapped channels. Check role revocation and active guild enrollment. Use per-user/guild and global rate budgets, honor Retry-After across subsequent requests, no query/token logs or caches. Add independent guild opt-in, operator capability gate, privacy notice and user-triggered UI. Only enable after Discord Developer Portal approval where required and isolated real API/Discord tests. Explicit references must remain available when this API is unavailable. The adapter does not authorize users and must never be directly exposed as a command or public endpoint.
