using System.Globalization;

internal static class TestEnvironment
{
    public static string RequirePostgres()
    {
        var connection = Environment.GetEnvironmentVariable("OAZA_TEST_POSTGRES");

        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException("Set OAZA_TEST_POSTGRES to an isolated, disposable PostgreSQL test database.");
        }

        return connection;
    }

    public static int RequireSoakDuration()
    {
        var value = Environment.GetEnvironmentVariable("OAZA_SOAK_SECONDS");

        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            seconds is < 1 or > 86400)
        {
            throw new InvalidOperationException("Set OAZA_SOAK_SECONDS to a duration between 1 and 86400 seconds.");
        }

        return seconds;
    }
}
