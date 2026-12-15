using Factory.Sample.Application.Abstractions;
using Vercuski.BuildingBlocks.Generators;

namespace Factory.Sample.Application;

/// <summary>
/// Sends requests through a dispatch table that the generator writes at compile time: no MakeGenericType, no
/// dynamic, nothing for trimming or native AOT to lose.
/// </summary>
internal sealed partial class Sender(IServiceProvider services) : ISender
{
    public Task<TResponse> Send<TResponse>(IAppRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Dispatch(services, request, cancellationToken);
    }

    [GenerateDispatch(typeof(IRequestHandler<,>), BehaviorType = typeof(IPipelineBehavior<,>))]
    private static partial Task<TResponse> Dispatch<TResponse>(IServiceProvider services, IAppRequest<TResponse> request, CancellationToken cancellationToken);
}
