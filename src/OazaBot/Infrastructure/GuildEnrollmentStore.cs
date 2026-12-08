using System.Globalization;
using Npgsql;

namespace OazaBot.Infrastructure;

public sealed record GuildEnrollment(ulong Id, bool Enabled);
public static class GuildEnrollmentRules
{
    public const int MaxActive = 10, MaxRetained = 50;
    public static void Validate(ulong primary, IReadOnlyCollection<GuildEnrollment> rows)
    {
        if (primary == 0 || rows.Any(x => x.Id == 0) || rows.Select(x => x.Id).Distinct().Count() != rows.Count ||
            !rows.Any(x => x.Id == primary && x.Enabled) || rows.Count > MaxRetained || rows.Count(x => x.Enabled) > MaxActive)
            throw new InvalidDataException("Invalid guild enrollment state.");
    }
    public static void RequireChange(ulong primary, IReadOnlyCollection<GuildEnrollment> rows, ulong id, bool enabled, bool joined)
    {
        Validate(primary, rows);
        if (id == 0 || id == primary && !enabled)
            throw new ArgumentException("Nie można dezaktywować głównego serwera.");
        var existing = rows.SingleOrDefault(x => x.Id == id);
        if (!enabled && existing is null)
            throw new ArgumentException("Serwer nie został wcześniej autoryzowany.");
        if (enabled && !joined)
            throw new ArgumentException("Najpierw zaproś bota na serwer i poczekaj na połączenie Discord.");
        if (enabled && existing?.Enabled != true && rows.Count(x => x.Enabled) >= MaxActive)
            throw new ArgumentException("Limit aktywnych serwerów: " + MaxActive + ".");
        if (enabled && existing is null && rows.Count >= MaxRetained)
            throw new ArgumentException("Limit zachowanych zakresów: " + MaxRetained + ". Skontaktuj się z operatorem magazynu.");
    }
}
// Single application instance, one serialized registry writer. The primary row is the migration marker;
// legacy environment IDs are imported only once, never allowed to reactivate a paused guild.
public sealed class GuildEnrollmentStore(string connection, ulong primary)
{
    private string Scope => primary.ToString(CultureInfo.InvariantCulture);
    private static string Key(ulong id) => id.ToString(CultureInfo.InvariantCulture);
    public Task<GuildEnrollment[]> InitializeAsync(ulong[] seed, CancellationToken ct = default) => InitializeAsync(() => seed, ct);
    public async Task<GuildEnrollment[]> InitializeAsync(Func<ulong[]> seed, CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        await using (var schema = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS oazabot_guild_enrollments_v1(
                installation text NOT NULL,guild text NOT NULL,enabled boolean NOT NULL,
                PRIMARY KEY(installation,guild)
            )
            """, db, tx))
            await schema.ExecuteNonQueryAsync(ct);
        var rows = await ReadAsync(db, tx, ct);
        if (rows.Length == 0)
        {
            foreach (var id in seed().Distinct())
                await WriteAsync(db, tx, id, true, ct);
            rows = await ReadAsync(db, tx, ct);
        }
        GuildEnrollmentRules.Validate(primary, rows);
        await tx.CommitAsync(ct);
        return rows;
    }
    private async Task<GuildEnrollment[]> ReadAsync(NpgsqlConnection db, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT guild,enabled FROM oazabot_guild_enrollments_v1 WHERE installation=@scope", db, tx);
        cmd.Parameters.AddWithValue("scope", Scope);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<GuildEnrollment>();
        while (await reader.ReadAsync(ct))
        {
            if (!ulong.TryParse(reader.GetString(0), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                throw new InvalidDataException("Invalid guild enrollment ID.");
            rows.Add(new(id, reader.GetBoolean(1)));
        }
        return rows.OrderBy(x => x.Id).ToArray();
    }
    private async Task WriteAsync(NpgsqlConnection db, NpgsqlTransaction tx, ulong id, bool enabled, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("INSERT INTO oazabot_guild_enrollments_v1(installation,guild,enabled) VALUES (@scope,@guild,@enabled) ON CONFLICT (installation,guild) DO UPDATE SET enabled=EXCLUDED.enabled", db, tx);
        cmd.Parameters.AddWithValue("scope", Scope);
        cmd.Parameters.AddWithValue("guild", Key(id));
        cmd.Parameters.AddWithValue("enabled", enabled);
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task SetAsync(ulong id, bool enabled, bool joined, CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var rows = await ReadAsync(db, tx, ct);
        GuildEnrollmentRules.RequireChange(primary, rows, id, enabled, joined);
        await WriteAsync(db, tx, id, enabled, ct);
        await tx.CommitAsync(ct);
    }
}
