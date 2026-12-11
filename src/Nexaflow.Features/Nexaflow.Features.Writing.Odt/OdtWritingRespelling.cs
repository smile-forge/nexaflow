using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;

namespace Nexaflow.Features.Writing.Odt;

/// <summary>
/// OpenDocument text saved between its package (.odt, .ott) and its flat file (.fodt): flattened, every picture and object the package holds
/// written into the one document; or parted, every picture written into it written out beside the parts it is packed with.
/// </summary>
internal sealed class OdtWritingRespelling : IWritingRespelling
{
    public static OdtWritingRespelling Instance { get; } = new();

    private OdtWritingRespelling()
    {
    }

    /// <summary>Whether both are flat, or both packages: a text and its template are written alike, their packages typed apart.</summary>
    public bool Alike(string from, string to) => OdtFlat.Names(from) == OdtFlat.Names(to);

    public Task<string> RespellAsync(IVirtualFileSystem vfs, string text, string from, string? folder, string to, string into, CancellationToken ct) =>
        OdtFlat.Names(to)
            ? OdtFlat.FlattenAsync(vfs, text, folder, ct)
            : OdtFlat.UnflattenAsync(vfs, text, into, OdtPackage.MimeTypeOf(to), ct);
}
