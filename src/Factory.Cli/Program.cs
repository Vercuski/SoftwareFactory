using Factory.Cli;
using Factory.Core;

// Help needs no catalog, so it does not wait for the network.
StyleCatalog catalog;
if (args is ["new" or "styles", ..])
{
    LoadedCatalog loaded = await LiveStyleCatalog.LoadAsync();
    if (loaded.Problem is not null)
    {
        Console.Error.WriteLine($"error: {loaded.Problem}");
        return 1;
    }

    catalog = loaded.Catalog;
}
else
{
    catalog = StyleCatalog.Empty;
}

switch (CommandLine.Parse(args, catalog))
{
    case NewCommand command:
        return (await TemplateRunner.CreateAsync(command.Style, command.Name, command.Output, command.ExtraArguments, capture: false, command.CatalogInfo))
            .ExitCode;

    case StylesCommand:
        if (catalog.Styles.Count == 0)
        {
            Console.WriteLine(StyleCatalog.NothingRegistered);
        }

        foreach (Style style in catalog.Styles)
        {
            Console.WriteLine($"{style.Key}  {style.Name}");
            Console.WriteLine($"  {style.Description}");
            Console.WriteLine($"  Template: {style.PackageId} {style.Version}");
            foreach (StyleOption option in style.Options)
            {
                Console.WriteLine($"    {option.Name,-18} {option.Values} (default: {option.Default})");
            }

            Console.WriteLine();
        }

        return 0;

    case InvalidCommand invalid:
        Console.Error.WriteLine($"error: {invalid.Message}");
        Console.Error.WriteLine();
        Console.Error.WriteLine(CommandLine.Usage);
        return 2;

    default:
        Console.WriteLine(CommandLine.Usage);
        return 0;
}
