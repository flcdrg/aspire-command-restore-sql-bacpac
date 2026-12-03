using Aspire.Hosting.ApplicationModel;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;

internal static class DependentResourceFinder
{
    public static IReadOnlyList<IResource> FindDependents(DistributedApplicationModel model, IResource database, IResource? server,
        IReadOnlyCollection<IResource>? additionalDatabaseTargets = null,
        IReadOnlyCollection<IResource>? additionalServerTargets = null)
    {
        var databaseTargets = CreateTargets(database, additionalDatabaseTargets);
        var serverTargets = CreateTargets(server, additionalServerTargets);

        bool IsTargetOrChild(IResource resource, IResource target)
        {
            var visited = new HashSet<IResource>(ReferenceEqualityComparer.Instance);
            while (visited.Add(resource))
            {
                if (ReferenceEquals(resource, target))
                {
                    return true;
                }

                if (resource is not IResourceWithParent parent)
                {
                    return false;
                }

                resource = parent.Parent;
            }

            return false;
        }

        bool IsAnyTargetOrChild(IResource resource, IReadOnlyCollection<IResource> targets) =>
            targets.Any(target => IsTargetOrChild(resource, target));

        bool IsExactTarget(IResource resource, IReadOnlyCollection<IResource> targets) =>
            targets.Any(target => ReferenceEquals(resource, target));

        bool HasMatchingDependency(IResource resource)
        {
            var annotations = resource.Annotations;
            // WaitFor(child) also adds a server wait, without a corresponding server relationship.
            var implicitServerWaits = annotations.OfType<ResourceRelationshipAnnotation>().Count(relationship =>
                relationship.Type == "WaitFor" && !IsExactTarget(relationship.Resource, serverTargets) &&
                IsAnyTargetOrChild(relationship.Resource, serverTargets));
            var serverWaits = annotations.OfType<WaitAnnotation>().Count(wait => IsExactTarget(wait.Resource, serverTargets));

            return annotations.Any(annotation => annotation switch
            {
                WaitAnnotation wait => IsAnyTargetOrChild(wait.Resource, databaseTargets) ||
                    (IsExactTarget(wait.Resource, serverTargets) && serverWaits > implicitServerWaits),
                ResourceRelationshipAnnotation relationship => IsAnyTargetOrChild(relationship.Resource, databaseTargets) ||
                    IsExactTarget(relationship.Resource, serverTargets),
                _ => false
            });
        }

        return model.Resources
            .Where(resource => !IsAnyTargetOrChild(resource, databaseTargets) && !IsAnyTargetOrChild(resource, serverTargets) && HasMatchingDependency(resource))
            .Distinct<IResource>(ReferenceEqualityComparer.Instance)
            .ToArray();
    }

    private static IReadOnlyCollection<IResource> CreateTargets(IResource? primary, IReadOnlyCollection<IResource>? additional)
    {
        var targets = new List<IResource>();
        if (primary is not null)
        {
            targets.Add(primary);
        }
        if (additional is not null)
        {
            targets.AddRange(additional);
        }

        return targets.Distinct<IResource>(ReferenceEqualityComparer.Instance).ToArray();
    }
}
