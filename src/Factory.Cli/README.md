# Factory.Cli

```
factory styles
factory new NAME --style STYLE [-o path] [--no-catalog] [-- extra dotnet new options]
```

`factory new` also writes `catalog-info.yaml`, the service's entry in the software catalog, which the factory's
[portal](../../docs/portal.md) reads. `--no-catalog` leaves it out.

The styles are the templates registered in the portal, read from `http://localhost:5000/templates/catalog.json`. Set
`FACTORY_CATALOG` to another portal's https address with that path, or to a file with the same JSON. Without either, the
command stops with an error.

Template packs are installed at the versions registered there, in a private template
folder under `~/.factory` (set `FACTORY_HOME` to move it). Your own `dotnet new` templates are not touched.
