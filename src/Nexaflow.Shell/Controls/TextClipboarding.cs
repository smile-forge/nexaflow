using Avalonia.Interactivity;

using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// Copying the shell's own text — the reply card, voice mode's panels, the About notices, the setup wizard: what the text inside a
/// part of the shell asks to copy is placed on its window's clipboard as IO.Documents writes a copy. None of it is written in, so
/// nothing in it pastes.
/// </summary>
internal static class TextClipboarding
{
    /// <summary>Copies what the text inside <paramref name="part"/> asks to copy.</summary>
    public static void Offer(Interactive part)
        => NexaTextSurface.AddCopyingHandler(part, (_, e) => e.Placed = ClipboardRouter.Write(part, ContentClipboard.Payload(e.Copy)));
}
