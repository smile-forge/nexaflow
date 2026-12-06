using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Ribbon;
using Nexaflow.Features.WindowsRegistry.ViewModels;
using Nexaflow.Icons;

namespace Nexaflow.Features.WindowsRegistry.RibbonHandlers;

/// <summary>
/// Pins a registry tab to the ribbon, baking the current key into the button (re-rooting the tree
/// there) so it always re-opens rooted at that exact key. Clicking just re-opens the page kind.
/// </summary>
public sealed class RegistryTabPinHandler : ITabPinHandler
{
    public string TabPageKind => RegistryPageRegistration.PageKind;

    public RibbonPinResult? Pin(Page tab, int insertIndex = -1)
    {
        if (tab.ViewModel is RegistryViewModel vm)
        {
            vm.ResetRootToCurrentKey();               // re-root the tree at the current key before pinning
            var key = vm.Current;

            return new RibbonPinResult
            {
            PageKind   = RegistryPageRegistration.PageKind,
            Label      = key.Label,
            Icon       = IconRef.Emoji("🗝"),
            PageParams = RegistryPageRegistration.ParamsFor(key),
            };
        }

        // View-model not yet made — snapshot whatever the tab already knows.
        return new RibbonPinResult
        {
            PageKind   = RegistryPageRegistration.PageKind,
            Label      = tab.Title,
            Icon       = IconRef.Parse(tab.Icon),
            PageParams = tab.PageParams is not null ? new(tab.PageParams) : null
        };
    }
}
