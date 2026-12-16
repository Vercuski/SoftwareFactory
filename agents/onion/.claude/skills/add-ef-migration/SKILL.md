---
name: add-ef-migration
description: Add an EF Core migration to this onion service after changing an entity or its mapping. Use when the database schema changes.
---

# Add an EF Core migration

1. Change the entity in `<Service>.Domain/Entities` (data annotations such as `[Key]` and `[MaxLength]`), or add an
   `IEntityTypeConfiguration<TEntity>` in `<Service>.Persistence`: the contexts apply every configuration in the
   Persistence assembly.
2. Make sure the EF Core tools are available: `dotnet tool install --global dotnet-ef` once, or a local tool
   manifest. The EF Core design package is referenced by `<Service>.Persistence`; if `dotnet ef` reports that the
   startup project does not reference it, add `Microsoft.EntityFrameworkCore.Design` (with
   `PrivateAssets="all"`) to `<Service>.Presentation.API` as well.
3. From the solution folder:

   ```
   dotnet ef migrations add <Name> --context CommandDbContext --output-dir Migrations --project <Service>.Persistence --startup-project <Service>.Presentation.API
   ```

   Name it for the change (`AddInvoiceDueDate`). Migrations belong to the command (write) context.
4. Read the generated migration: column types, lengths, nullability, and nothing dropped by accident. Never edit a
   migration that has already been applied anywhere; add a new one.
5. Build and test. The tests create their schema with `EnsureCreated`, so they do not prove the migration runs;
   apply it to a local database with `dotnet ef database update` (same `--project` and `--startup-project`) when
   one is available.
