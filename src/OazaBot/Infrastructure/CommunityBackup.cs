namespace OazaBot.Infrastructure;

// Version 1 backups are accepted; version 2 additionally retains per-owner high-water marks.
public sealed record CommunityBackup(int Version, ulong GuildId, DateTimeOffset Created, CommunityData Community, ulong[] Channels, Dictionary<ulong, int>? LibraryNextIds = null);
