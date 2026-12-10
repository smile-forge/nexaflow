using Nexaflow.AiHost.Catalog;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// The files llama.cpp loads as one model, in the order it reads them: a GGUF and the shards it is split into — and whether its
/// multi-token prediction layers are loaded (<see cref="LoadsDrafting"/>), as a drafting head's are, and which of its tensors are read
/// from disk as tokens ask for their rows (<see cref="OnDemandTensors"/>) rather than whole when it loads.
/// </summary>
/// <param name="OnDemandTensors">A pattern naming the tensors read on demand — tensors its architecture marks to be read a row at a
/// time; null where every tensor is read whole.</param>
internal sealed record LlamaFiles(IReadOnlyList<string> Paths, bool LoadsDrafting, string? OnDemandTensors)
{
    /// <summary>The model <paramref name="spec"/> names: its GGUF and shards, in its folder.</summary>
    /// <exception cref="ArgumentException">It names no GGUF.</exception>
    public static LlamaFiles Of(ModelSpec spec)
    {
        if (spec.File is null) throw new ArgumentException($"{spec.Id} names no GGUF to load.", nameof(spec));
        return new LlamaFiles([Path.Combine(spec.Folder, spec.File), .. (spec.Shards ?? []).Select(shard => Path.Combine(spec.Folder, shard))],
                              LoadsDrafting: false, spec.OnDemandTensors);
    }

    /// <summary>The drafting head <paramref name="spec"/> names, in its folder — a model of its own, its multi-token prediction layers
    /// loaded; null where it names none.</summary>
    public static LlamaFiles? DrafterOf(ModelSpec spec)
        => spec.Drafter is { } drafter ? new LlamaFiles([Path.Combine(spec.Folder, drafter)], LoadsDrafting: true, null) : null;

    /// <summary>A model that is one GGUF, read whole.</summary>
    public static LlamaFiles One(string path) => new([path], LoadsDrafting: false, null);

    /// <summary>The GGUF the model is named by: the first of its files.</summary>
    public string First => Paths[0];

    /// <summary>Whether any of its tensors are read on demand.</summary>
    public bool ReadsOnDemand => OnDemandTensors is not null;
}
