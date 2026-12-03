# Azure SQL bacpac restore command

Install the package in your AppHost:

```sh
dotnet add package flcdrg.Aspire.Hosting.Azure.Sql.Commands.Bacpac
```

Register the command on an Azure SQL database. It works with both provisioned Azure SQL and `RunAsContainer()`:

```csharp
var database = builder.AddAzureSqlServer("azuresql")
    .RunAsContainer() // Omit for provisioned Azure SQL.
    .AddDatabase("appdb")
    .WithRestoreBacpacCommand("bacpacs/appdb.bacpac");
```

Paths are resolved relative to the AppHost directory unless rooted. The dashboard prompts for the required path and whether to stop dependents; the stop choice defaults to true. The command drops the database and imports the bacpac with DacFx. **Restore replaces the database and all its data.**

For provisioned Azure SQL, the AppHost identity needs permission to drop and recreate the database (for example, membership in the logical server's `dbmanager` role or server-admin rights) and a usable Microsoft Entra credential. The package includes `Microsoft.Data.SqlClient.Extensions.Azure` for SqlClient's Entra authentication. `AzureBacpacRestoreOptions.DatabaseSpecification` can set DacFx Azure SQL capacity settings for provisioned imports; it is ignored in `RunAsContainer()` mode. Both packages run DacFx in-process and are intended for local dashboard/CLI runs.

```sh
aspire resource appdb restore-bacpac --non-interactive --apphost path/to/AppHost.csproj -- --bacpac-path bacpacs/appdb.bacpac --stop-dependents true
```
