using Nexaflow.Features.Common.Conversion;

namespace Nexaflow.Session.Services;

/// <summary>
/// The conversions a runtime's features register (<see cref="IContentConversion"/>), found for a page by the kind of content it
/// offers. They are built the first time a page asks — so a feature that converts loads only once something offers it content —
/// and kept for the runtime.
/// </summary>
/// <param name="build">Builds the runtime's conversions.</param>
internal sealed class ContentConversions(Func<IReadOnlyList<IContentConversion>> build) : IContentConversions
{
    private readonly Lazy<IReadOnlyList<IContentConversion>> _all = new(build);

    public IReadOnlyList<IContentConversion> For(Type kind) =>
        [.. _all.Value.Where(conversion => conversion.From == kind && conversion.Available).OrderBy(conversion => conversion.Title, StringComparer.CurrentCulture)];
}
