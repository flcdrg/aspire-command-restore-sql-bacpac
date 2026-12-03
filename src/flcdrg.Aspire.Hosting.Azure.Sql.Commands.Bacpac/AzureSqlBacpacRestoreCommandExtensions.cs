using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;
using Microsoft.SqlServer.Dac;

namespace Aspire.Hosting;

/// <summary>Adds a bacpac restore command to an Azure SQL database.</summary>
public static class AzureSqlBacpacRestoreCommandExtensions
{
    /// <summary>Adds a destructive restore command to an Azure SQL database resource.</summary>
    /// <param name="builder">The Azure SQL database resource builder.</param>
    /// <param name="bacpacPath">Default bacpac path, relative to the AppHost directory when not rooted.</param>
    /// <param name="configure">Optional command and Azure SQL database configuration.</param>
    /// <returns>The database builder.</returns>
    public static IResourceBuilder<AzureSqlDatabaseResource> WithRestoreBacpacCommand(
        this IResourceBuilder<AzureSqlDatabaseResource> builder, string? bacpacPath = null,
        Action<AzureBacpacRestoreOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new AzureBacpacRestoreOptions();
        configure?.Invoke(options);
        var appHostDirectory = builder.ApplicationBuilder.AppHostDirectory;
        var commandOptions = BacpacRestoreCommandHandler.CreateCommandOptions(options.CommandOptions, appHostDirectory, bacpacPath);
        var handler = new Lazy<BacpacRestoreCommandHandler>(() => CreateHandler(builder, options, appHostDirectory, bacpacPath));

        return builder.WithCommand(options.CommandName, options.DisplayName,
            context => handler.Value.ExecuteAsync(context), commandOptions);
    }

    internal static RestoreTargets ResolveTargets(IResourceBuilder<AzureSqlDatabaseResource> builder)
    {
        var azureDatabase = builder.Resource;
        var azureServer = azureDatabase.Parent;
        if (!azureDatabase.IsContainer)
        {
            return new RestoreTargets(azureDatabase, azureServer, true,
                async ct => await azureServer.ConnectionStringExpression.GetValueAsync(ct)
                    ?? throw new InvalidOperationException("Azure SQL Server connection string is unavailable."),
                Array.Empty<IResource>(), Array.Empty<IResource>());
        }

        var innerDatabase = FindInnerResource<SqlServerDatabaseResource>(builder, azureDatabase.Name);
        var innerServer = FindInnerResource<SqlServerServerResource>(builder, azureServer.Name);
        return new RestoreTargets(azureDatabase, azureServer, false,
            async ct => await innerServer.ConnectionStringExpression.GetValueAsync(ct)
                ?? throw new InvalidOperationException("SQL Server connection string is unavailable."),
            [innerDatabase], [innerServer]);
    }

    private static BacpacRestoreCommandHandler CreateHandler(IResourceBuilder<AzureSqlDatabaseResource> builder,
        AzureBacpacRestoreOptions options, string appHostDirectory, string? bacpacPath)
    {
        var targets = ResolveTargets(builder);
        var importOptions = targets.IsAzureSql && options.DatabaseSpecification is not null
            ? new DacImportOptions { DatabaseSpecification = options.DatabaseSpecification }
            : null;
        return new BacpacRestoreCommandHandler(targets.Database, targets.Server, targets.ConnectionStringProvider,
            builder.Resource.DatabaseName, targets.IsAzureSql, options.CommandOptions, appHostDirectory, bacpacPath,
            importOptions, targets.AdditionalDatabaseAliases, targets.AdditionalServerAliases);
    }

    private static TResource FindInnerResource<TResource>(IResourceBuilder<AzureSqlDatabaseResource> builder, string name)
        where TResource : class, IResource =>
        builder.ApplicationBuilder.Resources.OfType<TResource>()
            .FirstOrDefault(resource => resource.Name == name)
            ?? throw new InvalidOperationException($"Could not find the inner {typeof(TResource).Name} resource named '{name}'.");

    internal sealed record RestoreTargets(IResource Database, IResource Server, bool IsAzureSql,
        Func<CancellationToken, Task<string>> ConnectionStringProvider,
        IReadOnlyCollection<IResource> AdditionalDatabaseAliases, IReadOnlyCollection<IResource> AdditionalServerAliases);
}
