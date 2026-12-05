using System;
using Nexaflow.Markdown.Layout;

using Nexaflow.Markdown.Binding;
using Nexaflow.Markdown.Engine.Stages;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What the host showing some content says about it that the source does not, and that what is laid out depends on — what the
/// engine is told, and what a language's stages read.
/// </summary>
/// <param name="Pictures">
/// Where a picture the content names is found — an <c>![](…)</c>, a word cloud's <c>mask:</c>, a diagram's <c>img:</c>. The host's
/// own resolver first, then the document's folder, so a document that does not live on disk brings its pictures the way it
/// brings the rest of them, and a block can reach nowhere an image could not. Null where there is nothing to resolve against, and
/// a picture named is then one that could not be found.
/// </param>
/// <param name="Links">
/// The host's say in how a link looks, asked for every link with where it points and the words it was written as — the help pane
/// marks a <c>locate:</c> link this way without disturbing those words. Null where the host has nothing to say, which is most.
/// </param>
/// <param name="Data">
/// What a <c>{{…}}</c> written in a diagram is read against — the host's own object, asked by path. Null leaves a binding drawn as
/// the characters it was written with, so a document nobody has bound to still reads.
/// </param>
/// <param name="PdfResources">
/// What a PDF written as text leaves to whoever read it — its fonts, pictures, colours and shadings, which the text names but does not
/// carry (<see cref="Pdf.IPdfResources"/>). Null where nobody did, and a page draws only what its text says.
/// </param>
public sealed record ContentInputs(
    Func<string, LayoutPicture?>? Pictures = null,
    Func<string, string, LinkLook?>? Links = null,
    IDataContext? Data = null,
    Pdf.IPdfResources? PdfResources = null)
{
    /// <summary>A host with nothing to say.</summary>
    public static ContentInputs None { get; } = new();

    /// <summary>How many of the things the host was asked to bring for the content have arrived — more each time one does.</summary>
    public long Arrived => PdfResources?.PicturesArrived ?? 0;

    /// <summary>
    /// Done once everything the host has been asked to bring for the content so far has arrived or been found unreadable — at once, where
    /// nothing was asked for.
    /// </summary>
    public Task SettledAsync(CancellationToken ct) => PdfResources?.SettledAsync(ct) ?? Task.CompletedTask;
}
