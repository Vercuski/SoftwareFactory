# Developer portal

`src/Factory.Portal` is a small web app for finding the factory's services, seeing how far each one has drifted from
the factory, and creating new ones. It is an ASP.NET Core Blazor app with server-rendered pages, and it reads
everything from GitHub, so it has no database.

It has three pages:

| Page | What it shows |
| --- | --- |
| **Services** (`/`) | The repositories in one GitHub account that have a `catalog-info.yaml` at their root, with the style, template version (flagged when it is older than the factory's pin), lifecycle and owner of each. The other repositories are listed underneath. |
| **Service** (`/services/{repository}`) | The service's catalog entry and its scorecard (below). It works for any repository in the account, so it also says what a repository is missing to be a service. |
| **Create a service** (`/create`) | A form per style, built from `templates.json`: a name and every template option with its allowed values. It creates the service with the same code as `factory new`, including its `catalog-info.yaml`, and downloads it as a zip. |

## The catalog entry

A service is a repository with a `catalog-info.yaml` in [Backstage's Component format](https://backstage.io/docs/features/software-catalog/descriptor-format),
so that Backstage could read the same files later. `factory new`, the MCP server's `new_service` and the portal write
one into every new service (`factory new --no-catalog` leaves it out); the templates themselves do not, so they stay
usable on their own. For example:

```yaml
apiVersion: backstage.io/v1alpha1
kind: Component
metadata:
  name: shop-orders
  title: Shop.Orders
  description: "Vertical Slice + Clean Architecture service created by the Software Factory."
  annotations:
    vercuski.dev/factory-style: vsca
    vercuski.dev/template: Vercuski.Vertical_Slice-Clean_Architecture.Templates
    vercuski.dev/template-version: "3.5.3.1"
    vercuski.dev/template-options: "--ci github --agents claude"
  tags:
    - dotnet
    - vsca
spec:
  type: service
  lifecycle: experimental
  owner: unknown
```

Commit it with the service, and set `spec.owner` (for example `user:default/vercuski` or `group:default/shop`). For a
service created before the factory wrote this file, add one by hand with the style and the template version it came
from. A file with several entities (separated by `---`) is fine: the portal reads the first `Component`.

## The scorecard

Each check passes, warns or fails, with a one-line reason.

| Check | Passes when | Warns when | Fails when |
| --- | --- | --- | --- |
| Catalog entry | `catalog-info.yaml` is a valid Component with an owner | `spec.owner` is still `unknown` | the file is missing or is not a Component |
| Template version | it was created from the version `templates.json` pins (or a newer one) | it is older than the pin, or unknown | its style is not in the factory |
| Continuous integration | the latest completed workflow run on the default branch succeeded | it was cancelled or skipped, or nothing has run | it failed or timed out |
| Factory workflows | `.github/workflows/pipeline.yml` calls the newest factory release tag | it calls an older tag or a branch, or there is no pipeline | it calls different factory versions in different jobs |
| Agent instructions | the repository has an `AGENTS.md` | it has none | |
| Scan exceptions | every `.trivyignore` entry has an `exp:` date that has not passed (or there is no file) | an entry has no `exp:` date | an entry's date has passed |

The newest factory release is the highest `vX.Y.Z` tag of the factory repository, because that is what a pipeline
pins. The checks are in `Scorecards/Scorecard.cs`, apart from the pages, and are tested on their own.

## Settings

| Setting | Environment variable | Default | What it does |
| --- | --- | --- | --- |
| `Portal:GitHub:Owner` | `Portal__GitHub__Owner` | `Vercuski` | The user or organization whose repositories are listed |
| `Portal:GitHub:Token` | `Portal__GitHub__Token` | none | A GitHub token (see below) |
| `Portal:FactoryRepository` | `Portal__FactoryRepository` | `Vercuski/SoftwareFactory` | The repository whose workflows and tags the scorecard compares with |
| `Portal:CacheMinutes` | `Portal__CacheMinutes` | `10` | How long GitHub's answers are kept; each page has a **Read again** link |

Without a token the portal reads public repositories only, and GitHub allows 60 requests an hour. Listing the
services takes one request for the account and one per repository; a service page takes about six. When the limit
is used up, the pages say when it resets. A token raises the limit to 5,000 an hour and lists the private
repositories it can read: a fine-grained token with read-only access to metadata, contents and actions is enough.
Keep it out of `appsettings.json`: use user secrets locally or an environment variable in a deployment.

## Run it locally

You need the .NET 11 SDK. From the repository root:

```powershell
dotnet run --project src/Factory.Portal
```

It listens on http://localhost:5000. To use a token:

```powershell
dotnet user-secrets set Portal:GitHub:Token <token> --project src/Factory.Portal
```

Creating a service runs `dotnet new` on the machine the portal runs on, and installs each pinned template pack under
`~/.factory` the first time (`FACTORY_HOME` moves it), like `factory new`.

## Deploy it

The portal is published as a container image, like the services:

```powershell
dotnet publish src/Factory.Portal -c Release -t:PublishContainer -p:ContainerImageTag=local
```

The image is based on the .NET SDK image rather than the ASP.NET Core one, because creating a service needs
`dotnet new`; it is about 1.3 GB. It runs as the non-root `app` user and listens on port 8080, with a health
endpoint at `/health`.

[`deploy/portal/docker-compose.yml`](../deploy/portal/docker-compose.yml) runs it on one Docker host. It keeps
`/home/app` in a volume, so the installed template packs and the keys that sign the create form survive a new
deployment. It takes the image from `PORTAL_IMAGE` and `IMAGE_TAG`, which is how the factory's
[`deploy-compose.yml`](delivery-pipeline.md) workflow passes them, so the portal can be deployed with the same
pipeline as a service.

The portal has no sign-in yet. Reach it only from a network you trust, or put it behind a reverse proxy that
authenticates and terminates TLS.

## Not yet

- Signing in (with GitHub), so the portal can run where others can reach it.
- Creating the GitHub repository for a new service and pushing it, instead of downloading a zip.
- Showing the scorecard on the services page for all services at once (it needs about six requests per service, so
  it needs a token and a longer cache).
