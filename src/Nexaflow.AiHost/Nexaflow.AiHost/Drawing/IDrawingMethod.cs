using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Models;

namespace Nexaflow.AiHost.Drawing;

/// <summary>
/// One way of drawing a picture: a family of image model — the parts it has (<see cref="DrawingParts"/>) and the sampler
/// that drives them. Each takes the GPU a step at a time at the request's priority, and holds a part only while it needs
/// it, in the room the picture borrowed. A new family of image model is a new drawing method.
/// </summary>
internal interface IDrawingMethod
{
    /// <summary>What a model's catalog names it (<see cref="DrawingModel.Method"/>).</summary>
    DrawingMethod Method { get; }

    /// <summary>Whether it draws pictures of this size.</summary>
    bool Draws(int width, int height);

    /// <summary>The size it reads a <paramref name="width"/> × <paramref name="height"/> picture to work from at — its proportions
    /// kept as nearly as its tokens allow — and so draws an edit made from it at. Never asked of a method that draws from a
    /// prompt alone (<see cref="MaxSources"/> 0).</summary>
    (int Width, int Height) ReadSize(int width, int height);

    /// <summary>Whether it is told what to keep out of a picture (<see cref="Draw.NegativePrompt"/>).</summary>
    bool TakesNegativePrompts { get; }

    /// <summary>Whether it draws with a LoRA (<see cref="Draw.Lora"/>).</summary>
    bool TakesLoras { get; }

    /// <summary>How many pictures to work from it reads (<see cref="Draw.Sources"/>); 0 for a method that draws from a
    /// prompt alone.</summary>
    int MaxSources { get; }

    /// <summary>Whether it draws again only what a mask covers over the first source (<see cref="Draw.Mask"/>).</summary>
    bool Masks { get; }

    /// <summary>
    /// Draws each of the request's pictures — <see cref="Draw.Count"/> of them, from seeds one after another — and hands each to
    /// <paramref name="drawn"/> with its seed as soon as it is decoded. What the pictures share (the prompt, the pictures worked from)
    /// is read once; each is then denoised and decoded in turn, the denoiser let go before the decoder is asked for, so a card that
    /// holds one of them at a time draws a batch as it draws one. <paramref name="stepped"/> counts steps across the whole batch.
    /// </summary>
    Task DrawAsync(Draw request, DrawingModel model, Func<string, Task> stage, Func<int, int, Task> stepped, Func<long, SharedBytes, Task> drawn, ModelRegistry.Room room, CancellationToken ct);
}

/// <summary>A request's pictures, drawn one pass after another from seeds one after another.</summary>
internal static class DrawingBatch
{
    /// <summary>The seed each picture is drawn from: the request's, then each one after it.</summary>
    public static IReadOnlyList<long> Seeds(Draw request) => [.. Enumerable.Range(0, request.Count).Select(index => request.Seed + index)];

    /// <summary>One pass's steps told as the batch's: step <c>d</c> of <c>t</c> in pass <c>p</c> is step <c>p·t + d</c> of <c>n·t</c>.</summary>
    public static Func<int, int, Task> Pass(Func<int, int, Task> stepped, int pass, int passes) =>
        (done, total) => stepped(pass * total + done, passes * total);
}
