using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;

internal static class DependentResourceController
{
    private sealed class StoppedResources : List<IResource>
    {
        public Dictionary<IResource, List<string>> InstanceIds { get; } = new(ReferenceEqualityComparer.Instance);
    }

    public static async Task<IReadOnlyList<IResource>> StopAsync(IServiceProvider services, IReadOnlyList<IResource> resources, ILogger logger, CancellationToken cancellationToken)
    {
        var notifications = services.GetRequiredService<ResourceNotificationService>();
        var commands = services.GetRequiredService<ResourceCommandService>();
        var stopped = new StoppedResources();
        var errors = new List<Exception>();

        try
        {
            var currentInstances = await GetCurrentInstancesAsync(notifications, logger).ConfigureAwait(false);
            foreach (var resource in resources.Distinct<IResource>(ReferenceEqualityComparer.Instance))
            {
                foreach (var id in currentInstances.Where(instance => ReferenceEquals(instance.Resource, resource)).Select(instance => instance.ResourceId).Distinct(StringComparer.Ordinal))
                {
                    if (!notifications.TryGetCurrentState(id, out var current) ||
                        !string.Equals(current.Snapshot.State?.Text, KnownResourceStates.Running, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    try
                    {
                        var result = await commands.ExecuteCommandAsync(id, KnownResourceCommands.StopCommand, cancellationToken).ConfigureAwait(false);
                        if (!result.Success)
                        {
                            throw new InvalidOperationException(result.Message ?? "Stop command failed.");
                        }

                        if (!stopped.InstanceIds.TryGetValue(resource, out var ids))
                        {
                            stopped.Add(resource);
                            stopped.InstanceIds.Add(resource, ids = []);
                        }
                        ids.Add(id);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Failed to stop dependent resource {ResourceId}", id);
                        errors.Add(ex);
                    }
                }
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            await Task.WhenAll(stopped.InstanceIds.SelectMany(pair => pair.Value.Select(id =>
                notifications.WaitForResourceAsync(pair.Key.Name, state =>
                    string.Equals(state.ResourceId, id, StringComparison.Ordinal) &&
                    KnownResourceStates.TerminalStates.Contains(state.Snapshot.State?.Text, StringComparer.OrdinalIgnoreCase), timeout.Token)))).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (errors.Count != 0)
            {
                throw new AggregateException("One or more dependent resources could not be stopped.", errors);
            }
            return stopped;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not stop all dependent resources; restarting those already stopped");
            await StartAsync(services, stopped, logger, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<IReadOnlyList<ResourceEvent>> GetCurrentInstancesAsync(ResourceNotificationService notifications, ILogger logger)
    {
        // Aspire 17 WatchAsync yields its current snapshots synchronously before waiting for updates.
        using var cancellation = new CancellationTokenSource();
        await using var watcher = notifications.WatchAsync(cancellation.Token).GetAsyncEnumerator();
        var instances = new List<ResourceEvent>();
        while (true)
        {
            var next = watcher.MoveNextAsync();
            if (!next.IsCompleted)
            {
                cancellation.Cancel();
                try
                {
                    await next.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    logger.LogTrace("Operation canceled while fetching current instances.");
                }
                break;
            }
            if (!await next.ConfigureAwait(false))
            {
                break;
            }
            instances.Add(watcher.Current);
        }
        return instances;
    }

    public static async Task StartAsync(IServiceProvider services, IReadOnlyList<IResource> resources, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            var commands = services.GetRequiredService<ResourceCommandService>();
            foreach (var resource in resources.Distinct<IResource>(ReferenceEqualityComparer.Instance))
            {
                if (resources is StoppedResources stopped && stopped.InstanceIds.TryGetValue(resource, out var ids))
                {
                    foreach (var id in ids)
                    {
                        await StartOneAsync(() => commands.ExecuteCommandAsync(id, KnownResourceCommands.StartCommand, cancellationToken), id, logger).ConfigureAwait(false);
                    }
                }
                else
                {
                    await StartOneAsync(() => commands.ExecuteCommandAsync(resource, KnownResourceCommands.StartCommand, cancellationToken), resource.Name, logger).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to start dependent resources");
        }
    }

    private static async Task StartOneAsync(Func<Task<ExecuteCommandResult>> start, string id, ILogger logger)
    {
        try
        {
            var result = await start().ConfigureAwait(false);
            if (!result.Success)
            {
                logger.LogWarning("Failed to start dependent resource {ResourceId}: {Message}", id, result.Message);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to start dependent resource {ResourceId}", id);
        }
    }
}
