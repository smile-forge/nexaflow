using Nexaflow.AiHost.Catalog;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// The files llama.cpp loads as one model, in the order it reads them: its GGUF, the shards that GGUF is split into, and a drafting
/// head loaded with it (<see cref="Drafts"/>) — and whether the tensors its architecture marks to be read a row at a time are read
/// from disk as tokens ask for them (<see cref="ReadsOnDemand"/>) rather than whole when it loads.
/// </summary>
internal sealed record LlamaFiles(IReadOnlyList<string> Paths, bool Drafts, bool ReadsOnDemand)
{
    /// <summary>The files <paramref name="spec"/> names, in its folder.</summary>
    /// <exception cref="ArgumentException">It names no GGUF.</exception>
    public static LlamaFiles Of(ModelSpec spec)
    {
        if (spec.File is null) throw new ArgumentException($"{spec.Id} names no GGUF to load.", nameof(spec));
        List<string> paths = [Path.Combine(spec.Folder, spec.File)];
        paths.AddRange((spec.Shards ?? []).Select(shard => Path.Combine(spec.Folder, shard)));
        if (spec.Drafter is { } drafter) paths.Add(Path.Combine(spec.Folder, drafter));
        return new LlamaFiles(paths, spec.Drafter is not null, spec.OnDemandTensors is not null);
    }

    /// <summary>A model that is one GGUF, read whole.</summary>
    public static LlamaFiles One(string path) => new([path], Drafts: false, ReadsOnDemand: false);

    /// <summary>The GGUF the model is named by: the first of its files.</summary>
    public string First => Paths[0];
}
