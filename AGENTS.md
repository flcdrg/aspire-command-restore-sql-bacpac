# Repository guidance

Do not create or use `.github/copilot-instructions.md` for repository instructions. Store repository-wide agent guidance in `AGENTS.md`.

## Build, test, and package commands

Use .NET SDK 10.0.100 or later compatible SDK selected by `global.json`. The test project uses Microsoft.Testing.Platform v2 (MTPv2), with xUnit v3.

```sh
dotnet restore
dotnet build -c Release
dotnet test --solution aspire-command-restore-sql-bacpac.slnx -c Release
dotnet pack -c Release
```

CI uses the equivalent split build/test flow:

```sh
dotnet restore
dotnet build --no-restore -c Release
dotnet test --solution aspire-command-restore-sql-bacpac.slnx --no-build -c Release
dotnet pack --no-build -c Release
```

The test project is `tests/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests.csproj`.

Run one test class with xUnit v3/MTP filtering:

```sh
dotnet test --project tests/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests.csproj --filter-class "flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests.SqlServerRestoreCommandTests"
```

Run one test method:

```sh
dotnet test --project tests/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests.csproj --filter-method "flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests.SqlServerRestoreCommandTests.Registration_ResolvesRelativePathAndSetsDefaultArguments"
```

There is no separate lint or formatting command configured. Build treats warnings as errors through `Directory.Build.props`; keep analyzers and compiler diagnostics clean.

Packages are emitted under `artifacts/packages/` as `.nupkg` and `.snupkg`.

## Architecture

The solution contains two NuGet integrations and a shared implementation:

- `src/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac/` is the SQL Server package. It owns the public `WithRestoreBacpacCommand(...)` extension, command options, and the shared restore/dependent-resource implementation.
- `src/flcdrg.Aspire.Hosting.Azure.Sql.Commands.Bacpac/` adds Azure SQL support while reusing `BacpacRestoreCommandHandler` from the SQL Server package. This package is separate because Azure hosting dependencies are substantially heavier.
- `tests/flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests/` tests registration, path resolution, Azure/container target resolution, dependent-resource discovery, and stop/restart behaviour.
- `samples/BacpacSample.AppHost/` and `samples/BacpacSample.ApiService/` demonstrate SQL Server and Azure SQL container restores.

The public extension methods add a destructive Aspire resource command to a database resource. The command uses:

- `BacpacRestoreCommandHandler` for argument collection, locking, validation, database drop/import, cancellation, and dependent restart.
- `DependentResourceFinder` to find `WaitFor(...)` and `WithReference(...)` relationships while excluding sibling databases and the database/server being restored.
- `DependentResourceController` to stop running dependent instances and restart those instances even when restore fails.
- DacFx (`DacServices.ImportBacpac`) to replace database contents from the local `.bacpac` file.

For Azure SQL, `ResolveTargets` distinguishes provisioned Azure SQL from `RunAsContainer()`. Container mode lazily resolves the inner SQL Server resources and keeps aliases for both outer Azure and inner SQL Server resources so relationship discovery covers both representations.

## Package and command conventions

- Package versions are centrally managed in `Directory.Packages.props`; change package versions there rather than in individual projects.
- Target framework, nullable reference types, implicit usings, language version, warning policy, package metadata, and symbol settings are inherited from `Directory.Build.props`.
- Keep the public extension APIs in the Aspire.Hosting namespace and XML-document public types and members.
- The SQL Server and Azure SQL packages expose separate options types. Azure options wrap the shared `BacpacRestoreOptions` and add `DacAzureDatabaseSpecification`.
- Relative bacpac paths are resolved from `AppHostDirectory`, not the process working directory. The user-supplied CLI path overrides the configured default path.
- The command is enabled only while the database resource is Running and not unhealthy/degraded.
- Concurrent restores for the same database are rejected. Every restore attempt must release its lock and restart resources that were successfully stopped.
- SQL Server drops the database with single-user rollback; Azure SQL uses `DROP DATABASE IF EXISTS`. Do not reuse the local DacFx restore implementation for deployed environments.

## Testing conventions

- Tests use xUnit v3 with `Fact` and `Theory`; `TestContext.Current.CancellationToken` is used by async tests that support cancellation.
- Aspire application models are commonly constructed with `DistributedApplication.CreateBuilder()`, and commands are inspected through `ResourceCommandAnnotation`.
- For Azure container tests, build the distributed application before resolving resources because Azure SQL container resources and inner SQL Server resources are represented separately.
- Preserve coverage for destructive behaviour, sibling-database exclusion, cancellation/timeout compensation, and restart-after-failure when changing restore or dependent-resource code.

## Versioning and release behaviour

- Release Drafter in `.github/release-drafter.yml` derives the release and package version from merged PR titles and labels. A breaking conventional title selects major; a `feat` title or `feature`/`enhancement` label selects minor; `fix`/`chore`/`docs`/`refactor`/`perf`/`test`/`ci`/`build`/`style` titles or `fix`/`bugfix`/`bug`/`chore` labels select patch. The highest matching increment across PRs since the latest published release wins; unmatched changes fall back to patch. PR bodies and direct commit messages do not drive version selection. The PR check requires a non-fallback title or label match.
- On `main`, `.github/workflows/build.yml` resolves the version without updating the draft, then builds, tests, and packs that commit. After success it checks the draft and replaces its package and symbol assets. Wait for this workflow to finish before publishing the GitHub release manually.
- `.github/workflows/publish.yml` publishes the attached assets to NuGet.org after checking package ID, version, and source commit against the release tag. Do not rebuild during publication.
