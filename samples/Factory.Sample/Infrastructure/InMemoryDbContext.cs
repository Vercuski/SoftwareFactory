using System.Collections.Concurrent;
using Factory.Sample.Application.Abstractions;
using Factory.Sample.Domain;

namespace Factory.Sample.Infrastructure;

/// <summary>Both ports over one in-memory store, standing in for a database.</summary>
internal sealed class InMemoryDbContext : ICommandDbContext, IQueryDbContext
{
    private readonly ConcurrentDictionary<int, Order> _orders = new();
    private int _nextId;

    public int Add(string sku, int quantity)
    {
        var id = Interlocked.Increment(ref _nextId);
        _orders[id] = Order.Create(id, sku, quantity);
        return id;
    }

    public Order? Find(int id) => _orders.GetValueOrDefault(id);
}

/// <summary>Registers the infrastructure layer.</summary>
public static class DependencyInjection
{
    /// <summary>Adds the in-memory store behind both ports.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<InMemoryDbContext>();
        services.AddSingleton<ICommandDbContext>(provider => provider.GetRequiredService<InMemoryDbContext>());
        services.AddSingleton<IQueryDbContext>(provider => provider.GetRequiredService<InMemoryDbContext>());
        return services;
    }
}
