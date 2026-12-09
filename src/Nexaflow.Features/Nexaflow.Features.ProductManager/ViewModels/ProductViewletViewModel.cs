using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.ProductManager.ClientTools;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>
/// The product viewlet over a folder that holds a product: its name, how far along it is, and the way into it. Gives the
/// assistant the product's outline and the product tools for that folder.
/// </summary>
public sealed partial class ProductViewletViewModel(IShellServices shell, string folderPath) : ObservableObject, IViewletAiSurface
{
    [ObservableProperty] private string _title = Str.Get("ProductManager.Viewlet.Name");
    [ObservableProperty] private string _summary = "…";

    /// <summary>Reads the product again, as it is now on disk.</summary>
    public void Refresh()
    {
        try
        {
            var state = new ProductStore(folderPath).Load();
            Title = string.IsNullOrWhiteSpace(state.Product.Product)
                ? Str.Get("ProductManager.Viewlet.Name") : Str.Format("ProductManager.Viewlet.TitleFormat", state.Product.Product);

            var p = ProductScope.Progress(state);
            Summary = p.Faulted > 0
                ? Str.Format("ProductManager.Viewlet.SummaryFaultedFormat", p.Nodes, p.DoneLeaves, p.Leaves, p.Faulted)
                : Str.Format("ProductManager.Viewlet.SummaryFormat", p.Nodes, p.DoneLeaves, p.Leaves);
        }
        catch
        {
            Summary = Str.Get("ProductManager.Viewlet.ReadFailed");
        }
    }

    [RelayCommand]
    private void Open() => shell.OpenTab(ProductManagerTabRegistration.StaticPageKind, new() { ["path"] = folderPath });

    public string? GetContext()
    {
        try { return ProductTools.Describe(new ProductStore(folderPath).Load(), null); }
        catch { return null; }
    }

    public IReadOnlyList<IClientTool> GetClientTools() => ProductTools.ForRoot(folderPath);
}
