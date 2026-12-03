using Aspire.Hosting.ApplicationModel;
using flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;

namespace Aspire.Hosting;

/// <summary>Adds a bacpac restore command to SQL Server databases.</summary>
public static class BacpacRestoreCommandExtensions
{
    /// <summary>Adds a destructive restore command to a SQL Server database resource.</summary>
    /// <param name="builder">The database resource builder.</param>
    /// <param name="bacpacPath">Default bacpac path, relative to the AppHost directory when not rooted.</param>
    /// <param name="configure">Optional command configuration.</param>
    /// <returns>The database builder.</returns>
    public static IResourceBuilder<SqlServerDatabaseResource> WithRestoreBacpacCommand(
        this IResourceBuilder<SqlServerDatabaseResource> builder, string? bacpacPath = null,
        Action<BacpacRestoreOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new BacpacRestoreOptions();
        configure?.Invoke(options);
        var database = builder.Resource;
        var server = database.Parent;
        var handler = new BacpacRestoreCommandHandler(database, server,
            async ct => await server.ConnectionStringExpression.GetValueAsync(ct) ?? throw new InvalidOperationException("SQL Server connection string is unavailable."),
            database.DatabaseName, false, options, builder.ApplicationBuilder.AppHostDirectory, bacpacPath);
        return builder.WithCommand(options.CommandName, options.DisplayName, handler.ExecuteAsync, handler.CreateCommandOptions());
    }
}
