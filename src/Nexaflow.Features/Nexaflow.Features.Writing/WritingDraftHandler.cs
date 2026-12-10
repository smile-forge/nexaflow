using System.Collections.Generic;
using System.IO;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Model;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Plugins;

namespace Nexaflow.Features.Writing;

/// <summary>
/// Claims a <see cref="DraftFile"/> that is a document of a Writing format — one made for the reader, a summary or a translation of a
/// document — from <see cref="IShellServices.HandleObject"/>, and opens it beside what the reader is working on, as a draft whose Save offers
/// the folder it was made from.
/// </summary>
/// <param name="formats">The formats the Writing sub-features supply; read only when a draft is offered, so nothing is loaded for anything else.</param>
public sealed class WritingDraftHandler(IShellServices shell, IReadOnlyList<ISubfeatureHandle<IWritingFormat>> formats) : IGenericObjectHandler
{
    public bool CanHandleObject(object obj) =>
        obj is DraftFile { IsValid: true } draft && WritingFormats.Claiming(formats, draft.Path) is not null;

    public void Handle(object obj)
    {
        if (obj is not DraftFile draft || WritingFormats.Claiming(formats, draft.Path) is not { } format) return;

        shell.OpenTab(WritingTabRegistration.StaticPageKind, new Dictionary<string, string>
        {
            ["path"]                                     = draft.Path,
            [WritingTabRegistration.FormatParameter]     = format.Id,
            [DraftFile.PageParameterName]                = draft.OfferedFolder ?? string.Empty,
        }, inRightPane: true);
    }
}
