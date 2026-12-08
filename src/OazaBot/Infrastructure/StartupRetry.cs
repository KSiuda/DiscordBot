namespace OazaBot.Infrastructure;

public static class StartupRetry
{
    public static TimeSpan Delay(int failures) => TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Clamp(failures, 1, 6))));
    public static async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> initialize, ILogger logger, string component, CancellationToken ct, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        int failures = 0;
        wait ??= Task.Delay;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await initialize(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                failures = Math.Min(failures + 1, 6);
                var delay = Delay(failures);
                logger.LogWarning("Startup of {Component} failed ({Type}); retry in {Seconds}s", component, ex.GetType().Name, delay.TotalSeconds);
                await wait(delay, ct);
            }
        }
    }
}
