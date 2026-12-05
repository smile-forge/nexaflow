using Avalonia.Data.Converters;

using Nexaflow.Localization;
using Nexaflow.Shell.ViewModels;

namespace Nexaflow.Shell.Converters;

/// <summary>How the setup wizard shows its choices.</summary>
public static class WizardConverters
{
    /// <summary>A model's name as a kind's picker lists it: the invariant none entry in the window's language, any other as it is.</summary>
    public static readonly IValueConverter ModelName = new FuncValueConverter<string?, string?>(
        name => name == WizardModelKindChoice.None ? Str.Get("Shell.Wizard.Kinds.None") : name);
}
