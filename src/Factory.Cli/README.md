# Factory.Cli

```
factory styles
factory new NAME --style vsca|onion [-o path] [-- extra dotnet new options]
```

Template packs are installed at the versions pinned in `templates.json`, in a private template
folder under `~/.factory` (set `FACTORY_HOME` to move it). Your own `dotnet new` templates are not touched.
