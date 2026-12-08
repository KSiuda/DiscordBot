using System.Globalization;
using Npgsql;

namespace OazaBot.Infrastructure.Persistence;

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
