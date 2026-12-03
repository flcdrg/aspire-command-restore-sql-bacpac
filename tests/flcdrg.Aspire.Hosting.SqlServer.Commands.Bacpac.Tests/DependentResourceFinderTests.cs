using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests;

public class DependentResourceFinderTests
{
    [Fact]
    public void FindDependents_MatchesWaitsAndReferences_InModelOrder()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddSqlServer("sql");
        var database = server.AddDatabase("db");
        var waits = builder.AddContainer("waits", "image").WaitFor(database);
        var references = builder.AddContainer("references", "image").WithReference(database);
        var serverReference = builder.AddContainer("server-reference", "image").WithReference(server);
        builder.AddContainer("unrelated", "image");
        var both = builder.AddContainer("both", "image").WaitFor(database).WithReference(database);
        using var app = builder.Build();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        var result = DependentResourceFinder.FindDependents(model, database.Resource, server.Resource);

        Assert.Equal(new IResource[] { waits.Resource, references.Resource, serverReference.Resource, both.Resource }, result);
        Assert.Equal(new IResource[] { waits.Resource, references.Resource, both.Resource },
            DependentResourceFinder.FindDependents(model, database.Resource, null));
    }

    [Fact]
    public void FindDependents_ExcludesSiblingDatabaseReferences_ButIncludesServerReferences()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddSqlServer("sql");
        var database = server.AddDatabase("db1");
        var sibling = server.AddDatabase("db2");
        builder.AddContainer("sibling-wait", "image").WaitFor(sibling);
        builder.AddContainer("sibling-reference", "image").WithReference(sibling);
        var siblingChild = builder.AddResource(new ChildResource("sibling-child", sibling.Resource));
        builder.AddContainer("sibling-child-wait", "image").WaitFor(siblingChild);
        var serverReference = builder.AddContainer("server-reference", "image").WithReference(server);
        var serverWait = builder.AddContainer("server-wait", "image").WaitFor(server);
        var both = builder.AddContainer("sibling-and-server", "image").WaitFor(sibling).WaitFor(server);
        using var app = builder.Build();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        var result = DependentResourceFinder.FindDependents(model, database.Resource, server.Resource);

        Assert.Equal(new IResource[] { serverReference.Resource, serverWait.Resource, both.Resource }, result);
    }

    [Fact]
    public void FindDependents_MatchesDescendantTargets_ButExcludesTheirChildren()
    {
        var builder = DistributedApplication.CreateBuilder();
        var server = builder.AddSqlServer("sql");
        var database = server.AddDatabase("db");
        var inner = builder.AddResource(new ChildResource("inner", database.Resource));
        var nested = builder.AddResource(new ChildResource("nested", inner.Resource));
        var excluded = builder.AddResource(new ChildResource("excluded", nested.Resource)).WaitFor(database);
        var waitsForInner = builder.AddContainer("waits-inner", "image").WaitFor(nested);
        var referencesInner = builder.AddContainer("references-inner", "image");
        referencesInner.Resource.Annotations.Add(new ResourceRelationshipAnnotation(inner.Resource, "reference"));
        using var app = builder.Build();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        var result = DependentResourceFinder.FindDependents(model, database.Resource, server.Resource);

        Assert.Equal(new IResource[] { waitsForInner.Resource, referencesInner.Resource }, result);
        Assert.DoesNotContain(excluded.Resource, result);
    }

    [Fact]
    public async Task Controller_StopsAndRestartsOnlyRunningInstances()
    {
        var builder = DistributedApplication.CreateBuilder();
        var parent = builder.AddSqlServer("sql");
        var resource = builder.AddResource(new ChildResource("dependent", parent.Resource));
        var stops = new List<string>();
        var starts = new List<string>();
        resource.WithCommand(KnownResourceCommands.StopCommand, "stop", async context =>
        {
            stops.Add(context.ResourceName);
            var notifications = context.Services.GetRequiredService<ResourceNotificationService>();
            await notifications.PublishUpdateAsync(resource.Resource, context.ResourceName, snapshot => snapshot with { State = KnownResourceStates.Exited });
            return CommandResults.Success();
        });
        resource.WithCommand(KnownResourceCommands.StartCommand, "start", context =>
        {
            starts.Add(context.ResourceName);
            return Task.FromResult(CommandResults.Success());
        });
        using var app = builder.Build();
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();
        await notifications.PublishUpdateAsync(resource.Resource, "replica-running", snapshot => snapshot with { State = KnownResourceStates.Running });
        await notifications.PublishUpdateAsync(resource.Resource, "replica-stopped", snapshot => snapshot with { State = KnownResourceStates.Exited });

        var stopped = await DependentResourceController.StopAsync(app.Services, [resource.Resource], NullLogger.Instance, CancellationToken.None);
        await DependentResourceController.StartAsync(app.Services, stopped, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(new IResource[] { resource.Resource }, stopped);
        Assert.Equal(new[] { "replica-running" }, stops);
        Assert.Equal(new[] { "replica-running" }, starts);
    }

    [Fact]
    public async Task Controller_StopFailureRestartsSuccessfulStopsAndThrows()
    {
        var builder = DistributedApplication.CreateBuilder();
        var parent = builder.AddSqlServer("sql");
        var first = builder.AddResource(new ChildResource("first", parent.Resource));
        var second = builder.AddResource(new ChildResource("second", parent.Resource));
        var restarted = false;
        first.WithCommand(KnownResourceCommands.StopCommand, "stop", async context =>
        {
            await context.Services.GetRequiredService<ResourceNotificationService>().PublishUpdateAsync(first.Resource, context.ResourceName, snapshot => snapshot with { State = KnownResourceStates.Exited });
            return CommandResults.Success();
        });
        first.WithCommand(KnownResourceCommands.StartCommand, "start", _ =>
        {
            restarted = true;
            return Task.FromResult(CommandResults.Success());
        });
        second.WithCommand(KnownResourceCommands.StopCommand, "stop", _ => Task.FromResult(CommandResults.Failure("failed")));
        using var app = builder.Build();
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();
        await notifications.PublishUpdateAsync(first.Resource, "first-id", snapshot => snapshot with { State = KnownResourceStates.Running });
        await notifications.PublishUpdateAsync(second.Resource, "second-id", snapshot => snapshot with { State = KnownResourceStates.Running });

        await Assert.ThrowsAsync<AggregateException>(() => DependentResourceController.StopAsync(app.Services, [first.Resource, second.Resource], NullLogger.Instance, CancellationToken.None));
        Assert.True(restarted);
    }

    [Fact]
    public async Task Controller_CancellationCompensatesAlreadyStoppedResources()
    {
        var builder = DistributedApplication.CreateBuilder();
        var parent = builder.AddSqlServer("sql");
        var resource = builder.AddResource(new ChildResource("dependent", parent.Resource));
        using var cancellation = new CancellationTokenSource();
        var restarted = false;
        resource.WithCommand(KnownResourceCommands.StopCommand, "stop", async context =>
        {
            await context.Services.GetRequiredService<ResourceNotificationService>().PublishUpdateAsync(resource.Resource, context.ResourceName, snapshot => snapshot with { State = KnownResourceStates.Exited });
            cancellation.Cancel();
            return CommandResults.Success();
        });
        resource.WithCommand(KnownResourceCommands.StartCommand, "start", _ =>
        {
            restarted = true;
            return Task.FromResult(CommandResults.Success());
        });
        using var app = builder.Build();
        await app.Services.GetRequiredService<ResourceNotificationService>().PublishUpdateAsync(resource.Resource, "replica-id", snapshot => snapshot with { State = KnownResourceStates.Running });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DependentResourceController.StopAsync(app.Services, [resource.Resource], NullLogger.Instance, cancellation.Token));
        Assert.True(restarted);
    }

    private sealed class ChildResource(string name, IResource parent) : Resource(name), IResourceWithParent, IResourceWithWaitSupport
    {
        public IResource Parent { get; } = parent;
    }
}
