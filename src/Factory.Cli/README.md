# Factory.Cli

```
factory styles
factory new NAME --style vsca|onion|eda [-o path] [--no-catalog] [-- extra dotnet new options]
```

`factory new` also writes `catalog-info.yaml`, the service's entry in the software catalog, which the factory's
[portal](../../docs/portal.md) reads. `--no-catalog` leaves it out.

Template packs are installed at the versions pinned in `templates.json`, in a private template
folder under `~/.factory` (set `FACTORY_HOME` to move it). Your own `dotnet new` templates are not touched.
