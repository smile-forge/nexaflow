using Avalonia.Input;
using Nexaflow.Features.Video.ViewModels;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// The player's keys, the same in the tab and in fullscreen: Space or K plays and pauses, ← and → step five seconds, ↑ and ↓ step
/// the volume, M mutes, F toggles fullscreen and I the info panel; Esc leaves fullscreen.
/// </summary>
internal static class VideoKeys
{
    /// <summary>What <paramref name="key"/> does on <paramref name="page"/>, or null when it does nothing here.</summary>
    public static Action? ActionFor(VideoViewModel page, ConsoleKey key, KeyModifiers modifiers)
    {
        if (modifiers != KeyModifiers.None) return null;
        return key switch
        {
            ConsoleKey.Spacebar or ConsoleKey.K           => () => page.TogglePlayPauseCommand.Execute(null),
            ConsoleKey.LeftArrow                          => () => page.StepBackCommand.Execute(null),
            ConsoleKey.RightArrow                         => () => page.StepForwardCommand.Execute(null),
            ConsoleKey.UpArrow                            => () => page.StepVolume(VideoViewModel.VolumeStep),
            ConsoleKey.DownArrow                          => () => page.StepVolume(-VideoViewModel.VolumeStep),
            ConsoleKey.M                                  => () => page.ToggleMuteCommand.Execute(null),
            ConsoleKey.F                                  => () => page.ToggleFullScreenCommand.Execute(null),
            ConsoleKey.I                                  => () => page.ToggleInfoPanelCommand.Execute(null),
            ConsoleKey.Escape when page.IsFullScreen      => page.ExitFullScreen,
            _                                             => null,
        };
    }

    /// <summary>The console key an Avalonia key stands for, among the player's keys; null for any other.</summary>
    public static ConsoleKey? ConsoleKeyOf(Key key) => key switch
    {
        Key.Space  => ConsoleKey.Spacebar,
        Key.K      => ConsoleKey.K,
        Key.Left   => ConsoleKey.LeftArrow,
        Key.Right  => ConsoleKey.RightArrow,
        Key.Up     => ConsoleKey.UpArrow,
        Key.Down   => ConsoleKey.DownArrow,
        Key.M      => ConsoleKey.M,
        Key.F      => ConsoleKey.F,
        Key.I      => ConsoleKey.I,
        Key.Escape => ConsoleKey.Escape,
        _          => null,
    };
}
