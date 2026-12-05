using Avalonia.Input;

using Nexaflow.Interaction;

using AvaloniaModifiers = Avalonia.Input.KeyModifiers;
using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Shell.Services;

/// <summary>
/// Avalonia's keys as the input contracts name them. The one place the two vocabularies meet: the shell translates as it hears a
/// key, so no handler is ever given an Avalonia one.
/// </summary>
internal static class KeyTranslation
{
    /// <summary>
    /// The virtual key <paramref name="key"/> stands for. A key Avalonia reports only as standing for another — an IME's
    /// composition, a dead key — comes to a key no handler claims, so those presses stay the toolkit's.
    /// </summary>
    public static ConsoleKey ToConsoleKey(this Key key) => key switch
    {
        >= Key.A and <= Key.Z           => ConsoleKey.A + (key - Key.A),
        >= Key.D0 and <= Key.D9         => ConsoleKey.D0 + (key - Key.D0),
        >= Key.NumPad0 and <= Key.NumPad9 => ConsoleKey.NumPad0 + (key - Key.NumPad0),
        >= Key.F1 and <= Key.F24        => ConsoleKey.F1 + (key - Key.F1),
        Key.Back                        => ConsoleKey.Backspace,
        Key.Tab                         => ConsoleKey.Tab,
        Key.Clear                       => ConsoleKey.Clear,
        Key.Enter                       => ConsoleKey.Enter,
        Key.Pause                       => ConsoleKey.Pause,
        Key.Escape                      => ConsoleKey.Escape,
        Key.Space                       => ConsoleKey.Spacebar,
        Key.PageUp                      => ConsoleKey.PageUp,
        Key.PageDown                    => ConsoleKey.PageDown,
        Key.End                         => ConsoleKey.End,
        Key.Home                        => ConsoleKey.Home,
        Key.Left                        => ConsoleKey.LeftArrow,
        Key.Up                          => ConsoleKey.UpArrow,
        Key.Right                       => ConsoleKey.RightArrow,
        Key.Down                        => ConsoleKey.DownArrow,
        Key.Select                      => ConsoleKey.Select,
        Key.Print                       => ConsoleKey.Print,
        Key.Execute                     => ConsoleKey.Execute,
        Key.PrintScreen                 => ConsoleKey.PrintScreen,
        Key.Insert                      => ConsoleKey.Insert,
        Key.Delete                      => ConsoleKey.Delete,
        Key.Help                        => ConsoleKey.Help,
        Key.LWin                        => ConsoleKey.LeftWindows,
        Key.RWin                        => ConsoleKey.RightWindows,
        Key.Apps                        => ConsoleKey.Applications,
        Key.Sleep                       => ConsoleKey.Sleep,
        Key.Multiply                    => ConsoleKey.Multiply,
        Key.Add                         => ConsoleKey.Add,
        Key.Separator                   => ConsoleKey.Separator,
        Key.Subtract                    => ConsoleKey.Subtract,
        Key.Decimal                     => ConsoleKey.Decimal,
        Key.Divide                      => ConsoleKey.Divide,
        Key.BrowserBack                 => ConsoleKey.BrowserBack,
        Key.BrowserForward              => ConsoleKey.BrowserForward,
        Key.BrowserRefresh              => ConsoleKey.BrowserRefresh,
        Key.BrowserStop                 => ConsoleKey.BrowserStop,
        Key.BrowserSearch               => ConsoleKey.BrowserSearch,
        Key.BrowserFavorites            => ConsoleKey.BrowserFavorites,
        Key.BrowserHome                 => ConsoleKey.BrowserHome,
        Key.VolumeMute                  => ConsoleKey.VolumeMute,
        Key.VolumeDown                  => ConsoleKey.VolumeDown,
        Key.VolumeUp                    => ConsoleKey.VolumeUp,
        Key.MediaNextTrack              => ConsoleKey.MediaNext,
        Key.MediaPreviousTrack          => ConsoleKey.MediaPrevious,
        Key.MediaStop                   => ConsoleKey.MediaStop,
        Key.MediaPlayPause              => ConsoleKey.MediaPlay,
        Key.LaunchMail                  => ConsoleKey.LaunchMail,
        Key.SelectMedia                 => ConsoleKey.LaunchMediaSelect,
        Key.LaunchApplication1          => ConsoleKey.LaunchApp1,
        Key.LaunchApplication2          => ConsoleKey.LaunchApp2,
        Key.OemSemicolon                => ConsoleKey.Oem1,
        Key.OemPlus                     => ConsoleKey.OemPlus,
        Key.OemComma                    => ConsoleKey.OemComma,
        Key.OemMinus                    => ConsoleKey.OemMinus,
        Key.OemPeriod                   => ConsoleKey.OemPeriod,
        Key.OemQuestion                 => ConsoleKey.Oem2,
        Key.OemTilde                    => ConsoleKey.Oem3,
        Key.OemOpenBrackets             => ConsoleKey.Oem4,
        Key.OemPipe                     => ConsoleKey.Oem5,
        Key.OemCloseBrackets            => ConsoleKey.Oem6,
        Key.OemQuotes                   => ConsoleKey.Oem7,
        Key.Oem8                        => ConsoleKey.Oem8,
        Key.OemBackslash                => ConsoleKey.Oem102,
        Key.Play                        => ConsoleKey.Play,
        Key.Zoom                        => ConsoleKey.Zoom,
        Key.Pa1                         => ConsoleKey.Pa1,
        Key.OemClear                    => ConsoleKey.OemClear,
        _                               => 0,
    };

    public static KeyModifiers ToKeyModifiers(this AvaloniaModifiers modifiers)
    {
        var held = KeyModifiers.None;
        if (modifiers.HasFlag(AvaloniaModifiers.Alt))     held |= KeyModifiers.Alt;
        if (modifiers.HasFlag(AvaloniaModifiers.Control)) held |= KeyModifiers.Control;
        if (modifiers.HasFlag(AvaloniaModifiers.Shift))   held |= KeyModifiers.Shift;
        if (modifiers.HasFlag(AvaloniaModifiers.Meta))    held |= KeyModifiers.Windows;
        return held;
    }
}
