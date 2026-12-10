using System.IO;
using System.Reflection;

using Nexaflow.Plugins;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// Rules for the Writing page's formats (<c>Nexaflow.Features.Writing.*</c>), each a sub-feature of Writing.
///
/// <para>
/// A format is found only by its <c>[Subfeature("writing", …)]</c>: without one its assembly ships, loads and opens nothing. Its id is
/// the <c>format</c> a Writing tab names and keeps, so two alike would open each other's documents. And a format says what a document is;
/// the page draws it — so a format reaches no UI toolkit, and never the page, which it would need only to draw something itself.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("architecture guard")]
public class WritingPluginRulesTests
{
    private const string Owner = "writing";

    /// <summary>What a format may never reference: any UI toolkit, and the page it is a format of.</summary>
    private static readonly string[] Forbidden =
        ["Avalonia", "PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml", "Nexaflow.Visuals", "Nexaflow.Features.Writing"];

    private static IEnumerable<Assembly> PluginAssemblies()
    {
        foreach (var dll in Directory.GetFiles(AppContext.BaseDirectory, "Nexaflow.Features.Writing.*.dll"))
        {
            Assembly asm;
            try { asm = Assembly.LoadFrom(dll); } catch { continue; }
            yield return asm;
        }
    }

    private static IEnumerable<(Type Type, SubfeatureAttribute Declared)> Declared(Assembly asm)
    {
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = [.. ex.Types.Where(t => t is not null)!]; }

        foreach (var type in types)
            if (type.GetCustomAttribute<SubfeatureAttribute>() is { } declared) yield return (type, declared);
    }

    [TestMethod]
    public void There_are_Writing_formats_to_check()
    {
        // Every rule below holds of no assemblies at all: a suite that stopped copying them would pass them all.
        Assert.IsTrue(PluginAssemblies().Count() >= 2, "the Markdown and RTF formats are not beside the tests");
    }

    [TestMethod]
    public void Every_Writing_format_declares_itself_a_subfeature_of_Writing()
    {
        List<string> wrong = [];

        foreach (var asm in PluginAssemblies())
        {
            var declared = Declared(asm).ToList();
            if (declared.Count == 0) wrong.Add($"{asm.GetName().Name}: no [Subfeature] type, so it is never found");
            wrong.AddRange(declared.Where(each => each.Declared.Owner != Owner)
                                   .Select(each => $"{each.Type.Name}: a sub-feature of '{each.Declared.Owner}', not of '{Owner}'"));
        }

        Assert.AreEqual(0, wrong.Count, string.Join("; ", wrong));
    }

    [TestMethod]
    public void Every_Writing_format_has_an_id_of_its_own_describes_itself_and_answers_to_it()
    {
        List<string> wrong = [];
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (type, declared) in PluginAssemblies().SelectMany(Declared))
        {
            if (!ids.Add(declared.Id)) wrong.Add($"'{declared.Id}' is declared twice");
            if (string.IsNullOrWhiteSpace(declared.Description)) wrong.Add($"{type.Name}: [Subfeature] needs a Description, for the reader and the assistant");

            // The id a tab's format parameter names is the one the format answers to.
            if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null) continue;
            var id = type.GetProperty("Id")?.GetValue(Activator.CreateInstance(type)) as string;
            if (id != declared.Id) wrong.Add($"{type.Name}: Id '{id}' where [Subfeature] says '{declared.Id}'");
        }

        Assert.AreEqual(0, wrong.Count, string.Join("; ", wrong));
    }

    [TestMethod]
    public void A_Writing_format_reaches_no_UI_toolkit_nor_the_page()
    {
        List<string> offenders = [];

        foreach (var asm in PluginAssemblies())
            foreach (var reference in asm.GetReferencedAssemblies())
                if (reference.Name is { } name && Forbidden.Any(prefix => name == prefix || name.StartsWith(prefix + ".", StringComparison.Ordinal)))
                    offenders.Add($"{asm.GetName().Name} -> {name}");

        Assert.AreEqual(0, offenders.Count, $"a format says what a document is, and the page draws it: {string.Join("; ", offenders)}");
    }
}
