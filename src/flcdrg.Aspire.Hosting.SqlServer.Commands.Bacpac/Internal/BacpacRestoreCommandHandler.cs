using System.ComponentModel;
using System.Runtime.CompilerServices;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.SqlServer.Dac;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;

/// <summary>Advanced shared implementation for hosting integrations that register bacpac restore commands.</summary>
/// <remarks>This public infrastructure API supports the separate Azure SQL integration package; application code should use the resource extension methods.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BacpacRestoreCommandHandler
{
    private static readonly ConditionalWeakTable<IResource, SemaphoreSlim> Locks = new();
    private readonly IResource _database;
    private readonly IResource? _server;
    private readonly Func<CancellationToken, Task<string>> _connectionStringProvider;
    private readonly string _databaseName;
    private readonly bool _isAzureSql;
    private readonly BacpacRestoreOptions _options;
    private readonly string _appHostDirectory;
    private readonly string? _defaultPath;
    private readonly DacImportOptions? _importOptions;
    private readonly IReadOnlyCollection<IResource>? _additionalDatabaseAliases;
    private readonly IReadOnlyCollection<IResource>? _additionalServerAliases;

    /// <summary>Creates a handler for a database and its server.</summary>
    public BacpacRestoreCommandHandler(IResource database, IResource? server,
        Func<CancellationToken, Task<string>> connectionStringProvider, string databaseName, bool isAzureSql,
        BacpacRestoreOptions options, string appHostDirectory, string? bacpacPath = null, DacImportOptions? importOptions = null,
        IReadOnlyCollection<IResource>? additionalDatabaseAliases = null, IReadOnlyCollection<IResource>? additionalServerAliases = null)
    {
        _database = database;
        _server = server;
        _connectionStringProvider = connectionStringProvider;
        _databaseName = databaseName;
        _isAzureSql = isAzureSql;
        _options = options;
        _appHostDirectory = appHostDirectory;
        _defaultPath = bacpacPath is null ? null : Path.GetFullPath(bacpacPath, appHostDirectory);
        _importOptions = importOptions;
        _additionalDatabaseAliases = additionalDatabaseAliases;
        _additionalServerAliases = additionalServerAliases;
    }

    /// <summary>Creates the Aspire command metadata, arguments and state callback.</summary>
    public CommandOptions CreateCommandOptions() => CreateCommandOptions(_options, _appHostDirectory, _defaultPath);

    /// <summary>Creates command metadata without requiring the database resources to be resolved.</summary>
    public static CommandOptions CreateCommandOptions(BacpacRestoreOptions options, string appHostDirectory, string? bacpacPath = null)
    {
        var defaultPath = bacpacPath is null ? null : Path.GetFullPath(bacpacPath, appHostDirectory);
        return new CommandOptions
        {
            Description = options.Description,
            IconName = options.IconName,
            ConfirmationMessage = options.ConfirmationMessage,
            UpdateState = UpdateState,
            Arguments =
            [
                new InteractionInput { Name = "bacpac-path", Label = "Bacpac path", InputType = InputType.Text, Required = true, Value = defaultPath },
                new InteractionInput { Name = "stop-dependents", Label = "Stop dependent resources", InputType = InputType.Boolean, Value = options.StopDependentResourcesByDefault.ToString() }
            ]
        };
    }

    /// <summary>Enables the command only while its resource snapshot is running and not unhealthy.</summary>
    public static ResourceCommandState UpdateState(UpdateCommandStateContext context) =>
        context.ResourceSnapshot.State?.Text == KnownResourceStates.Running &&
        context.ResourceSnapshot.HealthStatus is not (HealthStatus.Unhealthy or HealthStatus.Degraded)
            ? ResourceCommandState.Enabled : ResourceCommandState.Disabled;

    /// <summary>Executes the restore and restarts previously stopped dependencies.</summary>
    public async Task<ExecuteCommandResult> ExecuteAsync(ExecuteCommandContext context)
    {
        var semaphore = Locks.GetValue(_database, static _ => new SemaphoreSlim(1, 1));
        if (!await semaphore.WaitAsync(0, context.CancellationToken))
        {
            return CommandResults.Failure("A bacpac restore is already running for this database.");
        }

        IReadOnlyList<IResource> stopped = [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        try
        {
            if (_options.CommandTimeout is { } duration)
            {
                timeout.CancelAfter(duration);
            }
            var ct = timeout.Token;
            var suppliedPath = context.Arguments.GetString("bacpac-path") ?? _defaultPath;
            if (string.IsNullOrWhiteSpace(suppliedPath))
            {
                return CommandResults.Failure("A bacpac path is required.");
            }
            var path = Path.GetFullPath(suppliedPath, _appHostDirectory);
            if (!File.Exists(path))
            {
                return CommandResults.Failure($"Bacpac file not found: {path}");
            }
            var stop = context.Arguments.GetString("stop-dependents");
            if (stop is null ? _options.StopDependentResourcesByDefault : bool.Parse(stop))
            {
                var model = context.Services.GetRequiredService<DistributedApplicationModel>();
                var dependents = DependentResourceFinder.FindDependents(model, _database, _server, _additionalDatabaseAliases, _additionalServerAliases);
                stopped = await DependentResourceController.StopAsync(context.Services, dependents, context.Logger, ct);
            }
            var master = RestoreHelpers.MasterConnectionString(await _connectionStringProvider(ct));
            var identifier = RestoreHelpers.QuoteIdentifier(_databaseName);
            await using (var connection = new SqlConnection(master))
            {
                await connection.OpenAsync(ct);
                await using var command = connection.CreateCommand();
                command.CommandText = _isAzureSql
                    ? $"DROP DATABASE IF EXISTS {identifier}"
                    : $"IF DB_ID(@name) IS NOT NULL BEGIN ALTER DATABASE {identifier} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {identifier}; END";
                if (!_isAzureSql)
                {
                    command.Parameters.AddWithValue("@name", _databaseName);
                }
                await command.ExecuteNonQueryAsync(ct);
            }
            SqlConnection.ClearAllPools();
            var dac = new DacServices(master);
            dac.Message += (_, e) => context.Logger.LogInformation("DacFx: {Message}", e.Message.Message);
            dac.ProgressChanged += (_, e) => context.Logger.LogInformation("DacFx {Status}: {Message}", e.Status, e.Message);
            await Task.Run(() =>
            {
                using var package = BacPackage.Load(path);
                dac.ImportBacpac(package, _databaseName, _importOptions ?? new DacImportOptions(), ct);
            }, ct);
            return CommandResults.Success();
        }
        catch (Exception ex)
        {
            context.Logger.LogError(ex, "Bacpac restore failed for {Database}", _databaseName);
            return CommandResults.Failure($"Bacpac restore failed: {ex.Message}");
        }
        finally
        {
            try
            {
                await DependentResourceController.StartAsync(context.Services, stopped, context.Logger, CancellationToken.None);
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "Failed to restart dependent resources after bacpac restore");
            }
            semaphore.Release();
        }
    }
}
