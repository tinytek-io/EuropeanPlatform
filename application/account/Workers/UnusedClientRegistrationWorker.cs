using Account.Features.AuthorizationServer.ClientRegistrations;

namespace Account.Workers;

/// <summary>
///     On Worker startup, removes the client registrations nobody ever allowed (see
///     <see cref="UnusedClientRegistrations" />). A single pass per start, like the other workers: the Worker scales
///     to zero, so a timer would never tick.
/// </summary>
public sealed class UnusedClientRegistrationWorker(IServiceProvider serviceProvider, ILogger<UnusedClientRegistrationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        using var scope = serviceProvider.CreateScope();
        var removed = await scope.ServiceProvider.GetRequiredService<UnusedClientRegistrations>().RemoveAsync(cancellationToken);
        logger.LogInformation("Removed {Count} unused client registrations", removed);
    }
}
