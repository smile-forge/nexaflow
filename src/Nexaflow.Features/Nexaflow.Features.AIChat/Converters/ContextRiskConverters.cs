using Avalonia.Data.Converters;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.AIChat.Converters;

/// <summary>
/// Whether a pinned page's <see cref="ContextSecurityRisk"/> is the level a badge stands for — bound to the observable
/// <see cref="Page.SecurityRisk"/>, so the chip's badge follows a page that moves somewhere riskier.
/// </summary>
public static class ContextRiskConverters
{
    /// <summary>True for an elevated risk: the AI can make broad changes within the page's scope.</summary>
    public static readonly IValueConverter IsMedium =
        new FuncValueConverter<ContextSecurityRisk, bool>(risk => risk == ContextSecurityRisk.Medium);

    /// <summary>True for a high risk: the page's scope is broad and sensitive.</summary>
    public static readonly IValueConverter IsHigh =
        new FuncValueConverter<ContextSecurityRisk, bool>(risk => risk == ContextSecurityRisk.High);
}
