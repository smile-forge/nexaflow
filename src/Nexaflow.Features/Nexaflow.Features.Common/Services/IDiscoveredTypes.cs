using System;
using System.Collections.Generic;

namespace Nexaflow.Features.Common;

/// <summary>
/// The types the features implement a contract with, known from the session's discovery index: the lazy form of
/// <see cref="IShellServices.DiscoverImplementations{TInterface}"/>. Listing them loads nothing; a feature's assembly is loaded
/// and activated only when one of its types is resolved, so a feature that takes extensions from the others — the file
/// system's actions, viewlets and This PC rows — can name every one at once and load only those a moment needs. A feature's
/// constructor asks for it.
/// </summary>
public interface IDiscoveredTypes
{
    /// <summary>Every type implementing <typeparamref name="TContract"/>, in the index's order, with no assembly loaded.</summary>
    IReadOnlyList<IDiscoveredType> Implementing<TContract>() where TContract : class;
}

/// <summary>A type known from the discovery index: what the index records of it, and the type itself once resolved.</summary>
public interface IDiscoveredType
{
    /// <summary>The type's full name.</summary>
    string TypeName { get; }

    /// <summary>The <c>StaticExperienceId</c> a file action declares, as the index read it without loading the action; null for
    /// a type that declares none.</summary>
    string? ExperienceId { get; }

    /// <summary>Whether the type's assembly is loaded already, so that resolving it costs nothing.</summary>
    bool IsLoaded { get; }

    /// <summary>Whether the type also implements <paramref name="contract"/>, as the index records it — asked without loading
    /// anything.</summary>
    bool Implements(Type contract);

    /// <summary>Loads and activates the type's assembly the first time, and returns the type; null when it cannot be
    /// resolved. Safe on any thread.</summary>
    Type? Resolve();
}
