# Developer portal

`src/Factory.Portal` is a small web app for finding the factory's services, seeing how far each one has drifted from
the factory, and creating new ones. It is an ASP.NET Core Blazor app with server-rendered pages. It reads the services
from GitHub, and keeps their configuration values in a [SQL Server database](#the-configuration-database).

Its pages:

| Page | What it shows |
| --- | --- |
| **Services** (`/`) | The repositories in one GitHub account that have a `catalog-info.yaml` at their root, with the style, template version (flagged when it is older than the factory's pin), lifecycle, owner and scorecard summary (such as 5/6, coloured by the worst check) of each. The other repositories are listed underneath. |
| **Service** (`/services/{repository}`) | The service's catalog entry and its scorecard (below). It works for any repository in the account, so it also says what a repository is missing to be a service. |
| **Create a service** (`/create`) | A form per style, built from `templates.json`: a name and every template option with its allowed values. It creates the service with the same code as `factory new`, including its `catalog-info.yaml`, and either downloads it as a zip or, for a signed-in user, creates a GitHub repository with the service as its first commit. |
| **Register a template** (`/templates/register`) | Checks a template package from nuget.org, reports what it is missing, asks for the configuration values its services need, and opens a pull request that adds it to `templates.json` (below). |
| **Settings** (`/services/{repository}/settings`) | The configuration values a service gets from its template, and its own values that replace them. |
| **Database** (`/setup`) | Sets up the configuration database. Every other page leads here until that is done. |

## The configuration database

The first time the portal starts, it asks for a SQL Server connection string. The database does not have to exist:

1. Enter the connection string, with the name the new database should get, for example
   `Server=sql.example.com;Database=SoftwareFactory;User ID=factory;Password=...;Encrypt=True`. Put a password that
   contains `;` or `=` in quotes. The login has to exist on the server already.
2. The portal writes two scripts for it. `1-create-database.sql` creates the database, and `2-create-schema.sql` creates
   its tables (DDL) and first rows (DML): the schema version, and a row for each registered template. Run them in SSMS or
   with `sqlcmd`, as a login that may create databases. The portal never runs them, so its own login needs no such right:
   the second script gives an existing SQL Server login read and write access to the `factory` schema only.
3. Select **I have run both, check the database**. The portal opens once it finds the tables.

| Table (`factory` schema) | Holds |
| --- | --- |
| `Template` | The templates, by their key in `templates.json` |
| `TemplateSetting` | The values that a template's services share |
| `Service` | The services that have values of their own, by repository |
| `ServiceSetting` | Those values; each replaces the template's value with the same name |
| `SchemaVersion` | The versions of the second script that ran |

`templates.json` still decides which templates there are. The CLI, the MCP server and CI do not use the database, and
**nothing copies the values into a service yet**: they are kept here, and a service still gets its configuration from its
own `appsettings.json`, environment variables or `DEPLOY_ENV_FILE`.

**Secrets.** A value marked as a secret is encrypted with ASP.NET Core Data Protection before it is saved, and no page
shows it again. Connection strings, and names with words such as password, token or secret, are marked from the start.
The connection string from the setup page is kept the same way, in `~/.factory/portal/database.json`. In the container,
that file and the keys are in the `/home/app` volume: **without that volume, the connection string and every secret have
to be entered again**, so back it up together with the database.

**From a container**, `localhost` is the container itself: for SQL Server on the Docker host, use
`Server=host.docker.internal,1433` and turn on TCP/IP for the instance. Windows sign-in does not work there; use a SQL
Server login.

To set the connection string in a deployment instead, use `Portal:Database:ConnectionString`. It wins over the setup
page, which then only gives the scripts.

## Register a template

Give the template a name, a description and the address of its package on nuget.org, such as
`https://www.nuget.org/packages/Vercuski.OnionArch.Templates/`. The portal downloads the latest stable version (or the
version at the end of the address), reads it and shows a report. Nothing in the package runs while it is read.

| Result | What it means |
| --- | --- |
| Required | The factory cannot use the template until this changes: there is no single solution template, no usable `shortName`, no `sourceName` or no C# project; it runs a script post-action or writes outside the service's folder; an option must be given but is free text or has no default; or `dotnet new` fails. |
| Recommended | Services can be created, but miss something: `--ci`, `--codeql`, `--agents`, `--shared-packages`, `--source-generators` or `--aspire` as the factory's own templates have them, the newest factory workflows, a Spec Kit preset, tests, or .NET 11. |
| Not checked | It is checked elsewhere, or could not be read. |

The options come from the package's `template.json` and `dotnetcli.host.json`. The create form offers true/false and
fixed-choice options; an optional free-text or numeric one is left out, and services get its default.

For a signed-in user, the portal also creates a service with every option given, and deletes it. It never builds it:
building runs the package's MSBuild code, which could reach the portal's GitHub tokens. A template with post-actions
such as a restore is not tried in the portal for the same reason. The pull request's CI does both.

**Settings for services** lists what the template's `appsettings.json` files configure with its default options, without
logging and the Aspire AppHost. A setting whose value is empty or a placeholder, such as `Password=<password>`, is
marked as required. Enter the values the template's services share, leave out the ones each service has to set itself,
and add names of your own in the empty lines. For a template that is registered already, check its package again to enter
or change them.

**Save and open pull request** saves the settings in the database, then adds the entry to `src/Factory.Core/templates.json` on a branch of `Portal:FactoryRepository`, as
the signed-in user. Its CI runs `eng/verify-templates.ps1`, which builds and tests a service for each case whose options
the template has. Merge it to use the template.

**The key** is what `factory new --style` and each service's `catalog-info.yaml` call the style. Left empty, a new
package gets its template's short name, and a registered package keeps its key: it cannot be registered under another
one, because existing services would then name a style the factory does not have.

**To move a style to a newer version**, register its package again. The entry is replaced in place; when nothing would
change, the portal says so and opens nothing.

**The factory's own templates** keep the keys their services already record, whether or not they are registered at the
moment: `Vercuski.Vertical_Slice-Clean_Architecture.Templates` is `vsca`, `Vercuski.OnionArch.Templates` is `onion` and
`Vercuski.EventDriven.Templates` is `eda`. Leave the key empty and the portal fills it in. No other package can take them.

**With nothing registered**, the create page, `factory styles` and the MCP server's `list_styles` say so. Existing
services still build, deploy and are listed, but their "Template version" check fails until their style is registered.
CI has no template to verify then, and says so. Merge one registration before opening the next: each adds its entry at
the end of the same file, so two open ones conflict.

The portal reads `templates.json` from the factory repository's default branch every `Portal:CacheMinutes`, or at once
after **Read again**. When it cannot, it keeps the last one it read (at first, the one built into it) and says so on the
create page.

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
    vercuski.dev/template-version: "3.6.3.1"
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

The services page shows each service's scorecard as a summary, read four services at a time. Each one takes about six
GitHub requests, so the page shows them only when the portal calls GitHub with a token (a signed-in user's, or
`Portal:GitHub:Token`); without one it says so, and each service's own page still has its scorecard.

## Sign in with GitHub

Without sign-in, anyone who can reach the portal can use it, it calls GitHub anonymously or with
`Portal:GitHub:Token`, and it cannot create repositories; every page says so in a banner. With sign-in set up:

- Every page needs a signed-in user whose GitHub login is in `Portal:AllowedLogins`. Anyone else sees "Not allowed".
  An empty list lets nobody in, so a missing setting does not open the portal to every GitHub user. Only `/health`
  stays open.
- The portal calls GitHub as the signed-in user. That raises the rate limit to 5,000 requests an hour, lists the
  private repositories the user can read, and creates repositories as the user. `Portal:GitHub:Token` is no longer
  used for pages. What is read from GitHub is cached per user.
- The user's GitHub token is kept in the sign-in cookie, encrypted with ASP.NET Core Data Protection. In the container
  its keys are in the `/home/app` volume, so a redeploy does not sign everyone out. Sign-in lasts 8 hours, renewed
  while you use the portal.

To set it up, register a GitHub OAuth app once:

1. On GitHub, open **Settings → Developer settings → OAuth Apps → New OAuth App** (for an organization: the
   organization's settings, same place).
2. **Application name**: for example `Software Factory portal`. **Homepage URL**: the portal's address, for example
   `http://localhost:5000` or `https://portal.example.com`.
3. **Authorization callback URL**: the same address followed by `/signin-github`, for example
   `http://localhost:5000/signin-github`. GitHub redirects only to this URL, so register one app per address (one for
   local use, one for the deployed portal).
4. Leave **Enable Device Flow** off, and select **Register application**.
5. Copy the **Client ID**, then select **Generate a new client secret** and copy the secret (GitHub shows it once).
6. Give them to the portal, with the logins allowed in. Locally, with user secrets:

   ```powershell
   dotnet user-secrets set Portal:GitHub:ClientId <client id> --project src/Factory.Portal
   dotnet user-secrets set Portal:GitHub:ClientSecret <client secret> --project src/Factory.Portal
   ```

   `appsettings.json` already allows `Vercuski`; to allow others, set `Portal:AllowedLogins` (as environment
   variables `Portal__AllowedLogins__0`, `Portal__AllowedLogins__1`, ...). In a deployment, put
   `Portal__GitHub__ClientId` and `Portal__GitHub__ClientSecret` in the environment's `DEPLOY_ENV_FILE` secret.

At sign-in the portal asks GitHub for two scopes:

- `repo`, which GitHub shows as access to public and private repositories. It is the narrowest OAuth scope that lets
  the portal list private repositories and create a private repository.
- `workflow`, which GitHub shows as permission to update GitHub Action workflows. A service created with
  `--ci github`, or with the factory's workflows, has `.github/workflows` files, and GitHub answers 404 to a push that
  writes them without this scope.

The portal reads repositories, creates new ones, and writes to an existing one only to open a registration pull request
in `Portal:FactoryRepository`. A sign-in from before the portal asked for a scope is sent
back to GitHub to approve it.

## Create a repository

When you are signed in, the create form has a second part: a repository name (the service name when left empty), a
description, and **Private** (on by default). **Create repository**:

1. Creates the service, as for the zip, with `spec.owner: user:<your login>` and the
   `github.com/project-slug` annotation in its `catalog-info.yaml`.
2. Creates the repository under `Portal:GitHub:Owner`: under your own account when that is your login, otherwise in
   that organization, which you must be allowed to create repositories in.
3. Pushes the service as the repository's first and only commit, on its default branch, through the GitHub API. No
   git command runs and no token is written anywhere. GitHub's Git Data API refuses an empty repository, so the portal
   first writes `catalog-info.yaml` with the contents API, which creates the branch, then moves the branch to one
   commit with no parent that holds every file. Text files are sent as they are, including line endings and byte
   order marks; other files are sent as blobs. `*.sh` files are marked executable.
4. Opens the new service's page, and the services page lists it at once.

The service is created before the repository, so a failing `dotnet new` leaves nothing behind.

For a few seconds after it creates a repository, GitHub can answer 404 (or 409) to the Git Data API, until every copy
of the new repository has caught up. The portal tries each push step again after 0.5, 1, 2, 4, 8 and 15 seconds
(about 30 seconds in all) before it gives up; only push steps are retried, since elsewhere a 404 means not found.
If the push still fails, the form says so: select **Create repository** again with the same name. When a repository by
that name exists and holds nothing, or nothing but `catalog-info.yaml`, the portal pushes the service into it instead
of failing, so there is nothing to delete by hand. A repository with anything else in it is never written to.

## Settings

| Setting | Environment variable | Default | What it does |
| --- | --- | --- | --- |
| `Portal:GitHub:Owner` | `Portal__GitHub__Owner` | `Vercuski` | The user or organization whose repositories are listed |
| `Portal:GitHub:Token` | `Portal__GitHub__Token` | none | A GitHub token for when nobody is signed in (see below) |
| `Portal:GitHub:ClientId` | `Portal__GitHub__ClientId` | none | The GitHub OAuth app's client ID; sign-in is on when this and the secret are set |
| `Portal:GitHub:ClientSecret` | `Portal__GitHub__ClientSecret` | none | The OAuth app's client secret |
| `Portal:AllowedLogins` | `Portal__AllowedLogins__0`, `__1`, ... | `Vercuski` (in `appsettings.json`) | The GitHub logins allowed in when sign-in is on |
| `Portal:FactoryRepository` | `Portal__FactoryRepository` | `Vercuski/SoftwareFactory` | The repository whose workflows and tags the scorecard compares with |
| `Portal:Database:ConnectionString` | `Portal__Database__ConnectionString` | none | The configuration database; empty asks for it on the setup page |
| `Portal:Database:Folder` | `Portal__Database__Folder` | `~/.factory/portal` | Where the setup page keeps the connection string, encrypted |
| `Portal:LiveTemplates` | `Portal__LiveTemplates` | `true` | Read the templates from the factory repository; `false` uses the copy built into the portal, for example to try a local change to `templates.json` |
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

Set up [sign-in](#sign-in-with-github) before the portal is reachable by anyone else, with a second OAuth app whose
callback URL is the deployed address, and serve it over HTTPS behind a reverse proxy that terminates TLS.

## Not yet

- Pushing a new repository's pipeline secrets and environments, so its first `pipeline.yml` run can deploy.
- Fixes from the scorecard, such as a pull request that moves a service's pipeline to the newest factory release.
