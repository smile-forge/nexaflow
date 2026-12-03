using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Data;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// A control behind an AI ability gate: disabled while the gate is closed, its tooltip the gate's saying why, and its own back
/// once the gate opens — bound as it was, so a tooltip that follows its page goes on following it.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class AiAbilityGatingTests
{
    private abstract class Notifying : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>A gate as a page's is: whether it is open, and why not.</summary>
    private sealed class Gate : Notifying
    {
        private bool _isEnabled = true;
        private string? _disabledTip = "No model";

        public bool IsEnabled { get => _isEnabled; set => Set(ref _isEnabled, value); }
        public string? DisabledTip { get => _disabledTip; set => Set(ref _disabledTip, value); }
    }

    /// <summary>What a page says on its button.</summary>
    private sealed class Page : Notifying
    {
        private string _tip = "Translate it";

        public string Tip { get => _tip; set => Set(ref _tip, value); }
    }

    [TestMethod]
    public void AClosedGate_SaysWhy_AndOpenAgain_TheControlsOwnTipIsBoundAsItWas() => AvaloniaSession.Run(() =>
    {
        var gate = new Gate();
        var page = new Page();
        var button = new Button { DataContext = page };
        button.Bind(ToolTip.TipProperty, new ReflectionBinding(nameof(Page.Tip)));
        AiAbilityGating.SetGate(button, gate);

        Assert.AreEqual("Translate it", ToolTip.GetTip(button));
        Assert.IsTrue(ToolTip.GetShowOnDisabled(button), "a disabled control still says why");

        gate.IsEnabled = false;
        Assert.IsFalse(button.IsEnabled);
        Assert.AreEqual("No model", ToolTip.GetTip(button), "closed, the gate says why");

        gate.DisabledTip = "Pick a model in Settings";
        Assert.AreEqual("Pick a model in Settings", ToolTip.GetTip(button), "and follows what the gate says");

        gate.IsEnabled = true;
        Assert.IsTrue(button.IsEnabled);
        page.Tip = "Translating into French";
        Assert.AreEqual("Translating into French", ToolTip.GetTip(button), "open again, the button's own tip is bound as it was");

        gate.IsEnabled = false;
        gate.IsEnabled = true;
        page.Tip = "Translate it";
        Assert.AreEqual("Translate it", ToolTip.GetTip(button), "however often the gate closes and opens");
    });

    [TestMethod]
    public void TakingTheGateAway_LeavesTheControlAsItWas() => AvaloniaSession.Run(() =>
    {
        var gate = new Gate { IsEnabled = false };
        var button = new Button();
        ToolTip.SetTip(button, "Translate it");
        AiAbilityGating.SetGate(button, gate);
        Assert.AreEqual("No model", ToolTip.GetTip(button));

        AiAbilityGating.SetGate(button, null);
        Assert.AreEqual("Translate it", ToolTip.GetTip(button), "the control's own tip, untouched");

        gate.IsEnabled = true;
        gate.IsEnabled = false;
        Assert.AreEqual("Translate it", ToolTip.GetTip(button), "a gate taken away no longer answers for it");
    });
}
