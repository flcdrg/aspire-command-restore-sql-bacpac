using Microsoft.SqlServer.Dac;

namespace Aspire.Hosting;

/// <summary>Options for the Azure SQL bacpac restore command.</summary>
/// <remarks>This wraps the shared restore-command options and adds Azure SQL database sizing options.</remarks>
public sealed class AzureBacpacRestoreOptions
{
    private readonly BacpacRestoreOptions _commandOptions = new();

    /// <summary>Gets or sets the Azure SQL edition, service objective, and maximum size used when importing.</summary>
    public DacAzureDatabaseSpecification? DatabaseSpecification { get; set; }

    /// <summary>Gets or sets the command identifier.</summary>
    public string CommandName { get => _commandOptions.CommandName; set => _commandOptions.CommandName = value; }
    /// <summary>Gets or sets the command label.</summary>
    public string DisplayName { get => _commandOptions.DisplayName; set => _commandOptions.DisplayName = value; }
    /// <summary>Gets or sets the command description.</summary>
    public string Description { get => _commandOptions.Description; set => _commandOptions.Description = value; }
    /// <summary>Gets or sets the Fluent UI icon name.</summary>
    public string IconName { get => _commandOptions.IconName; set => _commandOptions.IconName = value; }
    /// <summary>Gets or sets whether to stop dependent resources by default.</summary>
    public bool StopDependentResourcesByDefault
    {
        get => _commandOptions.StopDependentResourcesByDefault;
        set => _commandOptions.StopDependentResourcesByDefault = value;
    }
    /// <summary>Gets or sets the confirmation shown before executing the destructive restore.</summary>
    public string ConfirmationMessage
    {
        get => _commandOptions.ConfirmationMessage;
        set => _commandOptions.ConfirmationMessage = value;
    }
    /// <summary>Gets or sets an optional timeout for stopping and restoring the database.</summary>
    public TimeSpan? CommandTimeout { get => _commandOptions.CommandTimeout; set => _commandOptions.CommandTimeout = value; }

    internal BacpacRestoreOptions CommandOptions => _commandOptions;
}
