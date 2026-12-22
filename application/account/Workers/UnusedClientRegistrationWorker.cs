using Account.Features.AuthorizationServer.ClientRegistrations;

namespace Account.Workers;

/// <summary>
///     On Worker startup, removes the client registrations nobody ever allowed (see
///     <see cref="UnusedClientRegistrations" />). A single pass per start, like the other workers: the Worker scales
///     to zero, so a timer would never tick. A pass that fails is logged and left to the next start.
/// </summary>
public sealed class UnusedClientRegistrationWorker(IServiceProvider serviceProvider, ILogger<UnusedClientRegistrationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = serviceProvider.CreateScope();
            var removed = await scope.ServiceProvider.GetRequiredService<UnusedClientRegistrations>().RemoveAsync(cancellationToken);
            logger.LogInformation("Removed {Count} unused client registrations", removed);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // An exception that escapes a background service stops the whole Worker, and with it every other pass.
            // Nothing is lost by skipping this one: the next start removes the same registrations.
            logger.LogError(exception, "Removing unused client registrations failed");
        }
    }
}
