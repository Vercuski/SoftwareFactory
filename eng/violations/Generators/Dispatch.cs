// Each line marked "expect" must report that diagnostic, and no other line may report one.
namespace Violations.Application
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Extensions.DependencyInjection;
    using Vercuski.BuildingBlocks.Generators;

    public interface IAppRequest<out TResponse> { }
    public interface IRequestHandler<in TRequest, TResponse> { Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken); }

    public sealed record CreateThingRequest(string Name) : IAppRequest<int>;
    public sealed record DeleteThingRequest(int Id) : IAppRequest<bool>;                              // expect VBB0102

    internal sealed class CreateThingHandler : IRequestHandler<CreateThingRequest, int>                 // expect VBB0103
    {
        public Task<int> Handle(CreateThingRequest request, CancellationToken cancellationToken) => Task.FromResult(1);
    }

    internal sealed class SecondCreateThingHandler : IRequestHandler<CreateThingRequest, int>           // expect VBB0103
    {
        public Task<int> Handle(CreateThingRequest request, CancellationToken cancellationToken) => Task.FromResult(2);
    }

    internal static partial class Wiring
    {
        [GenerateDispatch(typeof(IRequestHandler<,>))]
        private static partial Task<TResponse> Dispatch<TResponse>(IServiceProvider services, IAppRequest<TResponse> request, CancellationToken cancellationToken);

        [GenerateDispatch(typeof(IDisposable))]
        private static partial Task<TResponse> Broken<TResponse>(IServiceProvider services, IAppRequest<TResponse> request, CancellationToken cancellationToken); // expect VBB0101

        [RegisterImplementations(typeof(IRequestHandler<,>))]
        private static partial void AddHandlers(IServiceCollection services, int extra);                // expect VBB0001
    }
}
