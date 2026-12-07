using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Nexaflow.Features.Common;
using Nexaflow.Features.Executable.Services;
using Nexaflow.IO.Pe;
using Nexaflow.Localization;

namespace Nexaflow.Features.Executable.Models;

/// <summary>
/// What the inspector says about one parsed <see cref="PeImage"/>: every card, tree, list and summary its sections show, and the text
/// the assistant reads, each read off the parse and touching the file again only through the image's mapped buffer. Words come in the
/// user's language and every row that names a place in the file carries the bytes "View in hex" opens. What is on screen, what is
/// picked and what is still being worked out is the view-model's.
/// </summary>
internal sealed class PeReport(PeImage image, string filePath)
{
    public PeImage Image => image;

    private FileByteRange Range(long offset, long length, string label) => new(filePath, offset, length, label);

    // ── The banner ────────────────────────────────────────────────────────────

    /// <summary>The one line under the file's name: format, machine, subsystem, kind, runtime and size.</summary>
    public string Summary()
    {
        var parts = new List<string>
        {
            image.Is64Bit ? "PE32+" : "PE32",
            image.Machine.ToString(),
        };
        if (image.OptionalHeader is { } oh) parts.Add(oh.Subsystem.ToString());
        if (image.IsDriver)      parts.Add("driver");
        else if (image.IsDll)    parts.Add("DLL");
        if (image.Clr.IsManaged) parts.Add(image.Clr.IsWindowsRuntime ? Str.Get("Executable.Inspector.WinRTMetadata") : ".NET");
        parts.Add(FormatSize(image.Length));
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The binary's own icon as a whole <c>.ico</c> — every size it carries, the classic and the PNG-compressed alike, for the view's
    /// decoder to pick from — or null where it has none, or none that reassembles.
    /// </summary>
    public byte[]? Icon()
    {
        try
        {
            return PeIcons.Primary(image)?.IcoBytes;
        }
        catch (Exception)
        {
            // A malformed icon is not worth surfacing; the banner just shows no picture.
            return null;
        }
    }

    // ── Overview ──────────────────────────────────────────────────────────────

    public IReadOnlyList<InspectorCard> OverviewCards()
    {
        var cards = new List<InspectorCard>();
        if (VersionCard() is { } version) cards.Add(version);

        var dos  = image.DosHeader;
        var coff = image.CoffHeader;
        var oh   = image.OptionalHeader;

        if (dos is not null)
            cards.Add(new InspectorCard(Str.Get("Executable.Inspector.DOSHeader"),
            [
                new(Str.Get("Executable.Inspector.Signature"),  $"0x{dos.Magic:X4} (MZ)"),
                new(Str.Get("Executable.Inspector.NTHeader"),  $"0x{dos.NtHeaderOffset:X}", "e_lfanew",
                    Range(dos.NtHeaderOffset, 4, Str.Get("Executable.Inspector.PESignature"))),
                new(Str.Get("Executable.Inspector.DOSStub"),   dos.HasCustomStub ? Str.Get("Executable.Inspector.NonStandard") : Str.Get("Executable.Inspector.StandardLinkerStub"),
                    Str.Format("Executable.Overview.BytesFormat", dos.StubBytes.Length),
                    dos.StubBytes.Length > 0 ? Range(0x40, dos.StubBytes.Length, Str.Get("Executable.Inspector.DOSStub")) : null),
            ]));

        if (coff is not null)
            cards.Add(new InspectorCard(Str.Get("Executable.Inspector.COFFHeader"),
            [
                new(Str.Get("Executable.Inspector.Machine"),        coff.Machine.ToString(), $"0x{(ushort)coff.Machine:X4}"),
                new(Str.Get("Executable.Inspector.Sections"),       coff.NumberOfSections.ToString()),
                new(Str.Get("Executable.Inspector.Timestamp"),      image.BuildTimestamp?.ToString("u")
                                      ?? (image.Debug.IsDeterministic
                                          ? Str.Get("Executable.Inspector.ReproducibleBuildContentHashNotA")
                                          : Str.Get("Executable.Inspector.NotSet")),
                                      $"0x{coff.TimeDateStamp:X8}"),
                new(Str.Get("Executable.Inspector.Characteristics"), Flags(coff.Characteristics), $"0x{(ushort)coff.Characteristics:X4}"),
            ]));

        if (oh is not null)
            cards.Add(new InspectorCard(Str.Get("Executable.Inspector.OptionalHeader"),
            [
                new(Str.Get("Executable.Inspector.Magic"),            oh.Is64Bit ? Str.Get("Executable.Inspector.PE3264Bit") : Str.Get("Executable.Inspector.PE3232Bit"), $"0x{oh.Magic:X4}"),
                new(Str.Get("Executable.Inspector.Linker"),           oh.LinkerVersion),
                new(Str.Get("Executable.Inspector.EntryPoint"),      $"0x{oh.AddressOfEntryPoint:X8}", "RVA",
                    image.RvaToFileOffset(oh.AddressOfEntryPoint) is { } entry
                        ? Range(entry, 64, Str.Get("Executable.Inspector.EntryPoint")) : null),
                new(Str.Get("Executable.Inspector.ImageBase"),       $"0x{oh.ImageBase:X}"),
                new(Str.Get("Executable.Inspector.SectionAlignment"), $"0x{oh.SectionAlignment:X}"),
                new(Str.Get("Executable.Inspector.FileAlignment"),   $"0x{oh.FileAlignment:X}"),
                new(Str.Get("Executable.Inspector.SizeOfImage"),    FormatSize(oh.SizeOfImage)),
                new(Str.Get("Executable.Inspector.Subsystem"),        oh.Subsystem.ToString(), Str.Format("Executable.Overview.SubsystemVersionFormat", oh.SubsystemVersion)),
                new(Str.Get("Executable.Inspector.DLLCharacteristics"), Flags(oh.DllCharacteristics), $"0x{(ushort)oh.DllCharacteristics:X4}"),
                new(Str.Get("Executable.Inspector.Checksum"),         $"0x{oh.CheckSum:X8}"),
            ]));

        cards.Add(new InspectorCard(Str.Get("Executable.Inspector.DataDirectories"),
            image.DataDirectories.Where(d => d.IsPresent).Select(d => new InspectorRow(
                d.Kind.ToString(),
                $"RVA 0x{d.VirtualAddress:X8}",
                FormatSize(d.Size),
                // The security directory is the one whose "RVA" is really a file offset.
                d.Kind == PeDirectory.Security
                    ? Range(d.VirtualAddress, d.Size, Str.Get("Executable.Inspector.CertificateTable"))
                    : image.RvaToFileOffset(d.VirtualAddress) is { } off
                        ? Range(off, d.Size, d.Kind.ToString())
                        : null)))
            { Note = image.DataDirectories.All(d => !d.IsPresent) ? Str.Get("Executable.Inspector.NoDirectoriesArePresent") : null });

        cards.Add(new InspectorCard(Str.Get("Executable.Inspector.File"),
        [
            new(Str.Get("Executable.Inspector.Size"),    FormatSize(image.Length)),
            new("SHA-256", image.Sha256 ?? "—"),
            new("MD5",     image.Md5 ?? "—"),
            new("ImpHash", image.ImpHash ?? Str.Get("Executable.Inspector.NoImports")),
        ]));

        return cards;
    }

    private InspectorCard? VersionCard()
    {
        if (image.Version is { IsEmpty: true }) return null;

        var version = image.Version;
        var rows = new List<InspectorRow>
        {
            new(Str.Get("Executable.Inspector.FileVersion"),    version.FileVersion),
            new(Str.Get("Executable.Inspector.ProductVersion"), version.ProductVersion),
        };
        foreach (var (name, value) in new[]
                 {
                     (Str.Get("Executable.Inspector.Company"),     version.CompanyName),
                     (Str.Get("Executable.Inspector.Description"), version.FileDescription),
                     (Str.Get("Executable.Inspector.Product"),     version.ProductName),
                     (Str.Get("Executable.Inspector.OriginalName"), version.OriginalFilename),
                     (Str.Get("Executable.Inspector.InternalName"), version.InternalName),
                     (Str.Get("Executable.Inspector.Copyright"),   version.LegalCopyright),
                 })
            if (value is { Length: > 0 }) rows.Add(new InspectorRow(name, value));

        if (version.IsDebugBuild)  rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Build"), Str.Get("Executable.Inspector.MarkedAsADebugBuild")) { Tone = InspectorTone.Warning });
        if (version.IsPrerelease)  rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Build"), Str.Get("Executable.Inspector.MarkedAsPreRelease"))   { Tone = InspectorTone.Warning });

        return new InspectorCard(Str.Get("Executable.Inspector.VersionInfo"), rows);
    }

    /// <summary>Every section, closed, with its addresses, sizes, flags, entropy and hash beneath it.</summary>
    public IReadOnlyList<InspectorNode> SectionNodes()
    {
        var nodes = new List<InspectorNode>();
        foreach (var section in image.Sections)
        {
            var node = new InspectorNode(
                section.Name.Length > 0 ? section.Name : Str.Get("Executable.Unnamed"),
                Str.Format("Executable.Sections.DetailFormat", section.Permissions, section.VirtualAddress,
                           FormatSize(section.VirtualSize), FormatSize(section.RawSize), section.RawPointer) +
                (section.Entropy is { } h ? $"  H={h:F2}" : ""),
                section.RawSize > 0 ? Range(section.RawPointer, section.RawSize, section.Name) : null)
            { Payload = section, IsExpanded = false };

            node.Children.Add(new InspectorNode(Str.Get("Executable.Inspector.VirtualAddress"), $"0x{section.VirtualAddress:X8}"));
            node.Children.Add(new InspectorNode(Str.Get("Executable.Inspector.VirtualSize"),    $"0x{section.VirtualSize:X8} ({FormatSize(section.VirtualSize)})"));
            node.Children.Add(new InspectorNode(Str.Get("Executable.Inspector.RawOffset"),      $"0x{section.RawPointer:X8}",
                section.RawSize > 0 ? Range(section.RawPointer, section.RawSize, section.Name) : null));
            node.Children.Add(new InspectorNode(Str.Get("Executable.Inspector.RawSize"),        $"0x{section.RawSize:X8} ({FormatSize(section.RawSize)})"));
            node.Children.Add(new InspectorNode(Str.Get("Executable.Inspector.Characteristics"), $"{Flags(section.Characteristics)} (0x{(uint)section.Characteristics:X8})"));
            if (section.Entropy is { } entropy)
                node.Children.Add(new InspectorNode(Str.Get("Executable.Inspector.Entropy"), Str.Format("Executable.Sections.EntropyFormat", entropy)));
            if (section.Md5 is { } md5)
                node.Children.Add(new InspectorNode("MD5", md5));

            nodes.Add(node);
        }
        return nodes;
    }

    /// <summary>How many base relocations there are and of what kind, or why there are none.</summary>
    public string RelocationSummary()
    {
        var relocations = image.Relocations;
        if (relocations.IsEmpty)
            return image.CoffHeader?.Characteristics.HasFlag(PeFileCharacteristics.RelocsStripped) == true
                ? Str.Get("Executable.Inspector.RelocationsWereStrippedTheImageMust")
                : Str.Get("Executable.Inspector.NoBaseRelocations");

        return Str.Format("Executable.Relocations.SummaryFormat", relocations.Blocks.Count, relocations.TotalFixups,
                          FormatSize(relocations.TotalBytes),
                          string.Join(", ", relocations.CountsByType.Select(k => $"{k.Key} × {k.Value:N0}")));
    }

    /// <summary>A row per page of fixups, the first five hundred of them, then how many more there are.</summary>
    public IReadOnlyList<InspectorRow> RelocationRows()
    {
        const int shown = 500;
        var relocations = image.Relocations;
        var rows = relocations.Blocks.Take(shown).Select(block => new InspectorRow(
            Str.Format("Executable.Relocations.PageFormat", block.PageRva),
            Str.Format("Executable.Relocations.FixupsFormat", block.FixupCount),
            FormatSize(block.BlockSize),
            image.RvaToFileOffset(block.PageRva) is { } offset
                ? Range(offset, Math.Min(4096, image.Length - offset), Str.Format("Executable.Relocations.RangeFormat", block.PageRva))
                : null)).ToList();

        if (relocations.Blocks.Count > shown)
            rows.Add(new InspectorRow("…", Str.Format("Executable.Relocations.FurtherFormat", relocations.Blocks.Count - shown)));
        return rows;
    }

    // ── Imports / exports ─────────────────────────────────────────────────────

    public string ImportSummary()
    {
        int functions = image.Imports.Sum(m => m.Functions.Count);
        return image.Imports.Count == 0
            ? Str.Get("Executable.Inspector.ThisImageImportsNothing")
            : image.ImpHash is { } h ? Str.Format("Executable.Imports.SummaryImpHashFormat", image.Imports.Count, functions, h)
                                      : Str.Format("Executable.Imports.SummaryFormat", image.Imports.Count, functions);
    }

    /// <summary>The ordinary, delay-loaded and bound imports, each a heading over its modules over their functions.</summary>
    public IReadOnlyList<InspectorNode> ImportNodes()
    {
        var nodes = new List<InspectorNode>();
        foreach (var (title, modules) in new[]
                 {
                     (Str.Get("Executable.Inspector.Imports"), image.Imports),
                     (Str.Get("Executable.Inspector.DelayLoaded"), image.DelayImports),
                     (Str.Get("Executable.Inspector.Bound"), image.BoundImports),
                 })
        {
            if (modules.Count == 0) continue;

            var header = new InspectorNode(title, Str.Format("Executable.Imports.ModulesFormat", modules.Count)) { IsExpanded = true };
            foreach (var module in modules)
            {
                var moduleNode = new InspectorNode(module.Name,
                    module.Functions.Count > 0
                        ? (module.IsApiSet ? Str.Format("Executable.Imports.FunctionsApiSetFormat", module.Functions.Count) : Str.Format("Executable.Imports.FunctionsFormat", module.Functions.Count))
                        : module.Kind == PeImportKind.Bound ? Str.Get("Executable.Imports.Bound") : Str.Get("Executable.Inspector.NoFunctionsListed"))
                { IsExpanded = false, Payload = module };

                foreach (var function in module.Functions)
                    moduleNode.Children.Add(new InspectorNode(
                        function.Display,
                        function.IsByOrdinal
                            ? Str.Format("Executable.Imports.OrdinalFormat", function.Ordinal)
                            : Str.Format("Executable.Imports.HintFormat", function.Hint, function.IatRva),
                        function.IatRva != 0 && image.RvaToFileOffset(function.IatRva) is { } iat
                            ? Range(iat, image.Is64Bit ? 8 : 4, $"{module.Name}!{function.Display}")
                            : null));

                header.Children.Add(moduleNode);
            }
            nodes.Add(header);
        }
        return nodes;
    }

    public string ExportSummary()
    {
        var exports = image.Exports;
        return exports.Entries.Count == 0
            ? Str.Get("Executable.Inspector.ThisImageExportsNothing")
            : Str.Format("Executable.Exports.SummaryFormat", exports.DllName ?? Str.Get("Executable.Unnamed"), exports.Entries.Count,
                         exports.Entries.Count(e => e.IsForwarder), exports.Entries.Count(e => e.IsByOrdinal));
    }

    /// <summary>A row per export — its name, where it is or what it forwards to, and its ordinal — the first five thousand of them.</summary>
    public IReadOnlyList<InspectorRow> ExportRows()
    {
        const int shown = 5000;
        var exports = image.Exports;
        var rows = exports.Entries.Take(shown).Select(entry => new InspectorRow(
            entry.Display,
            entry.IsForwarder ? $"→ {entry.ForwarderTo}" : $"0x{entry.Rva:X8}",
            Str.Format("Executable.Imports.OrdinalFormat", entry.Ordinal),
            !entry.IsForwarder && image.RvaToFileOffset(entry.Rva) is { } offset
                ? Range(offset, 64, entry.Display)
                : null)
        { Position = entry.Ordinal }).ToList();

        if (exports.Entries.Count > shown)
            rows.Add(new InspectorRow("…", Str.Format("Executable.Exports.FurtherFormat", exports.Entries.Count - shown)) { Position = long.MaxValue });
        return rows;
    }

    /// <summary>What says the image is a COM server — its self-registration entry points, a type library — or null where nothing does.</summary>
    public string? ComSummary()
    {
        var exports = image.Exports;
        if (!exports.IsComSelfRegistering && !image.Resources.HasTypeLib) return null;

        var parts = new List<string>();
        if (exports.IsComSelfRegistering)
            parts.Add(Str.Format("Executable.Exports.ComServerFormat", string.Join(", ", exports.ComEntryPoints)));
        if (image.Resources.HasTypeLib) parts.Add(Str.Get("Executable.Exports.TypeLibrary"));
        return Str.Format("Executable.Exports.ComFormat", string.Join("; ", parts));
    }

    // ── Resources ─────────────────────────────────────────────────────────────

    public string ResourceSummary()
    {
        if (image.Resources.IsEmpty) return Str.Get("Executable.Inspector.ThisImageHasNoResourceDirectory");

        int leaves = image.Resources.Types.SelectMany(t => t.Descend()).Count(n => n.IsLeaf);
        return Str.Format("Executable.Resources.SummaryFormat", image.Resources.Types.Count, leaves);
    }

    /// <summary>The resource directory as it is kept — type, then name, then language — the types open and every leaf extractable.</summary>
    public IReadOnlyList<InspectorNode> ResourceNodes() =>
        image.Resources.IsEmpty ? [] : image.Resources.Types.Select(ResourceNode).ToList();

    private InspectorNode ResourceNode(PeResourceNode source)
    {
        var node = new InspectorNode(
            source.Display,
            source.IsLeaf
                ? $"{FormatSize(source.DataSize)}  RVA 0x{source.DataRva:X8}" +
                  (source.CodePage != 0 ? $"  cp{source.CodePage}" : "")
                : null,
            source is { IsLeaf: true, DataOffset: { } offset }
                ? Range(offset, source.DataSize, source.Display)
                : null)
        {
            Payload    = source,
            CanExtract = source.IsLeaf,
            IsExpanded = source.Level == PeResourceLevel.Type,
        };

        foreach (var child in source.Children) node.Children.Add(ResourceNode(child));
        return node;
    }

    // ── Manifest ──────────────────────────────────────────────────────────────

    public bool HasManifest => !image.Manifest.IsEmpty;

    /// <summary>The manifest as it is written, for the raw view.</summary>
    public string ManifestXml => image.Manifest.RawXml ?? string.Empty;

    /// <summary>Whether the manifest could not be decoded, so only its raw XML has anything to say.</summary>
    public bool ManifestIsUnreadable => image.Manifest.ParseError is not null;

    /// <summary>The manifest decoded: identity, elevation, OS support, settings, dependencies, registration-free COM, and what else it holds.</summary>
    public IReadOnlyList<InspectorCard> ManifestCards()
    {
        var manifest = image.Manifest;
        if (manifest.IsEmpty) return [];

        if (manifest.ParseError is { } error)
            return
            [
                new InspectorCard(Str.Get("Executable.Inspector.Manifest"),
                    [new InspectorRow(Str.Get("Executable.Inspector.CouldNotBeParsed"), error) { Tone = InspectorTone.Danger }])
                { Note = Str.Get("Executable.Inspector.TheRawXMLIsShownBelow") },
            ];

        var cards = new List<InspectorCard>();

        var identity = new List<InspectorRow>();
        if (manifest.IsExternal)
            identity.Add(new InspectorRow(Str.Get("Executable.Inspector.Source"), Str.Get("Executable.Inspector.ExternalManifestFileBesideTheBinary")));
        foreach (var (label, value) in new[]
                 {
                     (Str.Get("Executable.Inspector.Name"),         manifest.AssemblyName),
                     (Str.Get("Executable.Inspector.Version"),      manifest.AssemblyVersion),
                     (Str.Get("Executable.Inspector.Architecture"), manifest.ProcessorArchitecture),
                     (Str.Get("Executable.Inspector.Type"),         manifest.AssemblyType),
                     (Str.Get("Executable.Inspector.PublicKeyToken"), manifest.PublicKeyToken),
                     (Str.Get("Executable.Inspector.Description"),  manifest.Description),
                 })
            if (value is { Length: > 0 }) identity.Add(new InspectorRow(label, value));
        if (identity.Count > 0) cards.Add(new InspectorCard(Str.Get("Executable.Inspector.Identity"), identity));

        cards.Add(new InspectorCard(Str.Get("Executable.Inspector.ElevationUAC"),
        [
            new InspectorRow(Str.Get("Executable.Inspector.RequestedLevel"), manifest.ExecutionLevel switch
            {
                PeExecutionLevel.AsInvoker            => Str.Get("Executable.Inspector.AsInvokerRunsAsTheInvokingUser"),
                PeExecutionLevel.HighestAvailable     => Str.Get("Executable.Inspector.HighestAvailableElevatesIfTheUserCan"),
                PeExecutionLevel.RequireAdministrator => Str.Get("Executable.Inspector.RequireAdministratorAlwaysElevates"),
                _ => Str.Get("Executable.Inspector.NotDeclaredSubjectToInstallerDetection"),
            })
            {
                Tone = manifest.ExecutionLevel switch
                {
                    PeExecutionLevel.RequireAdministrator => InspectorTone.Danger,
                    PeExecutionLevel.HighestAvailable     => InspectorTone.Warning,
                    PeExecutionLevel.Unspecified          => InspectorTone.Warning,
                    _ => InspectorTone.None,
                },
            },
            new InspectorRow("uiAccess", manifest.UiAccess
                ? Str.Get("Executable.Inspector.TrueMayDriveTheUIOf")
                : "false"),
        ]));

        cards.Add(new InspectorCard(Str.Get("Executable.Inspector.OSCompatibility"),
            manifest.SupportedOs.Count == 0
                ? [new InspectorRow(Str.Get("Executable.Inspector.DeclaredSupport"), Str.Get("Executable.Inspector.NoneTheBinaryIsShimmedAs"))
                    { Tone = InspectorTone.Warning }]
                : manifest.SupportedOs
                    .Select(os => new InspectorRow(os.Name ?? Str.Get("Executable.Inspector.Unrecognised"), os.Id))
                    .Append(new InspectorRow(Str.Get("Executable.Inspector.Shims"),
                        manifest.RunsUnderCompatibilityShims
                            ? Str.Get("Executable.Inspector.NoWindows1011EntryCompatibility")
                            : Str.Get("Executable.Inspector.Windows1011DeclaredNoVersion"))
                    { Tone = manifest.RunsUnderCompatibilityShims ? InspectorTone.Warning : InspectorTone.None })
                    .ToList()));

        var settings = new List<InspectorRow>
        {
            new(Str.Get("Executable.Inspector.DPIAwareness"), manifest.DpiAwareness switch
            {
                PeDpiAwareness.PerMonitorV2 => Str.Get("Executable.Inspector.PerMonitorV2TheModernFully"),
                PeDpiAwareness.PerMonitor   => Str.Get("Executable.Inspector.PerMonitorV1"),
                PeDpiAwareness.System       => Str.Get("Executable.Inspector.SystemBitmapScaledOnSecondaryDisplays"),
                PeDpiAwareness.Unaware      => Str.Get("Executable.Inspector.UnawareAlwaysBitmapScaled"),
                _                           => Str.Get("Executable.Inspector.NotDeclared2"),
            }),
            new(Str.Get("Executable.Inspector.LongPaths"), manifest.LongPathAware ? Str.Get("Executable.Inspector.Enabled") : Str.Get("Executable.Inspector.NotEnabled")),
        };
        if (manifest.ActiveCodePage is { Length: > 0 } codePage)
            settings.Add(new InspectorRow(Str.Get("Executable.Inspector.ActiveCodePage"), codePage));

        // Anything the decoder does not model is still listed, so a newer setting is never lost.
        foreach (var (key, value) in manifest.WindowsSettings)
            if (key is not ("dpiAware" or "dpiAwareness" or "longPathAware" or "activeCodePage"))
                settings.Add(new InspectorRow(key, value));
        cards.Add(new InspectorCard(Str.Get("Executable.Inspector.WindowsSettings"), settings));

        if (manifest.Dependencies.Count > 0)
            cards.Add(new InspectorCard(Str.Get("Executable.Inspector.DependentAssemblies"),
                manifest.Dependencies.Select(d => new InspectorRow(
                    d.Name,
                    d.Version is { Length: > 0 } ? Str.Format("Executable.Manifest.VersionFormat", d.Version) : "",
                    string.Join("  ", new[] { d.ProcessorArchitecture, d.PublicKeyToken, d.Type }
                        .Where(s => s is { Length: > 0 }))))));

        if (manifest.HasRegistrationFreeCom)
            cards.Add(new InspectorCard(Str.Get("Executable.Inspector.RegistrationFreeCOM"),
            [
                new(Str.Get("Executable.Inspector.COMClasses"),   manifest.ComClassCount.ToString()),
                new(Str.Get("Executable.Inspector.TypeLibraries"), manifest.TypeLibCount.ToString()),
                new(Str.Get("Executable.Inspector.WindowClasses"), manifest.WindowClassCount.ToString()),
                new(Str.Get("Executable.Inspector.ProxyStubs"),    manifest.ProxyStubCount.ToString()),
            ]));

        if (manifest.Other.Count > 0)
            cards.Add(new InspectorCard(Str.Get("Executable.Inspector.OtherElements"),
                manifest.Other.Select(name => new InspectorRow(name, Str.Get("Executable.Inspector.NotDecodedSeeTheRawXML"))))
            { Note = Str.Get("Executable.Inspector.PresentInTheManifestButNot") });

        return cards;
    }

    // ── .NET ──────────────────────────────────────────────────────────────────

    public bool IsManaged => image.Clr.IsManaged;

    /// <summary>The CLR header, the assembly's identity and what it references — nothing for a native image.</summary>
    public IReadOnlyList<InspectorCard> DotnetCards()
    {
        var clr = image.Clr;
        if (!clr.IsManaged) return [];

        var cards = new List<InspectorCard>
        {
            new(Str.Get("Executable.Inspector.CLRHeader"),
            [
                new(Str.Get("Executable.Inspector.RuntimeVersion"), clr.RuntimeVersion ?? "—"),
                new(Str.Get("Executable.Inspector.MetadataVersion"), clr.MetadataVersion ?? "—"),
                new(Str.Get("Executable.Inspector.Flags"), clr.Flags == PeClrFlags.None ? Str.Get("Executable.Inspector.None") : clr.Flags.ToString()),
                new(Str.Get("Executable.Inspector.Bitness"), clr.Bitness),
                new(Str.Get("Executable.Inspector.ILOnly"), clr.IsIlOnly ? Str.Get("Executable.Inspector.Yes") : Str.Get("Executable.Inspector.NoContainsNativeCode")),
                new(Str.Get("Executable.Inspector.StrongNameSigned"), clr.IsStrongNameSigned ? Str.Get("Executable.Inspector.Yes") : Str.Get("Executable.Inspector.No")),
                new(Str.Get("Executable.Inspector.EntryPointToken"), $"0x{clr.EntryPointToken:X8}"),
                new(Str.Get("Executable.Inspector.Metadata"), $"RVA 0x{clr.MetadataRva:X8}", FormatSize(clr.MetadataSize),
                    image.RvaToFileOffset(clr.MetadataRva) is { } offset
                        ? Range(offset, clr.MetadataSize, Str.Get("Executable.Inspector.CLRMetadata")) : null),
            ]),
        };

        var identity = new List<InspectorRow>
        {
            new(Str.Get("Executable.Inspector.Assembly"), clr.AssemblyName ?? Str.Get("Executable.Inspector.NotAnAssembly")),
            new(Str.Get("Executable.Inspector.Version"),  clr.AssemblyVersion ?? "—"),
            new(Str.Get("Executable.Inspector.Culture"),  clr.AssemblyCulture ?? Str.Get("Executable.Dotnet.Neutral")),
            new(Str.Get("Executable.Inspector.PublicKeyToken"), clr.PublicKeyToken ?? Str.Get("Executable.Inspector.Unsigned")),
            new(Str.Get("Executable.Inspector.TargetFramework"), clr.TargetFramework ?? Str.Get("Executable.Inspector.NotDeclared")),
        };
        if (clr.IsWindowsRuntime)
            identity.Add(new InspectorRow(Str.Get("Executable.Inspector.WindowsRuntime"),
                Str.Get("Executable.Inspector.ThisIsWinRTMetadataWinmdNot")));
        cards.Add(new InspectorCard(Str.Get("Executable.Inspector.Assembly"), identity));

        cards.Add(new InspectorCard(Str.Get("Executable.Inspector.AssemblyReferences"),
            clr.AssemblyReferences.Select(r => new InspectorRow(
                r.Name, r.Version,
                string.Join("  ", new[] { r.Culture, r.PublicKeyToken }.Where(s => s is { Length: > 0 })))))
        { Note = clr.AssemblyReferences.Count == 0 ? Str.Get("Executable.Inspector.NoReferencedAssemblies") : null });

        return cards;
    }

    // ── Analysis ──────────────────────────────────────────────────────────────

    public IReadOnlyList<double> EntropyBuckets => image.Entropy.Buckets;

    public string EntropySummary() =>
        Str.Format("Executable.Analysis.EntropySummaryFormat", image.Entropy.Overall, image.Entropy.Buckets.Count, FormatSize(image.Entropy.BucketBytes));

    /// <summary>
    /// The bytes one sample of the entropy strip covers. Each covers a fixed slice of the file, so the offset follows directly from
    /// which was picked — which is the point of the strip being a map of the file rather than a chart. Null where there is no strip.
    /// </summary>
    public FileByteRange? EntropySample(int index)
    {
        long bucketBytes = image.Entropy.BucketBytes;
        if (image.Entropy.Buckets.Count == 0 || bucketBytes <= 0 || index < 0) return null;

        long offset = Math.Min(index * bucketBytes, Math.Max(0, image.Length - 1));
        long length = Math.Min(bucketBytes, image.Length - offset);
        return Range(offset, length, Str.Format("Executable.Analysis.EntropySampleFormat", index + 1));
    }

    /// <summary>What the parse alone can say: entropy by section, the hardening the image opted into, and its debug and TLS data.</summary>
    public IReadOnlyList<InspectorCard> AnalysisCards() => [EntropyCard(), IntegrityCard(), DebugAndTlsCard()];

    private InspectorCard EntropyCard()
    {
        var rows = image.Sections.Select(s => new InspectorRow(
            s.Name.Length > 0 ? s.Name : Str.Get("Executable.Unnamed"),
            s.Entropy is { } h ? $"{h:F3}" : "—",
            $"{s.Permissions}  {FormatSize(s.RawSize)}",
            s.RawSize > 0 ? Range(s.RawPointer, s.RawSize, s.Name) : null)
        {
            // High entropy alone is unremarkable — .rsrc is full of PNGs. High entropy in a section
            // the CPU will execute is the packing signal worth colouring.
            Tone = s.IsExecutable && s.Entropy >= PeEntropy.PackedThreshold ? InspectorTone.Danger
                 : s.Entropy >= PeEntropy.PackedThreshold                   ? InspectorTone.Warning
                 : InspectorTone.None,
        }).ToList();

        var packed = PackedSections().ToList();
        return new InspectorCard(Str.Get("Executable.Inspector.EntropyBySection"), rows)
        {
            Note = packed.Count > 0
                ? Str.Format("Executable.Analysis.PackedFormat", string.Join(", ", packed))
                : Str.Get("Executable.Inspector.NoExecutableSectionIsAboveThe"),
        };
    }

    private InspectorCard IntegrityCard()
    {
        var rows = new List<InspectorRow>();

        foreach (var section in image.Sections.Where(s => s.IsWritableExecutable))
            rows.Add(new InspectorRow(section.Name, Str.Get("Executable.Inspector.WritableAndExecutable"),
                Str.Get("Executable.Inspector.LegitimateCodeRarelyNeedsBoth")) { Tone = InspectorTone.Danger });

        if (image.OptionalHeader is { } oh)
        {
            void Flag(string name, bool present, string good, string bad)
                => rows.Add(new InspectorRow(name, present ? good : bad)
                { Tone = present ? InspectorTone.None : InspectorTone.Warning });

            Flag("ASLR",  oh.DllCharacteristics.HasFlag(PeDllCharacteristics.DynamicBase),
                 Str.Get("Executable.Inspector.EnabledDYNAMICBASE"), Str.Get("Executable.Inspector.NotEnabledTheImageLoadsAt"));
            Flag("DEP",   oh.DllCharacteristics.HasFlag(PeDllCharacteristics.NxCompat),
                 Str.Get("Executable.Inspector.EnabledNXCOMPAT"), Str.Get("Executable.Inspector.NotEnabled"));
            Flag("CFG",   oh.DllCharacteristics.HasFlag(PeDllCharacteristics.GuardCf),
                 Str.Get("Executable.Inspector.EnabledGUARDCF"), Str.Get("Executable.Inspector.NotEnabled"));
            Flag("SEH",   !oh.DllCharacteristics.HasFlag(PeDllCharacteristics.NoSeh),
                 Str.Get("Executable.Inspector.StructuredExceptionHandlingPresent"), "NO_SEH");
            Flag(Str.Get("Executable.Inspector.HighEntropyASLR"), oh.DllCharacteristics.HasFlag(PeDllCharacteristics.HighEntropyVa),
                 Str.Get("Executable.Inspector.Enabled"), Str.Get("Executable.Inspector.NotEnabled"));
        }

        return new InspectorCard(Str.Get("Executable.Inspector.Hardening"), rows);
    }

    private InspectorCard DebugAndTlsCard()
    {
        var rows = new List<InspectorRow>();
        var debug = image.Debug;

        if (debug.Entries.Count > 0)
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.DebugDirectory"),
                string.Join(" · ", debug.Entries.Select(e => e.Type.ToString()))));

        if (debug.PdbPath is { Length: > 0 } pdb)
        {
            rows.Add(new InspectorRow("PDB", pdb,
                debug.PdbGuid is { } guid ? Str.Format("Executable.Analysis.PdbAgeFormat", guid, debug.PdbAge) : null)
            {
                // An absolute build-machine path is a genuine information leak, not a curiosity.
                Tone = debug.LeaksBuildPath ? InspectorTone.Warning : InspectorTone.None,
            });
            if (debug.LeaksBuildPath)
                rows.Add(new InspectorRow(Str.Get("Executable.Inspector.BuildPath"), Str.Get("Executable.Inspector.ThePDBPathIsAbsoluteIt"))
                { Tone = InspectorTone.Warning });
        }

        if (debug.IsDeterministic)
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.ReproducibleBuild"),
                Str.Get("Executable.Inspector.YesTheCOFFTimestampIsA")));
        if (debug.HasEmbeddedPdb)
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.EmbeddedPDB"), Str.Get("Executable.Inspector.SymbolsAreCarriedInsideTheImage")));

        var tls = image.Tls;
        if (!tls.IsPresent)
        {
            rows.Add(new InspectorRow("TLS", Str.Get("Executable.Inspector.NoThreadLocalStorageDirectory")));
        }
        else
        {
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.TLSDirectory"), $"0x{tls.AddressOfCallBacks:X}",
                Str.Format("Executable.Analysis.TlsCallbacksFormat", tls.Callbacks.Count)));

            foreach (var callback in tls.Callbacks)
                rows.Add(new InspectorRow(Str.Get("Executable.Inspector.TLSCallback"),
                    $"0x{callback.VirtualAddress:X}",
                    callback.FileOffset is { } offset ? Str.Format("Executable.Analysis.FileOffsetFormat", offset) : Str.Get("Executable.Analysis.Unmapped"),
                    callback.FileOffset is { } o ? Range(o, 64, Str.Get("Executable.Inspector.TLSCallback")) : null)
                {
                    // A TLS callback runs before the entry point on every thread attach — the classic
                    // anti-debugging and unpacking hook.
                    Tone = InspectorTone.Warning,
                });

            if (tls.HasCallbacks)
                rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Note"),
                    Str.Get("Executable.Analysis.TlsNote")));
        }

        return new InspectorCard(Str.Get("Executable.Inspector.DebugTLS"), rows);
    }

    /// <summary>What the parse itself ran into, errors and warnings coloured as such.</summary>
    public IReadOnlyList<InspectorRow> Diagnostics() =>
        image.Diagnostics.Select(diagnostic => new InspectorRow(diagnostic.Area, diagnostic.Message,
            diagnostic.Offset is { } o ? $"0x{o:X}" : null)
        {
            Tone = diagnostic.Severity switch
            {
                PeSeverity.Error   => InspectorTone.Danger,
                PeSeverity.Warning => InspectorTone.Warning,
                _                  => InspectorTone.None,
            },
        }).ToList();

    /// <summary>Why there is nothing to inspect, for an image that is not a PE at all.</summary>
    public string NotAPeReason() =>
        image.Diagnostics.FirstOrDefault(d => d.Severity == PeSeverity.Error)?.Message
        ?? Str.Get("Executable.Inspector.ThisFileIsNotAPortable");

    /// <summary>Executable sections whose entropy says the bytes are compressed or encrypted.</summary>
    public IEnumerable<string> PackedSections()
        => image.Sections.Where(s => s.IsExecutable && s.Entropy >= PeEntropy.PackedThreshold)
                         .Select(s => $"{s.Name} ({s.Entropy:F2})");

    // ── The signature and the antivirus, worked out after the parse ──────────

    /// <summary>The signature's verdict, signer, chain and timestamp, as Windows' own check found them.</summary>
    public static InspectorCard SignatureCard(PeSecurity security)
    {
        var rows = new List<InspectorRow>
        {
            new(Str.Get("Executable.Inspector.Verdict"), security.Verdict switch
            {
                PeTrustVerdict.Valid     => Str.Get("Executable.Inspector.ValidAndTrusted"),
                PeTrustVerdict.Unsigned  => Str.Get("Executable.Inspector.NotSigned"),
                PeTrustVerdict.Untrusted => Str.Get("Executable.Inspector.SignedButNotTrusted"),
                PeTrustVerdict.Expired   => Str.Get("Executable.Inspector.SignedWithAnExpiredCertificate"),
                PeTrustVerdict.Revoked   => Str.Get("Executable.Inspector.SignedWithARevokedCertificate"),
                PeTrustVerdict.Malformed => Str.Get("Executable.Inspector.TheSignatureIsPresentButInvalid"),
                _                        => Str.Get("Executable.Inspector.NotChecked"),
            })
            {
                Tone = security.Verdict switch
                {
                    PeTrustVerdict.Valid      => InspectorTone.Success,
                    PeTrustVerdict.Unsigned   => InspectorTone.Warning,
                    PeTrustVerdict.NotChecked => InspectorTone.None,
                    _                         => InspectorTone.Danger,
                },
            },
        };

        if (security.VerdictDetail is { Length: > 0 } detail)
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Detail"), detail));

        if (security.IsCatalogSigned && security.CatalogPath is { } catalog)
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Catalog"), Path.GetFileName(catalog), catalog));

        if (security.Signer is { } signer)
        {
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Signer"), signer.CommonName, signer.Subject));
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Issuer"), signer.Issuer));
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Thumbprint"), signer.Thumbprint));
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Valid"), $"{signer.NotBefore:u} → {signer.NotAfter:u}")
            { Tone = signer.IsExpired ? InspectorTone.Warning : InspectorTone.None });
        }
        if (security.DigestAlgorithm is { } digest) rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Digest"), digest));
        if (security.SigningTime is { } signed)
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Timestamped"), signed.ToString("u"),
                Str.Get("Executable.Inspector.TheChainIsValidatedAsAt")));

        foreach (var element in security.Chain)
            rows.Add(new InspectorRow(Str.Get("Executable.Inspector.Chain"), element.Certificate.CommonName,
                element.IsOk ? "OK" : string.Join("; ", element.StatusMessages))
            { Tone = element.IsOk ? InspectorTone.None : InspectorTone.Danger });

        return new InspectorCard(Str.Get("Executable.Inspector.Signature"), rows);
    }

    /// <summary>The antivirus products Windows has registered, and whether each is on and current.</summary>
    public static string AntivirusLine(IReadOnlyList<AntivirusProduct> products) =>
        products.Count > 0
            ? string.Join(", ", products.Select(p => $"{p.Name} ({p.Status})"))
            : Str.Get("Executable.Inspector.NoAntivirusProductIsRegisteredWith");

    /// <summary>What a scan of the file found, said in full — including when only part of a very large file could be handed over.</summary>
    public static string ScanMessage(AmsiResult result) =>
        result.Truncated
            ? Str.Format("Executable.Analysis.TruncatedFormat", result.Message, FormatSize(AmsiScanner.MaxScanBytes))
            : result.Message;

    public static InspectorTone ScanTone(AmsiResult result) => result.Verdict switch
    {
        AmsiVerdict.Clean or AmsiVerdict.NotDetected => InspectorTone.Success,
        AmsiVerdict.Unavailable                      => InspectorTone.Warning,
        _                                            => InspectorTone.Danger,
    };

    // ── What the assistant reads ──────────────────────────────────────────────

    /// <summary>The binary in a page of text — format, version, hashes, sections, imports, exports, manifest, runtime, entropy, signature.</summary>
    public string Context(string fileName)
    {
        var lines = new List<string>
        {
            $"# {fileName}",
            $"Path: {filePath}",
            $"Format: {Summary()}",
        };

        if (image.Version is { IsEmpty: false } version)
            lines.Add($"Version: {version.FileVersion} ({version.CompanyName}, {version.FileDescription})");
        if (image.BuildTimestamp is { } built) lines.Add($"Built: {built:u}");
        else if (image.Debug.IsDeterministic)  lines.Add("Built: reproducible build (no timestamp)");

        lines.Add($"SHA-256: {image.Sha256}");
        if (image.ImpHash is { } imphash) lines.Add($"ImpHash: {imphash}");

        lines.Add("");
        lines.Add($"Sections ({image.Sections.Count}): " + string.Join(", ",
            image.Sections.Select(s => $"{s.Name} {s.Permissions} H={s.Entropy:F2}")));

        lines.Add($"Imports: {image.Imports.Count} modules, " +
                  $"{image.Imports.Sum(m => m.Functions.Count)} functions" +
                  (image.DelayImports.Count > 0 ? $"; {image.DelayImports.Count} delay-loaded" : ""));
        if (image.Exports.Entries.Count > 0)
            lines.Add($"Exports: {image.Exports.Entries.Count} " +
                      $"({image.Exports.Entries.Count(e => e.IsForwarder)} forwarders)");

        if (image.Manifest is { IsEmpty: false } manifest)
            lines.Add($"Manifest: UAC {manifest.ExecutionLevel}, DPI {manifest.DpiAwareness}" +
                      (manifest.SupportedOs.Count > 0
                          ? $", supports {string.Join("/", manifest.SupportedOs.Select(o => o.Name ?? o.Id))}"
                          : ""));

        if (image.Clr.IsManaged)
            lines.Add($".NET: {image.Clr.AssemblyName} {image.Clr.AssemblyVersion}, " +
                      $"{image.Clr.TargetFramework}, {image.Clr.AssemblyReferences.Count} references");

        lines.Add($"Entropy: {image.Entropy.Overall:F2} bits/byte overall");
        if (PackedSections().ToList() is { Count: > 0 } packed)
            lines.Add($"High-entropy executable sections (possible packing): {string.Join(", ", packed)}");

        lines.Add($"Signature: {image.Security.Verdict}" +
                  (image.Security.Signer is { } signer ? $" — {signer.CommonName}" : "") +
                  (image.Security.IsCatalogSigned ? " (catalog)" : ""));

        if (image.Debug.PdbPath is { } pdb) lines.Add($"PDB: {pdb}");
        if (image.Tls.HasCallbacks) lines.Add($"TLS callbacks: {image.Tls.Callbacks.Count}");

        if (image.Diagnostics.Count > 0)
            lines.Add($"Parse diagnostics: {image.Diagnostics.Count} " +
                      $"({image.Diagnostics.Count(d => d.Severity == PeSeverity.Error)} errors)");

        return string.Join(Environment.NewLine, lines);
    }

    // ── Words ─────────────────────────────────────────────────────────────────

    internal static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.##} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.##} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0.##} KB",
        _           => $"{bytes} bytes",
    };

    private static string Flags<T>(T value) where T : struct, Enum
    {
        string text = value.ToString() ?? "";
        return text is "0" or "None" ? Str.Get("Executable.Inspector.None") : text.Replace(", ", " · ");
    }
}
