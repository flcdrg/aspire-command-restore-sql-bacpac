using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests;

public class SqlServerRestoreCommandTests
{
    [Fact]
    public void Registration_ResolvesRelativePathAndSetsDefaultArguments()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddSqlServer("sql").AddDatabase("db");

        Assert.Same(database, database.WithRestoreBacpacCommand("bacpacs/x.bacpac"));
        var command = Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == "restore-bacpac");
        var path = Assert.Single(command.Arguments, a => a.Name == "bacpac-path");
        var stop = Assert.Single(command.Arguments, a => a.Name == "stop-dependents");
        Assert.True(path.Required);
        Assert.Equal(Path.GetFullPath("bacpacs/x.bacpac", builder.AppHostDirectory), path.Value);
        Assert.Equal("True", stop.Value);
    }

    [Fact]
    public void Registration_AppliesCustomOptionsAndPreservesAbsolutePath()
    {
        var builder = DistributedApplication.CreateBuilder();
        var absolutePath = Path.GetFullPath("bacpacs/absolute.bacpac", builder.AppHostDirectory);
        var database = builder.AddSqlServer("sql").AddDatabase("db").WithRestoreBacpacCommand(absolutePath, options =>
        {
            options.CommandName = "custom-restore";
            options.DisplayName = "Custom restore";
            options.StopDependentResourcesByDefault = false;
        });

        var command = Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == "custom-restore");
        Assert.Equal("Custom restore", command.DisplayName);
        Assert.Equal(absolutePath, Assert.Single(command.Arguments, a => a.Name == "bacpac-path").Value);
        Assert.Equal("False", Assert.Single(command.Arguments, a => a.Name == "stop-dependents").Value);
    }

    [Fact]
    public void Registration_NoPath_RequiresCallerInput()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddSqlServer("sql").AddDatabase("db").WithRestoreBacpacCommand();
        var command = Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == "restore-bacpac");
        var path = Assert.Single(command.Arguments, a => a.Name == "bacpac-path");

        Assert.True(path.Required);
        Assert.Null(path.Value);
    }

    [Theory]
    [InlineData("Running", HealthStatus.Healthy, ResourceCommandState.Enabled)]
    [InlineData("Running", HealthStatus.Unhealthy, ResourceCommandState.Disabled)]
    [InlineData("Running", HealthStatus.Degraded, ResourceCommandState.Disabled)]
    [InlineData("Stopped", HealthStatus.Healthy, ResourceCommandState.Disabled)]
    [InlineData(null, HealthStatus.Healthy, ResourceCommandState.Disabled)]
    public void UpdateState_ReflectsResourceStateAndHealth(string? state, HealthStatus health, ResourceCommandState expected)
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddSqlServer("sql").AddDatabase("db").WithRestoreBacpacCommand();
        var command = Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == "restore-bacpac");
        using var services = new ServiceCollection().BuildServiceProvider();
        var snapshot = new CustomResourceSnapshot { ResourceType = "test", Properties = [], State = state is null ? null : new ResourceStateSnapshot(state, null) }
            .WithHealthReports([new HealthReportSnapshot("health", health, null, null)]);

        Assert.Equal(expected, command.UpdateState(new UpdateCommandStateContext { ResourceSnapshot = snapshot, Services = services }));
    }

    [Fact]
    public async Task Execute_MissingFile_ReturnsResolvedPathWithoutConnecting()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddSqlServer("sql").AddDatabase("db").WithRestoreBacpacCommand("bacpacs/missing.bacpac");
        var command = Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == "restore-bacpac");
        using var services = new ServiceCollection().BuildServiceProvider();

        var result = await command.ExecuteCommand(Context(services));

        Assert.False(result.Success);
        Assert.Contains("not found", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Path.GetFullPath("bacpacs/missing.bacpac", builder.AppHostDirectory), result.Message);
    }

    [Fact]
    public async Task Execute_SuppliedPathOverridesDefault_ResolvesRelativeToAppHost()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddSqlServer("sql").AddDatabase("db").WithRestoreBacpacCommand("bacpacs/default.bacpac");
        var command = Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == "restore-bacpac");
        using var services = new ServiceCollection().BuildServiceProvider();

        var result = await command.ExecuteCommand(Context(services, "bacpacs/override.bacpac"));

        Assert.False(result.Success);
        Assert.Contains(Path.GetFullPath("bacpacs/override.bacpac", builder.AppHostDirectory), result.Message);
        Assert.DoesNotContain("default.bacpac", result.Message);
    }

    [Fact]
    public async Task Execute_MissingPath_ReturnsRequiredError()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddSqlServer("sql").AddDatabase("db").WithRestoreBacpacCommand();
        var command = Assert.Single(database.Resource.Annotations.OfType<ResourceCommandAnnotation>(), c => c.Name == "restore-bacpac");
        using var services = new ServiceCollection().BuildServiceProvider();

        var result = await command.ExecuteCommand(Context(services));

        Assert.False(result.Success);
        Assert.Contains("path is required", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Execute_ConcurrentRestoreRejected_LockReleasedAfterFailure()
    {
        var builder = DistributedApplication.CreateBuilder();
        var database = builder.AddSqlServer("sql").AddDatabase("db");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new BacpacRestoreCommandHandler(database.Resource, database.Resource.Parent, _ =>
        {
            entered.SetResult();
            return release.Task;
        }, "db", false, new BacpacRestoreOptions { StopDependentResourcesByDefault = false }, builder.AppHostDirectory);
        using var services = new ServiceCollection().BuildServiceProvider();
        var existingPath = typeof(SqlServerRestoreCommandTests).Assembly.Location;
        var first = handler.ExecuteAsync(Context(services, existingPath));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var concurrent = await handler.ExecuteAsync(Context(services, existingPath));
            Assert.False(concurrent.Success);
            Assert.Contains("already running", concurrent.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            release.TrySetException(new InvalidOperationException("provider failed"));
            var failed = await first;
            Assert.False(failed.Success);
            Assert.Contains("provider failed", failed.Message);
        }

        var subsequent = await handler.ExecuteAsync(Context(services, "missing-after-failure.bacpac"));
        Assert.False(subsequent.Success);
        Assert.Contains("not found", subsequent.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static ExecuteCommandContext Context(IServiceProvider services, string? path = null) => new()
    {
        Services = services,
        ResourceName = "db",
        CancellationToken = CancellationToken.None,
        Logger = NullLogger.Instance,
        Arguments = new InteractionInputCollection([
            new InteractionInput { Name = "bacpac-path", InputType = InputType.Text, Value = path },
            new InteractionInput { Name = "stop-dependents", InputType = InputType.Boolean }
        ])
    };
}
