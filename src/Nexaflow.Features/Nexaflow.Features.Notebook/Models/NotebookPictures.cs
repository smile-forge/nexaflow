using System;
using System.Collections.Generic;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Features.Notebook.Models;

/// <summary>
/// The pictures a markdown cell names: one it carries inside the notebook (<c>attachment:name</c>), answered from the cell; anything else
/// from beside the notebook, as a markdown file's pictures are.
/// </summary>
/// <param name="attachments">The cell's own pictures, by name (<see cref="NotebookCell.Attachments"/>).</param>
/// <param name="beside">The pictures beside the notebook, which every cell of it shares.</param>
public sealed class NotebookPictures(IReadOnlyDictionary<string, byte[]> attachments, IContentPictures beside) : IContentPictures
{
    private const string Attached = "attachment:";

    public byte[]? Named(string named) =>
        named.StartsWith(Attached, StringComparison.OrdinalIgnoreCase)
            ? attachments.GetValueOrDefault(Uri.UnescapeDataString(named[Attached.Length..]))
            : beside.Named(named);

    /// <summary>Only a picture from beside the notebook is ever on its way; the cell's own are at hand.</summary>
    public event EventHandler? Arrived
    {
        add => beside.Arrived += value;
        remove => beside.Arrived -= value;
    }
}
