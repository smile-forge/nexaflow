using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Versioning;

namespace Nexaflow.Session.Services;

/// <summary>
/// The operating systems an assembly says it is for: its assembly-level <see cref="SupportedOSPlatformAttribute"/>s and
/// <see cref="UnsupportedOSPlatformAttribute"/>s, each a platform name with an optional version (<c>windows10.0.19041</c>).
/// A <c>-windows</c> target framework generates a supported one; any other set is written in the project as an
/// <c>&lt;AssemblyAttribute&gt;</c>. Neither kind present means every OS.
/// </summary>
/// <param name="Supported">The platforms it runs on — any one of them will do. Empty: every OS not <paramref name="Unsupported"/>.</param>
/// <param name="Unsupported">The platforms it never runs on, from the version named (or any version when none is).</param>
public sealed record PlatformDeclaration(IReadOnlyList<string> Supported, IReadOnlyList<string> Unsupported)
{
    /// <summary>An assembly that names no platform: it runs everywhere .NET does.</summary>
    public static PlatformDeclaration EveryOs { get; } = new([], []);

    /// <summary>True when the OS this process runs on is one the assembly is for.</summary>
    public bool FitsThisMachine() => Fits(IsThisOs);

    /// <summary>
    /// True when the OS <paramref name="isThisOs"/> describes — asked of a platform name and the least version it must be at
    /// (null for any) — is one the assembly is for.
    /// </summary>
    internal bool Fits(Func<string, Version?, bool> isThisOs)
    {
        if (Unsupported.Any(platform => Matches(platform, isThisOs))) return false;
        return Supported.Count == 0 || Supported.Any(platform => Matches(platform, isThisOs));
    }

    public override string ToString()
    {
        if (Supported.Count == 0 && Unsupported.Count == 0) return "every OS";
        var named = new List<string>();
        if (Supported.Count > 0) named.Add(string.Join(", ", Supported));
        if (Unsupported.Count > 0) named.Add("never " + string.Join(", ", Unsupported));
        return string.Join("; ", named);
    }

    private static bool Matches(string platform, Func<string, Version?, bool> isThisOs)
    {
        var (name, version) = Split(platform);
        return name.Length > 0 && isThisOs(name, version);
    }

    /// <summary>A platform string as .NET writes it — letters, then a version — split into the two.</summary>
    internal static (string Name, Version? Version) Split(string platform)
    {
        var digits = 0;
        while (digits < platform.Length && !char.IsAsciiDigit(platform[digits])) digits++;
        var name = platform[..digits];
        if (digits == platform.Length) return (name, null);

        var number = platform[digits..];
        // "7" is a version to .NET's analyzer but not to Version.Parse, which wants two parts at least.
        return Version.TryParse(number.Contains('.') ? number : number + ".0", out var version) ? (name, version) : (name, null);
    }

    private static bool IsThisOs(string name, Version? version) => version is null
        ? OperatingSystem.IsOSPlatform(name)
        : OperatingSystem.IsOSPlatformVersionAtLeast(name, version.Major, version.Minor,
                                                     Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
}

/// <summary>
/// Reads an assembly file's <see cref="PlatformDeclaration"/> from its metadata, without loading it — so a feature or a
/// provider built for another OS is passed over before anything of it runs.
/// </summary>
public static class AssemblyPlatforms
{
    private const string VersioningNamespace = "System.Runtime.Versioning";
    private const string SupportedName       = nameof(SupportedOSPlatformAttribute);
    private const string UnsupportedName     = nameof(UnsupportedOSPlatformAttribute);

    /// <summary>
    /// What <paramref name="path"/> declares. A file that is not a .NET assembly declares nothing here, and is left to the
    /// loader to refuse and report.
    /// </summary>
    public static PlatformDeclaration Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe     = new PEReader(stream);
            if (!pe.HasMetadata) return PlatformDeclaration.EveryOs;

            var metadata = pe.GetMetadataReader();
            if (!metadata.IsAssembly) return PlatformDeclaration.EveryOs;

            List<string> supported = [], unsupported = [];
            foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = metadata.GetCustomAttribute(handle);
                var kind = AttributeName(metadata, attribute.Constructor);
                var into = kind switch
                {
                    SupportedName   => supported,
                    UnsupportedName => unsupported,
                    _               => null,
                };
                if (into is not null && PlatformOf(metadata, attribute) is { } platform) into.Add(platform);
            }
            return supported.Count == 0 && unsupported.Count == 0 ? PlatformDeclaration.EveryOs : new(supported, unsupported);
        }
        catch (BadImageFormatException)
        {
            return PlatformDeclaration.EveryOs;
        }
    }

    /// <summary>The attribute's type name when it is one of <c>System.Runtime.Versioning</c>'s, else null.</summary>
    private static string? AttributeName(MetadataReader metadata, EntityHandle constructor)
    {
        StringHandle ns, name;
        switch (constructor.Kind)
        {
            case HandleKind.MemberReference:
                var parent = metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent;
                if (parent.Kind != HandleKind.TypeReference) return null;
                var reference = metadata.GetTypeReference((TypeReferenceHandle)parent);
                (ns, name) = (reference.Namespace, reference.Name);
                break;
            case HandleKind.MethodDefinition:
                // An assembly may carry its own copy of the attribute, as older frameworks' polyfills do.
                var definition = metadata.GetTypeDefinition(metadata.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType());
                (ns, name) = (definition.Namespace, definition.Name);
                break;
            default:
                return null;
        }
        return metadata.StringComparer.Equals(ns, VersioningNamespace) ? metadata.GetString(name) : null;
    }

    /// <summary>The platform string the attribute was given: its one constructor argument.</summary>
    private static string? PlatformOf(MetadataReader metadata, CustomAttribute attribute)
    {
        var value = metadata.GetBlobReader(attribute.Value);
        const ushort prolog = 1;
        if (value.Length < sizeof(ushort) || value.ReadUInt16() != prolog) return null;
        var platform = value.ReadSerializedString();
        return string.IsNullOrWhiteSpace(platform) ? null : platform;
    }
}
