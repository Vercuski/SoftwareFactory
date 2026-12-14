namespace Vercuski.BuildingBlocks.Domain;

/// <summary>
/// Base class for domain entities that define their own key. Use <see cref="Entity{TId}"/> for
/// entities with a single <c>Id</c>.
/// </summary>
public abstract class Entity : IEntity;

/// <summary>
/// Base class for domain entities that are identified by a single <see cref="Id"/>.
/// </summary>
/// <typeparam name="TId">The type of the identifier, for example <see cref="Guid"/>.</typeparam>
public abstract class Entity<TId> : Entity
    where TId : notnull
{
    /// <summary>
    /// Gets the identifier. Only the entity itself assigns it, typically in a factory method. EF Core
    /// and Dapper can still set it when they load a row, because both write to non-public setters.
    /// </summary>
    public TId Id { get; protected set; } = default!;
}
