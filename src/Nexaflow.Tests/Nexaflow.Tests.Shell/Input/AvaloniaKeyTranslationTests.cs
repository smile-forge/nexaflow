using Avalonia.Input;

using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;

using AvaloniaModifiers = Avalonia.Input.KeyModifiers;
using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Tests.Shell.Input;

/// <summary>The keys handlers claim, as the Avalonia shell hands them over: Avalonia's press, the contracts' name for it.</summary>
[TestClass]
[CoversNode("interaction")]
public class AvaloniaKeyTranslationTests
{
    [TestMethod]
    [DataRow(Key.A, ConsoleKey.A)]
    [DataRow(Key.C, ConsoleKey.C)]
    [DataRow(Key.V, ConsoleKey.V)]
    [DataRow(Key.X, ConsoleKey.X)]
    [DataRow(Key.Z, ConsoleKey.Z)]
    [DataRow(Key.Enter, ConsoleKey.Enter)]
    [DataRow(Key.Delete, ConsoleKey.Delete)]
    [DataRow(Key.Back, ConsoleKey.Backspace)]
    [DataRow(Key.Tab, ConsoleKey.Tab)]
    [DataRow(Key.Escape, ConsoleKey.Escape)]
    [DataRow(Key.Space, ConsoleKey.Spacebar)]
    [DataRow(Key.F1, ConsoleKey.F1)]
    [DataRow(Key.F5, ConsoleKey.F5)]
    [DataRow(Key.F24, ConsoleKey.F24)]
    [DataRow(Key.Up, ConsoleKey.UpArrow)]
    [DataRow(Key.Down, ConsoleKey.DownArrow)]
    [DataRow(Key.Left, ConsoleKey.LeftArrow)]
    [DataRow(Key.Right, ConsoleKey.RightArrow)]
    [DataRow(Key.Add, ConsoleKey.Add)]
    [DataRow(Key.Subtract, ConsoleKey.Subtract)]
    [DataRow(Key.D0, ConsoleKey.D0)]
    [DataRow(Key.D9, ConsoleKey.D9)]
    [DataRow(Key.NumPad0, ConsoleKey.NumPad0)]
    [DataRow(Key.NumPad9, ConsoleKey.NumPad9)]
    [DataRow(Key.OemPlus, ConsoleKey.OemPlus)]
    [DataRow(Key.OemTilde, ConsoleKey.Oem3)]
    public void AKey_IsItsVirtualKey(Key pressed, ConsoleKey expected)
        => Assert.AreEqual(expected, pressed.ToConsoleKey());

    [TestMethod]
    [DataRow(Key.ImeProcessed)]
    [DataRow(Key.DeadCharProcessed)]
    [DataRow(Key.None)]
    public void AKeyStandingForAnother_IsNoneAHandlerClaims(Key pressed)
        => Assert.AreEqual((ConsoleKey)0, pressed.ToConsoleKey(), $"{pressed} came to a key a handler could claim");

    [TestMethod]
    public void EveryCombinationOfModifiers_CarriesAcross()
    {
        AvaloniaModifiers[] each = [AvaloniaModifiers.Alt, AvaloniaModifiers.Control, AvaloniaModifiers.Shift, AvaloniaModifiers.Meta];
        for (var bits = 0; bits < 1 << each.Length; bits++)
        {
            var pressed = each.Where((_, i) => (bits & (1 << i)) != 0).Aggregate(AvaloniaModifiers.None, (held, one) => held | one);
            var held    = pressed.ToKeyModifiers();

            Assert.AreEqual(pressed.HasFlag(AvaloniaModifiers.Alt), held.HasFlag(KeyModifiers.Alt));
            Assert.AreEqual(pressed.HasFlag(AvaloniaModifiers.Control), held.HasFlag(KeyModifiers.Control));
            Assert.AreEqual(pressed.HasFlag(AvaloniaModifiers.Shift), held.HasFlag(KeyModifiers.Shift));
            Assert.AreEqual(pressed.HasFlag(AvaloniaModifiers.Meta), held.HasFlag(KeyModifiers.Windows));
        }
    }
}
