# Aspire SQL Server and Azure SQL bacpac restore commands

This repository provides Aspire hosting extensions that add a local resource command for replacing a SQL database with the contents of a `.bacpac` file. The command is available from the Aspire dashboard and Aspire CLI while the AppHost is running.

## Packages

Choose the package for the resource type in your AppHost:

| Resource            | NuGet package                                                                                                                       | Install                                                              |
| ------------------- | ----------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------- |
| SQL Server database | [`flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac`](https://www.nuget.org/packages/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac) | `dotnet add package flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac` |
| Azure SQL database  | [`flcdrg.Aspire.Hosting.Azure.Sql.Commands.Bacpac`](https://www.nuget.org/packages/flcdrg.Aspire.Hosting.Azure.Sql.Commands.Bacpac) | `dotnet add package flcdrg.Aspire.Hosting.Azure.Sql.Commands.Bacpac` |

They are separate because `Aspire.Hosting.Azure.Sql` brings substantial Azure hosting/provisioning dependencies. Use the SQL Server package alone if you do not need Azure SQL; the Azure SQL package depends on the shared SQL Server command implementation and includes the Azure SQL integration and Entra authentication support.

## Example

Select the command from the database resource's context menu

![Aspire dashboard showing database context menu](artwork/aspire-dashboard-resource-context-menu.png)

Confirm that you wish to proceed

![Confirmation prompt](artwork/confirmation-prompt.png)

Enter the path to the bacpac file you want to use, and whether to disable dependent resources while the restore takes place.

![Dialog allowing path to bacpac to be entered](artwork/restore-bacpac-dialog.png)

When the restore completes, a notification will be shown in the dashboard.

![Notification succeeded](artwork/aspire-dashboard-notification-succeeded.png)

## Usage

Register the command on a database resource. The optional first argument is the default `.bacpac` path. If omitted, there is no code default: the dashboard asks for a path, and CLI callers should pass `--bacpac-path`. Relative paths are resolved from the AppHost directory.

### SQL Server

```csharp
var sql = builder.AddSqlServer("sql");
var database = sql.AddDatabase("catalog")
    .WithRestoreBacpacCommand("bacpacs/catalog.bacpac");
```

### Azure SQL in a local container

`RunAsContainer()` runs the Azure SQL resource locally using the SQL Server container implementation:

```csharp
var database = builder.AddAzureSqlServer("azuresql")
    .RunAsContainer()
    .AddDatabase("catalog")
    .WithRestoreBacpacCommand("bacpacs/catalog.bacpac");
```

### Provisioned Azure SQL

Without `RunAsContainer()`, `AddAzureSqlServer` configures provisioned Azure SQL. The optional `DatabaseSpecification` is passed to DacFx for provisioned Azure SQL imports (it is not applied in container mode):

```csharp
using Microsoft.SqlServer.Dac;

var database = builder.AddAzureSqlServer("azuresql")
    .AddDatabase("catalog")
    .WithRestoreBacpacCommand("bacpacs/catalog.bacpac", options =>
    {
        options.DatabaseSpecification = new DacAzureDatabaseSpecification
        {
            Edition = "GeneralPurpose",
            ServiceObjective = "GP_S_Gen5_2",
            MaximumSize = 32
        };
    });
```

The Azure package also works with `.RunAsContainer()` as shown above; the provisioned example does not call it.

## Options

Both overloads accept `string? bacpacPath = null` and an optional configuration callback (`Action<BacpacRestoreOptions>` for SQL Server; `Action<AzureBacpacRestoreOptions>` for Azure SQL). The command options and defaults are:

| Option                            | Default                                                      | Purpose                                             |
| --------------------------------- | ------------------------------------------------------------ | --------------------------------------------------- |
| `CommandName`                     | `restore-bacpac`                                             | CLI/dashboard command identifier                    |
| `DisplayName`                     | `Restore .bacpac`                                            | Dashboard label                                     |
| `Description`                     | `Replace this database with the contents of a bacpac file.`  | Command description                                 |
| `IconName`                        | `ArrowUpload`                                                | Dashboard icon                                      |
| `StopDependentResourcesByDefault` | `true`                                                       | Initial value for the stop-dependents argument      |
| `ConfirmationMessage`             | `This will replace the database and all its data. Continue?` | Destructive-command confirmation                    |
| `CommandTimeout`                  | `null`                                                       | Optional overall timeout for stopping and restoring |

The Azure callback uses `AzureBacpacRestoreOptions`, which exposes the same options plus nullable `DatabaseSpecification` (`DacAzureDatabaseSpecification`).

## Run the command

In the Aspire dashboard, select **Restore .bacpac** on the database resource. The command asks for the bacpac path and whether dependent resources should be stopped; configured defaults are prefilled. The resource command is also available through the Aspire CLI. For example, from the repository root with the sample AppHost:

```sh
aspire resource productsdb restore-bacpac \
  --non-interactive \
  --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj \
  -- \
  --bacpac-path bacpacs/sample.bacpac \
  --stop-dependents true
```

The CLI options after `--` are command arguments. `--bacpac-path` is relative to the AppHost directory unless absolute. `--stop-dependents` accepts `true` or `false`; when omitted it uses `StopDependentResourcesByDefault` (true by default).

## What the command does

The command validates the bacpac path, connects to `master`, drops the target database, then imports the bacpac with DacFx (`DacServices.ImportBacpac`) in the AppHost process. For SQL Server it switches the database to single-user mode and rolls back active connections before dropping it; Azure SQL uses `DROP DATABASE IF EXISTS`.

When `stop-dependents` is true, the command finds resources whose Aspire dependency annotations refer to the database or its server (including `.WaitFor(...)` and `.WithReference(...)` relationships). Sibling databases are excluded. Running dependents successfully stopped by the command are restarted afterwards, including when restore fails. The default is to stop dependents; set `StopDependentResourcesByDefault = false` or pass `--stop-dependents false` to opt out.

> **Warning:** Restore is destructive: the existing database and all its data are dropped before import. Back up anything you need. If the SQL Server container uses persistent storage/lifetime settings, the restored database data remains in that persistent container after the AppHost stops.

For provisioned Azure SQL, the identity used by the AppHost needs rights to drop and recreate the database, such as membership in the logical server's `dbmanager` role or server-admin rights. Azure authentication uses Microsoft Entra through `Microsoft.Data.SqlClient.Extensions.Azure` (included by the Azure package); the AppHost must have a usable Entra credential. DacFx runs in-process, so the bacpac file must be accessible to the local AppHost. These commands are for local Aspire dashboard/CLI runs, not deployed environments.

## Run the sample

The sample requires the .NET 10 SDK, Aspire CLI, and Docker (or a compatible container runtime; SQL Server's image is x64). It demonstrates SQL Server and Azure SQL in local container mode. From the repository root:

```sh
aspire start --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
aspire wait api --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
aspire wait azure-api --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
aspire describe --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
```

Open each API's displayed HTTP URL at `/products`. Before restoring, the endpoint reports that the products table is missing. Run **Restore .bacpac** in the dashboard, or use the CLI command above and replace `productsdb` with `azureproductsdb` to restore the Azure SQL container database. Afterwards, `/products` returns the five products from the sample bacpac. The sample containers are ephemeral, so stopping the AppHost removes their database data.

Stop the sample when finished:

```sh
aspire stop --non-interactive --apphost samples/BacpacSample.AppHost/BacpacSample.AppHost.csproj
```

See [`samples/README.md`](samples/README.md) for the full walkthrough and commands for both databases.

## Build and test

From the repository root:

```sh
dotnet restore
dotnet build -c Release
dotnet test -c Release
dotnet pack -c Release
```

Packages are written to `artifacts/packages/`.

## Versioning and releases

Release Drafter derives package versions from merged pull request titles and labels since the latest published release:

- A breaking conventional title (for example, `feat!:`) selects a major increment.
- A `feat` title or `feature` or `enhancement` label selects a minor increment.
- A `fix`, `chore`, `docs`, `refactor`, `perf`, `test`, `ci`, `build`, or `style` title, or a `fix`, `bugfix`, `bug`, or `chore` label selects a patch increment.

The highest matching increment wins, including when a title and label select different increments. Unmatched changes fall back to a patch increment, but the PR check requires a title or label matching a configured non-fallback rule.

Merging to `main` runs the build, resolves the next version, packs the NuGet packages, and updates a draft GitHub release with the `.nupkg` and `.snupkg` artifacts attached.

Publishing that GitHub release triggers [`.github/workflows/publish.yml`](.github/workflows/publish.yml), which verifies the package IDs, versions, and source commits before publishing to NuGet.org using NuGet trusted publishing.

Release setup requires:

- A GitHub Actions secret named `NUGET_USER` containing the NuGet.org account/user for trusted publishing.
- A GitHub Actions environment named `production`.
- A nuget.org trusted publishing policy configured for this repository and `.github/workflows/publish.yml` (using the `production` environment).

## License

Licensed under the [Apache-2.0 License](LICENSE).
