using System.IO.Compression;

using Nexaflow.Features.Dotnet.Services;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A .NET library of the test's own for the dotnet viewlet, worked on by this machine's SDK with nothing fetched: its only package
/// source is a folder of the test's own, its restored packages are kept beside it, and no build server outlives a command. While it
/// is held, the SDK's commands run so, and what a package check finds is kept in the test's folder, not the user's cache.
/// </summary>
internal sealed class DotnetFixture : IDisposable
{
    /// <summary>The package the project names when it names one: 1.0.0 restored, 2.0.0 also in its source.</summary>
    public const string Package = "Contoso.Widgets";

    private readonly Dictionary<string, string?> _environment = [];
    private readonly string _keptBefore;

    /// <param name="withAPackage">Whether the project names <see cref="Package"/>.</param>
    public DotnetFixture(bool withAPackage = false)
    {
        var root = TestTemp.CreateSubdirectory("agent-dotnet-").FullName;
        Folder = Path.Combine(root, "widgets");
        var source = Path.Combine(root, "source");
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory(source);
        Pack(source, "1.0.0");
        Pack(source, "2.0.0");

        var reference = withAPackage ? $"<ItemGroup><PackageReference Include=\"{Package}\" Version=\"1.0.0\" /></ItemGroup>" : "";
        // It has no test framework, which would be a package to fetch: what testing it leaves is a file a target of its own writes.
        const string says = "<Target Name=\"SaysItWasTested\" AfterTargets=\"VSTest\"><WriteLinesToFile File=\"$(MSBuildProjectDirectory)/tested.txt\" Lines=\"tested\" /></Target>";
        Write("Widgets.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>{reference}{says}</Project>");
        Write("Widget.cs", "namespace Contoso;\n\npublic sealed class Widget;\n");
        Write("NuGet.config", $"<configuration><packageSources><clear /><add key=\"test\" value=\"{source}\" /></packageSources></configuration>");
        // Nothing above the temp folder has a say in how it is built.
        Write("Directory.Build.props", "<Project><PropertyGroup><UseSharedCompilation>false</UseSharedCompilation></PropertyGroup></Project>");
        Write("Directory.Build.targets", "<Project />");
        Write("Directory.Packages.props", "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>");

        Set("NUGET_PACKAGES", Path.Combine(root, "packages"));
        Set("DOTNET_CLI_USE_MSBUILD_SERVER", "0");
        Set("MSBUILDDISABLENODEREUSE", "1");
        Set("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Set("DOTNET_NOLOGO", "1");
        Set("DOTNET_CLI_UI_LANGUAGE", "en");   // what a test reads of the output
        Set("DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE", "1");
        Set("DOTNET_GENERATE_ASPNET_CERTIFICATE", "false");
        Set("DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "false");

        _keptBefore = NugetCheckCache.CacheFile;
        NugetCheckCache.CacheFile = Path.Combine(root, "nuget-outdated.json");
    }

    /// <summary>The project's folder.</summary>
    public string Folder { get; }

    /// <summary>What a build makes.</summary>
    public string Assembly => Path.Combine(Folder, "bin", "Debug", "net10.0", "Widgets.dll");

    /// <summary>What a restore makes.</summary>
    public string Assets => Path.Combine(Folder, "obj", "project.assets.json");

    /// <summary>What testing it makes.</summary>
    public string Tested => Path.Combine(Folder, "tested.txt");

    public void Write(string file, string text) => File.WriteAllText(Path.Combine(Folder, file), text);

    public void Dispose()
    {
        NugetCheckCache.CacheFile = _keptBefore;
        foreach (var (name, value) in _environment) Environment.SetEnvironmentVariable(name, value);
    }

    private void Set(string name, string value)
    {
        _environment[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    /// <summary>A package holding nothing but its name and version, in <paramref name="source"/>.</summary>
    private static void Pack(string source, string version)
    {
        using var package = ZipFile.Open(Path.Combine(source, $"{Package}.{version}.nupkg"), ZipArchiveMode.Create);
        using (var nuspec = new StreamWriter(package.CreateEntry($"{Package}.nuspec").Open()))
            nuspec.Write($"<?xml version=\"1.0\"?><package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata>"
                       + $"<id>{Package}</id><version>{version}</version><authors>Contoso</authors><description>Made for a test.</description></metadata></package>");
        package.CreateEntry("lib/net10.0/_._");
    }
}
