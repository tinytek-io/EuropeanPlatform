using Microsoft.AspNetCore.Routing;

namespace SharedKernel.Endpoints;

[UsedImplicitly(ImplicitUseTargetFlags.WithInheritors)]
public interface IEndpoints
{
    void MapEndpoints(IEndpointRouteBuilder routes);
}
