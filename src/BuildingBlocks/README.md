# Vercuski.BuildingBlocks

Small shared packages for .NET services, taken from the `Vercuski.OnionArch.Templates` and
`Vercuski.Vertical_Slice-Clean_Architecture.Templates` templates. They target .NET 11, and you can use them
without the templates.

| Package | Contains |
| --- | --- |
| `Vercuski.BuildingBlocks.Domain` | `IEntity`, `Entity` and `Entity<TId>` |
| `Vercuski.BuildingBlocks.AspNetCore` | Correlation IDs, application version, JSON health check responses |
| `Vercuski.BuildingBlocks.Data` | Separate read and write connections, and a health check for both |
| `Vercuski.BuildingBlocks.Data.SqlServer` | SQL Server provider (`MSSQL`) |
| `Vercuski.BuildingBlocks.Data.PostgreSql` | PostgreSQL provider (`PostgreSQL`) |
| `Vercuski.BuildingBlocks.Data.MySql` | MySQL and MariaDB provider (`MySQL`) |
| `Vercuski.BuildingBlocks.Generators` | Source generators: compile-time service registration and a reflection-free request dispatcher |
| `Vercuski.BuildingBlocks.Analyzers` | Roslyn analyzers, with code fixes, for layer, slice, sealing, naming and port rules |

## Web application

```csharp
builder.Services.AddCorrelationId();
builder.Services.AddApplicationVersion(typeof(Program).Assembly);
builder.Services.AddHealthChecks().AddChecksFromAssembly(typeof(Program).Assembly);

var app = builder.Build();
app.UseCorrelationId(); // first, so that error responses carry the ID too
app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthCheckResponseWriter.WriteAsync });
```

A valid `X-Correlation-Id` request header is reused; otherwise a new ID is generated. Inject
`CorrelationIdAccessor` to read it.

## Read and write databases

```csharp
var providers = new DatabaseProviderRegistry().AddSqlServer().AddPostgreSql();

builder.Services.AddReadWriteDatabase(
    builder.Configuration,
    queryProvider: providers.GetProvider("PostgreSQL"),
    commandProvider: providers.GetProvider("MSSQL"));
builder.Services.AddHealthChecks().AddReadWriteDatabase();
```

```json
{
  "ConnectionStrings": {
    "QueryDbConnection": "...",
    "CommandDbConnection": "..."
  }
}
```

Both connection strings are required, and can point at the same database. Inject
`IDbReadOnlyConnectionFactory` or `IDbWriteConnectionFactory` to open connections, for example with Dapper.
To support another engine, implement `IDatabaseProvider`.

## Generators and analyzers

Both are development dependencies that run in the compiler; neither adds anything at run time. The generators
do nothing until a partial method opts in:

```csharp
public static partial class SliceInfrastructure
{
    [RegisterImplementations(typeof(IEndpoint), Lifetime = RegistrationLifetime.Singleton)]
    [RegisterImplementations(typeof(IValidator<>))]
    public static partial IServiceCollection AddSlices(this IServiceCollection services);
}

internal sealed partial class Sender(IServiceProvider services) : ISender
{
    public Task<TResponse> Send<TResponse>(IAppRequest<TResponse> request, CancellationToken cancellationToken = default) =>
        Dispatch(services, request, cancellationToken);

    [GenerateDispatch(typeof(IRequestHandler<,>), BehaviorType = typeof(IPipelineBehavior<,>))]
    private static partial Task<TResponse> Dispatch<TResponse>(IServiceProvider services, IAppRequest<TResponse> request, CancellationToken cancellationToken);
}
```

The analyzers are configured in `.editorconfig`:

```ini
[*.cs]
vbb_layers = Domain > Application > Infrastructure > Presentation
vbb_forbidden_namespaces = Domain: Microsoft.EntityFrameworkCore | Dapper
```

Every diagnostic, option and default is described in
[docs/generators-analyzers.md](https://github.com/Vercuski/SoftwareFactory/blob/main/docs/generators-analyzers.md).
