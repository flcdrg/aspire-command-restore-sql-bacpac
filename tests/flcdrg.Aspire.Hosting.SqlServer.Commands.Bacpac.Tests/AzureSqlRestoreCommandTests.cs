using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests;

public sealed class AzureSqlRestoreCommandTests
{
    [Fact]
    public void WithRestoreBacpacCommand_RunAsContainer_AddsCommandToInnerDatabase()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddAzureSqlServer("sql").RunAsContainer().AddDatabase("db");
        database.WithRestoreBacpacCommand("x.bacpac");
        using var app = builder.Build();

        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        var innerDatabase = Assert.Single(model.Resources.OfType<SqlServerDatabaseResource>());
        var command = Assert.Single(innerDatabase.Annotations.OfType<ResourceCommandAnnotation>());

        Assert.Equal("restore-bacpac", command.Name);
        Assert.Contains(command.Arguments, argument => argument.Name == "bacpac-path");
        Assert.Contains(command.Arguments, argument => argument.Name == "stop-dependents");
        Assert.Same(command, Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>()));
    }

    [Fact]
    public void WithRestoreBacpacCommand_RunAsContainer_FindsOuterReferencesAndExcludesSiblingDatabases()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddAzureSqlServer("sql").RunAsContainer();
        var database = server.AddDatabase("db").WithRestoreBacpacCommand("x.bacpac");
        var sibling = server.AddDatabase("sibling");
        var dependent = builder.AddContainer("api", "image").WithReference(database).WaitFor(database);
        var siblingDependent = builder.AddContainer("sibling-api", "image").WithReference(sibling).WaitFor(sibling);
        var targets = AzureSqlBacpacRestoreCommandExtensions.ResolveTargets(database);
        using var app = builder.Build();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        var dependents = DependentResourceFinder.FindDependents(model, targets.Database, targets.Server,
            targets.AdditionalDatabaseAliases, targets.AdditionalServerAliases);

        Assert.Equal(new IResource[] { dependent.Resource }, dependents);
        Assert.DoesNotContain(siblingDependent.Resource, dependents);
        Assert.Contains(dependent.Resource.Annotations.OfType<WaitAnnotation>(), wait =>
            ReferenceEquals(wait.Resource, server.Resource));
    }

    [Fact]
    public async Task WithRestoreBacpacCommand_RunAsContainerAfterRegistration_ResolvesInnerTargetsLazily()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddAzureSqlServer("sql");
        var database = server.AddDatabase("db").WithRestoreBacpacCommand("missing.bacpac");
        server.RunAsContainer();
        var targets = AzureSqlBacpacRestoreCommandExtensions.ResolveTargets(database);
        using var app = builder.Build();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        var innerDatabase = Assert.Single(model.Resources.OfType<SqlServerDatabaseResource>());
        var command = Assert.Single(innerDatabase.Annotations.OfType<ResourceCommandAnnotation>());
        using var services = new ServiceCollection().BuildServiceProvider();

        Assert.False(targets.IsAzureSql);
        Assert.Same(database.Resource, targets.Database);
        Assert.Same(server.Resource, targets.Server);
        Assert.Contains(innerDatabase, targets.AdditionalDatabaseAliases);
        Assert.Contains(Assert.Single(model.Resources.OfType<SqlServerServerResource>()), targets.AdditionalServerAliases);

        var result = await command.ExecuteCommand(new ExecuteCommandContext
        {
            Services = services,
            ResourceName = "db",
            CancellationToken = CancellationToken.None,
            Logger = NullLogger.Instance,
            Arguments = new InteractionInputCollection([
                new InteractionInput { Name = "bacpac-path", InputType = InputType.Text, Value = "missing.bacpac" },
                new InteractionInput { Name = "stop-dependents", InputType = InputType.Boolean, Value = "false" }
            ])
        });

        Assert.False(result.Success);
        Assert.Contains("not found", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveTargets_AzureSqlContainerUsesAzureDropSemantics()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddAzureSqlServer("sql")
            .RunAsContainer(container => container.WithImage("mssql/azure-sql-db-server", "latest"));
        var database = server.AddDatabase("db");

        var targets = AzureSqlBacpacRestoreCommandExtensions.ResolveTargets(database);

        Assert.True(targets.IsAzureSql);
        Assert.False(targets.IsProvisionedAzureSql);
    }

    [Fact]
    public void WithRestoreBacpacCommand_Provisioned_AddsCommandToAzureDatabase()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddAzureSqlServer("sql").AddDatabase("db");
        database.WithRestoreBacpacCommand("x.bacpac");
        using var app = builder.Build();

        var model = app.Services.GetRequiredService<DistributedApplicationModel>();
        var visibleDatabase = Assert.Single(model.Resources.OfType<AzureSqlDatabaseResource>());
        var command = Assert.Single(visibleDatabase.Annotations.OfType<ResourceCommandAnnotation>());

        Assert.Equal("restore-bacpac", command.Name);
        Assert.Contains(command.Arguments, argument => argument.Name == "bacpac-path");
        Assert.Contains(command.Arguments, argument => argument.Name == "stop-dependents");
    }
}
