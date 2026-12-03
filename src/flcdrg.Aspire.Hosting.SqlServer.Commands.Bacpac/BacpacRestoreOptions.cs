namespace Aspire.Hosting;

/// <summary>Options for the database bacpac restore command.</summary>
public sealed class BacpacRestoreOptions
{
    /// <summary>Gets or sets the command identifier.</summary>
    public string CommandName { get; set; } = "restore-bacpac";
    /// <summary>Gets or sets the command label.</summary>
    public string DisplayName { get; set; } = "Restore .bacpac";
    /// <summary>Gets or sets the command description.</summary>
    public string Description { get; set; } = "Replace this database with the contents of a bacpac file.";
    /// <summary>Gets or sets the Fluent UI icon name.</summary>
    public string IconName { get; set; } = "ArrowUpload";
    /// <summary>Gets or sets whether to stop dependent resources by default.</summary>
    public bool StopDependentResourcesByDefault { get; set; } = true;
    /// <summary>Gets or sets the confirmation shown before executing the destructive restore.</summary>
    public string ConfirmationMessage { get; set; } = "This will replace the database and all its data. Continue?";
    /// <summary>Gets or sets an optional timeout for stopping and restoring the database.</summary>
    public TimeSpan? CommandTimeout { get; set; }
}
