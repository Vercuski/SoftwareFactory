using Factory.Cli;
using Factory.Core;

StyleCatalog catalog = StyleCatalog.Load();

switch (CommandLine.Parse(args, catalog))
{
    case NewCommand command:
        return (await TemplateRunner.CreateAsync(command.Style, command.Name, command.Output, command.ExtraArguments, capture: false, command.CatalogInfo))
            .ExitCode;

    case StylesCommand:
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
