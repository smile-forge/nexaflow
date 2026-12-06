using Avalonia.Media;

using Nexaflow.Features.Common.Dependencies;
using Nexaflow.Localization;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Options;

/// <summary>
/// A component's row on the About page: what it says of what was found, and in which of the theme's colours — success for one in
/// place, the danger colour where something is broken without it, the warning colour where something merely does better with it, and
/// muted where nothing was learned.
/// </summary>
[TestClass]
[CoversNode("system-components")]
public class ComponentRowTests
{
    private static readonly IBrush Success = new SolidColorBrush(Colors.Green);
    private static readonly IBrush Warning = new SolidColorBrush(Colors.Orange);
    private static readonly IBrush Danger  = new SolidColorBrush(Colors.Red);
    private static readonly IBrush Muted   = new SolidColorBrush(Colors.Gray);

    private static IBrush? Theme(string key) => key switch
    {
        "SuccessBrush"   => Success,
        "WarningBrush"   => Warning,
        "DangerBrush"    => Danger,
        "TextMutedBrush" => Muted,
        _                => null,
    };

    private static ExternalDependencyReport Report(ExternalDependencyKind kind, ExternalDependencyStatus status)
        => new("nvidia-cuda-driver", "NVIDIA CUDA driver", "", kind, null, status, ["Core"]);

    [TestMethod]
    public void AnUnusableRow_ReadsAsFoundButNotUsable_InTheWarningColourOfAnOptionalComponent()
    {
        var report = Report(ExternalDependencyKind.Optional, new ExternalDependencyStatus(ExternalDependencyState.Unusable, "12.8"));

        var row = new ComponentRow(report, Theme);

        Assert.AreEqual(Str.Format("Shell.Components.UnusableFormat", "12.8"), row.StatusLabel);
        Assert.AreSame(Warning, row.Brush);
        Assert.IsFalse(report.IsBlocking, "an optional component is never the page's alarm");
        Assert.IsTrue((report with { Kind = ExternalDependencyKind.Required }).IsBlocking, "a required one found unusable is");
    }

    [TestMethod]
    public void AMissingComponent_IsMissingInTheDangerColour_WhereItIsRequired_AndNotInstalledInTheWarningOne_WhereNot()
    {
        var required = new ComponentRow(Report(ExternalDependencyKind.Required, new ExternalDependencyStatus(ExternalDependencyState.Missing)), Theme);
        var optional = new ComponentRow(Report(ExternalDependencyKind.Optional, new ExternalDependencyStatus(ExternalDependencyState.Missing)), Theme);

        Assert.AreEqual(Str.Get("Shell.Components.Missing"), required.StatusLabel);
        Assert.AreSame(Danger, required.Brush);
        Assert.AreEqual(Str.Get("Shell.Components.NotInstalled"), optional.StatusLabel);
        Assert.AreSame(Warning, optional.Brush);
    }

    [TestMethod]
    public void AComponentInPlace_IsInTheSuccessColour_AndOneNothingWasLearnedOf_IsMuted()
    {
        Assert.AreSame(Success, new ComponentRow(Report(ExternalDependencyKind.Required, new ExternalDependencyStatus(ExternalDependencyState.Present, "13.0")), Theme).Brush);

        var unknown = new ComponentRow(Report(ExternalDependencyKind.Required, ExternalDependencyStatus.Unknown()), Theme);
        Assert.AreEqual(Str.Get("Shell.Components.Unknown"), unknown.StatusLabel);
        Assert.AreSame(Muted, unknown.Brush);
    }
}
