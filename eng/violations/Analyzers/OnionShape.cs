// Each line marked "expect" must report that diagnostic, and no other line may report one.
namespace Violations.Application.Abstractions
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    public interface IAppRequest<out TResponse> { }
    public interface ICommandRequest<out TResponse> : IAppRequest<TResponse> { }
    public interface IQueryRequest<out TResponse> : IAppRequest<TResponse> { }
    public interface IRequestHandler<in TRequest, TResponse> { Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken); }
    public interface ICommandHandler<in TRequest, TResponse> : IRequestHandler<TRequest, TResponse> { }
    public interface IQueryHandler<in TRequest, TResponse> : IRequestHandler<TRequest, TResponse> { }
    public interface IPipelineBehavior<in TRequest, TResponse> { Task<TResponse> Handle(TRequest request, Func<Task<TResponse>> next, CancellationToken cancellationToken); }
    public interface ICommandDbContext { }
    public interface IQueryDbContext { }
}

namespace Violations.Application.Actions.Things
{
    using System.Threading;
    using System.Threading.Tasks;
    using Violations.Application.Abstractions;

    public sealed record CreateThingRequest(string Name) : ICommandRequest<int>;
    public sealed record GetThingRequest(int Id) : IQueryRequest<string>;

    internal class CreateThingHandler(ICommandDbContext db) : ICommandHandler<CreateThingRequest, int>   // expect VBB1004
    {
        public Task<int> Handle(CreateThingRequest request, CancellationToken cancellationToken) => Task.FromResult(db is null ? 0 : 1);
    }

    internal sealed class CreateThing(ICommandDbContext db) : ICommandHandler<CreateThingRequest, int>   // expect VBB1006
    {
        public Task<int> Handle(CreateThingRequest request, CancellationToken cancellationToken) => Task.FromResult(db is null ? 0 : 2);
    }

    internal sealed class GetThingHandler(ICommandDbContext db) : IQueryHandler<GetThingRequest, string> // expect VBB1007
    {
        public Task<string> Handle(GetThingRequest request, CancellationToken cancellationToken) => Task.FromResult(db.ToString()!);
    }

    internal static class Cache
    {
        public static object Make() => new Violations.Infrastructure.MemoryCache();               // expect VBB1001
    }
}

namespace Violations.Infrastructure
{
    public sealed class MemoryCache { }
}
