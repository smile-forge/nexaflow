using Nexaflow.Features.Common.Jobs;

namespace Nexaflow.Features.Common.Conversion;

/// <summary>
/// One thing content converts into — pictured pages into Markdown, say — registered by the feature that does it and found by the
/// pages that offer content (<see cref="IContentConversions"/>). The page makes sure what it runs on is here (<see cref="Models"/>,
/// offered with <see cref="IShellServices.OfferModels"/>) before it converts; the conversion itself is a workspace job
/// (<see cref="IShellServices.StartWorkspaceJob"/>), the workspace's from then on.
/// </summary>
public interface IContentConversion
{
    /// <summary>The kind of content it takes: a <see cref="ConvertibleContent"/> record type.</summary>
    Type From { get; }

    /// <summary>What it makes, as a name pages and tests tell conversions apart by: <c>markdown</c>.</summary>
    string To { get; }

    /// <summary>What a page's Convert offers it as, in the user's language.</summary>
    string Title { get; }

    /// <summary>Whether this machine can run it at all: what it runs on is here, or can be fetched.</summary>
    bool Available { get; }

    /// <summary>The models it runs on, which must be here before it converts — the page offers their download.</summary>
    IReadOnlyList<IToolModels> Models { get; }

    /// <summary>
    /// The job converting <paramref name="content"/>, for the page to hand to its workspace. What it makes opens beside
    /// <paramref name="caller"/> while that tab is still open, and as a tab of its own once it is not. The job lets go of what the
    /// content holds (<see cref="ConvertibleContent.Holding"/>) when it ends.
    /// </summary>
    IWorkspaceJob Convert(ConvertibleContent content, Page? caller);
}

/// <summary>The conversions the runtime's features register, as a page finds what its content converts into.</summary>
public interface IContentConversions
{
    /// <summary>The conversions taking content of <paramref name="kind"/> that this machine can run, as the user is offered them.</summary>
    IReadOnlyList<IContentConversion> For(Type kind);
}
