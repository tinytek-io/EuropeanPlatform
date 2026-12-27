using Account.Features.AuthorizationServer.Shared;
using Account.Features.Users.Domain;
using JetBrains.Annotations;
using SharedKernel.Cqrs;
using SharedKernel.Domain;
using SharedKernel.ExecutionContext;
using SharedKernel.Telemetry;

namespace Account.Features.Users.Commands;

[PublicAPI]
public sealed record DeleteUserCommand(UserId Id) : ICommand, IRequest<Result>;

public sealed class DeleteUserHandler(IUserRepository userRepository, ClientConnections clientConnections, IExecutionContext executionContext, ITelemetryEventsCollector events)
    : IRequestHandler<DeleteUserCommand, Result>
{
    public async Task<Result> Handle(DeleteUserCommand command, CancellationToken cancellationToken)
    {
        if (executionContext.UserInfo.Id == command.Id) return Result.Forbidden("You cannot delete yourself.");

        if (executionContext.UserInfo.Role != nameof(UserRole.Owner))
        {
            return Result.Forbidden("Only owners are allowed to delete other users.");
        }

        var user = await userRepository.GetByIdAsync(command.Id, cancellationToken);
        if (user is null) return Result.NotFound($"User with id '{command.Id}' not found.");

        // A deleted user can no longer sign in, so the AI clients the user connected are disconnected at once.
        await clientConnections.RevokeAllAsync([user.Id], cancellationToken);

        userRepository.Remove(user);
        events.CollectEvent(new UserDeleted(user.Id));

        return Result.Success();
    }
}
