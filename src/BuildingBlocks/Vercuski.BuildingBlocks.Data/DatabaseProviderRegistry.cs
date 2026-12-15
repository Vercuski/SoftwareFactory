namespace Vercuski.BuildingBlocks.Data;

/// <summary>
/// The database providers an application has opted in to. Each provider package adds an extension
/// method (<c>AddSqlServer</c>, <c>AddPostgreSql</c>, <c>AddMySql</c>).
/// </summary>
public sealed class DatabaseProviderRegistry
{
    private readonly Dictionary<string, IDatabaseProvider> _providers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the platform keys of the registered providers.</summary>
    public IReadOnlyCollection<string> Platforms => _providers.Keys;

    /// <summary>
    /// Registers a provider under its <see cref="IDatabaseProvider.Platform"/> key.
    /// </summary>
    /// <param name="provider">The provider to register.</param>
    /// <returns>This registry, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The platform already has a provider.</exception>
    public DatabaseProviderRegistry Add(IDatabaseProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return _providers.TryAdd(provider.Platform, provider)
            ? this
            : throw new InvalidOperationException($"A database provider for platform '{provider.Platform}' is already registered.");
    }

    /// <summary>
    /// Gets the provider for a platform.
    /// </summary>
    /// <param name="platform">The platform key, for example from configuration.</param>
    /// <returns>The registered provider.</returns>
    /// <exception cref="NotSupportedException">The platform has no provider. The message lists those that do.</exception>
    public IDatabaseProvider GetProvider(string platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);

        return _providers.TryGetValue(platform, out var provider)
            ? provider
            : throw new NotSupportedException(
                $"Database platform '{platform}' is not registered. Registered platforms: "
                + $"{(_providers.Count == 0 ? "none" : string.Join(", ", _providers.Keys))}.");
    }
}
