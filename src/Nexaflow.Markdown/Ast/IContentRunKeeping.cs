using System.Runtime.CompilerServices;

namespace Nexaflow.Markdown.Ast;

/// <summary>
/// What a kind of part keeps of a run of them — a sum, a last place — worked out of a leaf's parts and joined run after run, so what holds
/// a list of a hundred thousand parts asks it of the few runs its question reaches, each worked out once (<see cref="ContentRuns.Kept"/>).
/// </summary>
/// <typeparam name="T">The kind of part.</typeparam>
/// <typeparam name="TKept">What is kept of a run of them.</typeparam>
internal interface IContentRunKeeping<T, TKept> where T : class where TKept : struct
{
    /// <summary>What is kept of <paramref name="parts"/>, one after another — of none, what joins to anything as that thing.</summary>
    static abstract TKept Of(ReadOnlySpan<T> parts);

    /// <summary>What is kept of a run kept as <paramref name="before"/> followed by one kept as <paramref name="after"/>.</summary>
    static abstract TKept Joined(TKept before, TKept after);
}
