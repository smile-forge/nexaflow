using Nexaflow.Features.Common;

namespace Nexaflow.Session.Services;

/// <summary>
/// The discovery index as a feature reads it lazily (<see cref="IDiscoveredTypes"/>): the types the index names for a contract,
/// each loaded from its assembly — which activates it — only when resolved.
/// </summary>
internal sealed class CatalogTypes(FeatureCatalog catalog) : IDiscoveredTypes
{
    public IReadOnlyList<IDiscoveredType> Implementing<TContract>() where TContract : class =>
        [.. catalog.EntriesImplementing(typeof(TContract)).Select(found => new Entry(catalog, found.File, found.Entry))];

    private sealed class Entry(FeatureCatalog catalog, string file, FeatureCatalog.TypeEntry entry) : IDiscoveredType
    {
        public string TypeName => entry.Name;

        public string? ExperienceId => entry.ExperienceId;

        public bool IsLoaded => catalog.IsAssemblyLoaded(file);

        public bool Implements(Type contract) => contract.FullName is { } key && entry.Contracts.Contains(key);

        public Type? Resolve() => catalog.ResolveType(file, entry.Name);
    }
}
