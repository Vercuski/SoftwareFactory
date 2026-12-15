namespace Factory.Sample.Application.Abstractions;

/// <summary>A request that a single handler answers with <typeparamref name="TResponse"/>.</summary>
public interface IAppRequest<out TResponse>;

/// <summary>A request that changes state.</summary>
public interface ICommandRequest<out TResponse> : IAppRequest<TResponse>;

/// <summary>A request that only reads.</summary>
public interface IQueryRequest<out TResponse> : IAppRequest<TResponse>;

/// <summary>Handles one request type.</summary>
public interface IRequestHandler<in TRequest, TResponse>
    where TRequest : IAppRequest<TResponse>
{
    /// <summary>Handles the request.</summary>
    Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken);
}

/// <summary>Handles a command.</summary>
public interface ICommandHandler<in TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
    where TRequest : ICommandRequest<TResponse>;

/// <summary>Handles a query.</summary>
public interface IQueryHandler<in TRequest, TResponse> : IRequestHandler<TRequest, TResponse>
    where TRequest : IQueryRequest<TResponse>;

/// <summary>Runs around every handler of its request type; the first registered runs outermost.</summary>
public interface IPipelineBehavior<in TRequest, TResponse>
{
    /// <summary>Runs the behavior; call <paramref name="continuation"/> to continue.</summary>
    Task<TResponse> Handle(TRequest request, Func<Task<TResponse>> continuation, CancellationToken cancellationToken);
}

/// <summary>Sends a request to its handler.</summary>
public interface ISender
{
    /// <summary>Sends <paramref name="request"/> through the pipeline to its handler.</summary>
    Task<TResponse> Send<TResponse>(IAppRequest<TResponse> request, CancellationToken cancellationToken = default);
}
