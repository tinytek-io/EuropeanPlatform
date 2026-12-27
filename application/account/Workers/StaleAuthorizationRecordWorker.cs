using Account.Features.AuthorizationServer.Shared;

namespace Account.Workers;

/// <summary>
///     On Worker startup, removes the used tokens and revoked grants the authorization server no longer needs (see
///     <see cref="StaleAuthorizationRecords" />). A single pass per start, like the other workers: the Worker scales
///     to zero, so a timer would never tick. A pass that fails is logged and left to the next start.
/// </summary>
public sealed class StaleAuthorizationRecordWorker(IServiceProvider serviceProvider, ILogger<StaleAuthorizationRecordWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = serviceProvider.CreateScope();
            var (tokens, grants) = await scope.ServiceProvider.GetRequiredService<StaleAuthorizationRecords>().RemoveAsync(cancellationToken);
            logger.LogInformation("Removed {Tokens} stale tokens and {Grants} stale grants", tokens, grants);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // An exception that escapes a background service stops the whole Worker, and with it every other pass.
            // Nothing is lost by skipping this one: the next start removes the same records.
            logger.LogError(exception, "Removing stale tokens and grants failed");
        }
    }
}
