# Factory.Cli

```
factory styles
factory new NAME --style STYLE [-o path] [--no-catalog] [-- extra dotnet new options]
```

`factory new` also writes `catalog-info.yaml`, the service's entry in the software catalog, which the factory's
[portal](../../docs/portal.md) reads. `--no-catalog` leaves it out.

The styles come from the factory repository's current `templates.json`, or from the copy built into the command when that
cannot be read. Set `FACTORY_CATALOG` to another https address, a file, or `embedded` (the built-in copy).

Template packs are installed at the versions pinned in `templates.json`, in a private template
folder under `~/.factory` (set `FACTORY_HOME` to move it). Your own `dotnet new` templates are not touched.
