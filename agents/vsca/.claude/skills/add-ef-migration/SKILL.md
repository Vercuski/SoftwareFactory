---
name: add-ef-migration
description: Add an EF Core migration to this vsca service after changing an entity or its configuration. Use when the database schema changes.
---

# Add an EF Core migration

Only an EF Core service has migrations; a Dapper service (`IDbReadOnlyConnectionFactory`) manages its schema
with SQL scripts instead.

1. Change the entity in `<Service>.Domain/Entities` and its mapping in
   `<Service>.Infrastructure/Persistence/Configurations/<Entity>Configuration.cs` (max lengths from the entity's
   constants, indexes, keys). There is no `DbSet` to add: the contexts apply every configuration in the
   Infrastructure assembly, and handlers reach an entity with `Set<TEntity>()`.
2. Make sure the EF Core tools are available: `dotnet tool install --global dotnet-ef` once, or a local tool
   manifest.
3. From the solution folder:

   ```
   dotnet ef migrations add <Name> --context CommandDbContext --output-dir Persistence/Migrations --project <Service>.Infrastructure --startup-project <Service>.Presentation.API
   ```

   Name it for the change (`AddOrderStatus`), not `Update1`. Migrations belong to the command (write) context.
4. Read the generated migration: check column types, lengths, nullability and that nothing is dropped by
   accident. Never edit a migration that has already been applied anywhere; add a new one.
5. Build and test. The tests create their schema with `EnsureCreated`, so they do not prove the migration runs;
   apply it to a local database with `dotnet ef database update` (same `--project` and `--startup-project`) when
   one is available.
