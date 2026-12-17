using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// Calls into the operating system sit where a new OS knows to look. <c>Nexaflow.IO.Native</c> answers what .NET does not, a folder
/// per OS; the app's <c>Shell/Platform/</c> answers what Avalonia does not; and a project that exists for one OS alone — the
/// Windows file system, WSL, a portable device — calls that OS where it likes. A P/Invoke anywhere else is a ratchet, like
/// <see cref="CoreSingletonRatchetTests"/>: today's are listed in <c>native-calls-elsewhere.txt</c>, a new one fails, and a listed one
/// that is gone fails until its line is deleted.
/// </summary>
[TestClass]
[NoCoverage("whole-repo architecture guard; maps to no single product node")]
public class NativeCallsRatchetTests
{
    /// <summary>
    /// The projects that exist for one OS, by their project name: each may call its OS directly, and reference
    /// <c>Nexaflow.IO.Native</c> to use its OS's folder there.
    /// </summary>
    internal static readonly string[] OneOsProjects =
    [
        "Nexaflow.AiHost.Windows",
        "Nexaflow.Features.PortableDevices",
        "Nexaflow.Features.SystemInfo",
        "Nexaflow.Features.UsbProbe.AudioTools",
        "Nexaflow.Features.UsbProbe.PortableTools",
        "Nexaflow.Features.VirtualDisk",
        "Nexaflow.Features.WindowsFileSystem",
        "Nexaflow.Features.WindowsRegistry",
        "Nexaflow.Features.WindowsSearch",
        "Nexaflow.IO.Location.Wpd",
        "Nexaflow.IO.Location.Wsl",
        "Nexaflow.IO.Terminal",
        "Nexaflow.IO.Usb",
        "Nexaflow.Providers.AiHost",
        "Nexaflow.Visuals.Avalonia.Automation.Windows",
        "Nexaflow.WslHelper",
    ];

    /// <summary>Where calling the OS is the point, repo-relative.</summary>
    private static readonly string[] OsFolders = ["src/Nexaflow.IO.Native/", "src/Nexaflow.Shell/Platform/"];

    /// <summary>The native libraries Nexaflow ships itself: calling one is calling our own code, not the OS.</summary>
    private static readonly Regex Shipped = new(@"^(tree-sitter|llama|mtmd|ggml)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary><c>[DllImport(…)]</c> or <c>[LibraryImport(…)]</c>, and the library it names — a literal or a constant.</summary>
    private static readonly Regex Import = new(@"\[\s*(?:DllImport|LibraryImport)\s*\(\s*(?:""(?<literal>[^""]+)""|(?<constant>[\w.]+))",
                                               RegexOptions.Compiled);

    /// <summary>A string constant in the same file, which an import may name its library by.</summary>
    private static readonly Regex Constant = new(@"\bconst\s+string\s+(?<name>\w+)\s*=\s*""(?<value>[^""]+)""", RegexOptions.Compiled);

    private static readonly string Root = RepoRoot.Locate();

    [TestMethod]
    [TestCategory("Unit")]
    public void No_new_code_calls_the_OS_outside_its_places()
    {
        var fresh = FilesCallingTheOs().Except(Baseline()).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, fresh.Count,
            $"{fresh.Count} file(s) call the OS outside Nexaflow.IO.Native, Shell/Platform/ and the one-OS projects:\n  "
          + string.Join("\n  ", fresh)
          + "\nWhat .NET does not answer is an interface in Nexaflow.IO.Common, implemented in Nexaflow.IO.Native's folder for each OS "
          + "and handed to what needs it; what Avalonia does not answer is the app's Shell/Platform/.");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void The_native_calls_baseline_has_no_stale_entries()
    {
        var found = FilesCallingTheOs().ToHashSet(StringComparer.Ordinal);
        var gone = Baseline().Where(entry => !found.Contains(entry)).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, gone.Count,
            "native-calls-elsewhere.txt is out of date — these no longer call the OS; delete the lines:\n  " + string.Join("\n  ", gone));
    }

    /// <summary>Every production file under <c>src/</c> outside the OS's places that calls an OS library, repo-relative.</summary>
    private static IEnumerable<string> FilesCallingTheOs()
    {
        var oneOsFolders = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(project => OneOsProjects.Contains(Path.GetFileNameWithoutExtension(project), StringComparer.Ordinal))
            .Select(project => Relative(Path.GetDirectoryName(project)!) + "/")
            .ToList();

        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (CodeWithoutComments.IsBuildOutput(file)) continue;
            var relative = Relative(file);
            if (relative.StartsWith("src/Nexaflow.Tests/", StringComparison.Ordinal)) continue;
            if (OsFolders.Concat(oneOsFolders).Any(folder => relative.StartsWith(folder, StringComparison.Ordinal))) continue;

            var code = CodeWithoutComments.Read(file);
            var constants = Constant.Matches(code).GroupBy(m => m.Groups["name"].Value)
                                    .ToDictionary(g => g.Key, g => g.First().Groups["value"].Value, StringComparer.Ordinal);
            if (Import.Matches(code).Select(m => LibraryOf(m, constants)).Any(library => library is null || !Shipped.IsMatch(library)))
                yield return relative;
        }
    }

    /// <summary>The library an import names; null when it names a constant this file does not hold, which counts as the OS's.</summary>
    private static string? LibraryOf(Match import, IReadOnlyDictionary<string, string> constants)
    {
        if (import.Groups["literal"].Success) return import.Groups["literal"].Value;
        var name = import.Groups["constant"].Value;
        return constants.TryGetValue(name[(name.LastIndexOf('.') + 1)..], out var value) ? value : null;
    }

    private static string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static HashSet<string> Baseline()
    {
        var file = Path.Combine(Root, "src", "Nexaflow.Tests", "Nexaflow.Tests.Features.Architecture", "Architecture", "native-calls-elsewhere.txt");
        if (!File.Exists(file)) return new HashSet<string>(StringComparer.Ordinal);
        return File.ReadAllLines(file)
                   .Select(line => line.Trim())
                   .Where(line => line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
                   .ToHashSet(StringComparer.Ordinal);
    }
}
