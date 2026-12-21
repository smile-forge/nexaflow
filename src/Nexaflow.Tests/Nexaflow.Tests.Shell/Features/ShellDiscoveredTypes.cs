using System.Reflection;
using Nexaflow.Features.Common;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// <see cref="IDiscoveredTypes"/> over what a test's <see cref="IShellServices"/> discovers. Each type a test offers is one it
/// compiled against, so it is loaded already, and a registry built over this builds each at once — as the app's does once the
/// features it names have loaded.
/// </summary>
internal sealed class ShellDiscoveredTypes(IShellServices shell) : IDiscoveredTypes
{
    public IReadOnlyList<IDiscoveredType> Implementing<TContract>() where TContract : class =>
        [.. (shell.DiscoverImplementations<TContract>() ?? []).Select(type => new Loaded(type))];

    private sealed class Loaded(Type type) : IDiscoveredType
    {
        public string TypeName => type.FullName ?? type.Name;

        public string? ExperienceId =>
            type.GetProperty("StaticExperienceId", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                ?.GetValue(null) as string;

        public bool IsLoaded => true;

        public bool Implements(Type contract) => contract.IsAssignableFrom(type);

        public Type? Resolve() => type;
    }
}
