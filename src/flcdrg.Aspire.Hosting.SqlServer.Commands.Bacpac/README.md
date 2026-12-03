# SQL Server bacpac restore command

Install the package in your AppHost:

```sh
dotnet add package flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac
```

Register the destructive restore command on a SQL Server database resource:

```csharp
var database = builder.AddSqlServer("sql").AddDatabase("catalog")
    .WithRestoreBacpacCommand("bacpacs/catalog.bacpac");
```

Paths are resolved relative to the AppHost directory unless rooted. If `bacpacPath` is omitted, there is no code default: the dashboard asks for a path, and CLI callers should pass `--bacpac-path`. The command drops the database and imports the bacpac with DacFx. By default, it stops dependent resources first and restarts those it stopped afterward.

```sh
aspire resource catalog restore-bacpac --non-interactive --apphost path/to/AppHost.csproj -- --bacpac-path bacpacs/catalog.bacpac --stop-dependents true
```

`--stop-dependents` accepts `true` or `false` and defaults to `BacpacRestoreOptions.StopDependentResourcesByDefault` (`true`). Configure `BacpacRestoreOptions` to customize `CommandName`, `DisplayName`, `Description`, `IconName`, `ConfirmationMessage`, that default, or the optional `CommandTimeout`.

**Restore replaces the database and all its data.** The command runs DacFx in the local AppHost process; it is intended for local dashboard/CLI runs.
