# Software Factory: Event-Driven Architecture

A [Spec Kit](https://github.com/github/spec-kit) preset for services generated from the Software Factory's eda template (Event-Driven Architecture).
It replaces the constitution template with one that adopts the service's `AGENTS.md` as its rules, fills in the
plan's Technical Context for .NET 11, and names the service's skills in the tasks template's Path Conventions.

Install it in an initialized Spec Kit project (`specify init --here --integration <agent>`):

```
specify preset add --from https://github.com/Vercuski/SoftwareFactory/releases/download/<tag>/factory-eda.zip
```

Then run `/speckit-constitution` in the agent. Requires Spec Kit 1.4.8 or later, and Python 3 with PyYAML for
its scripts. See [the presets overview](../README.md).
