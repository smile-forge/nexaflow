using System.Reflection;

using Nexaflow.Shell;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Tests.Shell.Options;

/// <summary>
/// The shell's own pages — Options' and Configure's sections, the placeholder a missing feature leaves — are made by the view
/// registry from the model each is marked as drawing: through the one constructor taking that model. A page without it is never
/// made, and its section shows nothing.
/// </summary>
[TestClass]
[CoversNode("options")]
public class PageViewConstructionTests
{
    [TestMethod]
    public void EveryViewTheShellMarks_IsMadeFromItsModel()
    {
        var marked = typeof(App).Assembly.GetTypes()
            .SelectMany(view => view.GetCustomAttributes<ViewForAttribute>().Select(mark => (View: view, Model: mark.ModelType)))
            .ToList();
        Assert.IsTrue(marked.Count > 0, "the shell marks no view as drawing a model");

        var unmade = marked
            .Where(page => page.View.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Count(made => made.GetParameters() is [var only] && only.ParameterType.IsAssignableFrom(page.Model)) != 1)
            .Select(page => $"{page.View.Name} draws {page.Model.Name} but has no one constructor taking it")
            .ToList();

        Assert.AreEqual(0, unmade.Count, string.Join("\n", unmade));
    }
}
