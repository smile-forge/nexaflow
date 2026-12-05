using Avalonia;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Visuals.Avalonia.Automation;
using AvaloniaSurface = Nexaflow.Visuals.Avalonia.Text.Surface.NexaTextSurface;
using AvaloniaWindow = Avalonia.Controls.Window;
using WpfSurface = Nexaflow.Visuals.Text.Surface.NexaTextSurface;
using WpfWindow = System.Windows.Window;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// One sample shown live by both libraries — what the <c>view</c> verb opens: each surface in a window of its own toolkit, on that toolkit's
/// thread, the two side by side on the primary screen, the WPF one on the left and the Avalonia one, its screen-reader bridge installed, on
/// the right. The window being used leads: as it scrolls, the other is brought to the same place in the document, so the two are read
/// against each other at any depth. Each holds a copy of the sample of its own, so either can be written in. Ends once both are closed.
/// </summary>
internal static class View
{
    public static async Task<int> Run(WpfSide wpf, AvaloniaSide avalonia, Sample sample)
    {
        var inputs = sample.Inputs?.Invoke();
        var (wpfClosed, avaloniaClosed) = (Closing(), Closing());

        var (left, leftWindow) = await wpf.RunAsync(() =>
        {
            var area = System.Windows.SystemParameters.WorkArea;
            var surface = new WpfSurface { Document = new EditedDocument(sample.Source), WrittenIn = sample.Language, PdfResources = inputs?.PdfResources, IsReadOnly = false };
            var window = new WpfWindow { Title = $"WPF — {sample.Name}", Content = surface, Left = area.Left, Top = area.Top, Width = area.Width / 2, Height = area.Height };

            window.Closed += (_, _) => wpfClosed.TrySetResult();
            window.Show();
            return (surface, window);
        });

        var (right, rightWindow) = await avalonia.RunAsync(() =>
        {
            var surface = new AvaloniaSurface { Document = new EditedDocument(sample.Source), WrittenIn = sample.Language, PdfResources = inputs?.PdfResources, IsReadOnly = false };
            var window = new AvaloniaWindow { Title = $"Avalonia — {sample.Name}", Content = surface };

            if (window.Screens.Primary is { } screen)
            {
                var area = screen.WorkingArea;
                window.Position = new PixelPoint(area.X + (area.Width / 2), area.Y);
                (window.Width, window.Height) = (area.Width / 2 / screen.Scaling, area.Height / screen.Scaling);
            }

            window.Closed += (_, _) => avaloniaClosed.TrySetResult();
            window.Show();
            AutomationBridge.Install(window);
            return (surface, window);
        });

        await wpf.RunAsync(() =>
        {
            left.Editor.Scrolled += (_, _) =>
            {
                if (leftWindow.IsActive) Follow(left.Reference(), place => avalonia.RunAsync(() => right.GoTo(place)));
            };
            return true;
        });

        await avalonia.RunAsync(() =>
        {
            right.Editor.Scrolled += (_, _) =>
            {
                if (rightWindow.IsActive) Follow(right.Reference(), place => wpf.RunAsync(() => left.GoTo(place)));
            };
            return true;
        });

        await Task.WhenAll(wpfClosed.Task, avaloniaClosed.Task);
        return 0;
    }

    private static TaskCompletionSource Closing() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The place the leading window stands at, sent to the other window's thread without waiting for it there.</summary>
    private static void Follow(ContentPath place, Func<ContentPath, Task<bool>> goTo) => _ = goTo(place);
}
