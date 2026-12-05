using Nexaflow.AiHost.Contracts;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// A model's last hidden state over a text, every token's row: what a model that reads prompts for another gives it,
/// in place of a reply. A context of its own that keeps hidden states and pools none of them. Each read starts from
/// nothing — a recurrent model's state included — takes the text a batch at a time, and keeps every token's row. Every
/// read takes the context's lock: llama.cpp serves one caller at a time.
/// </summary>
internal sealed unsafe class LlamaHiddenStates : IDisposable
{
    private readonly object _gate = new();
    private readonly IntPtr _memory;
    private IntPtr _context;
    private readonly LlamaBatch _batch;

    /// <param name="longest">The most tokens a read takes: the context is made that long.</param>
    /// <exception cref="HostRequestException">llama.cpp would not make the context.</exception>
    public LlamaHiddenStates(LlamaModel model, int longest)
    {
        var parameters = LlamaNative.ContextDefaults();
        parameters.Context = (uint)longest;
        parameters.Batch = LlamaContext.DefaultBatch;
        parameters.MicroBatch = LlamaContext.DefaultBatch;
        parameters.MaxSequences = 1;
        parameters.Embeddings = 1;
        parameters.PoolingType = LlamaNative.NoPooling;
        parameters.FlashAttention = LlamaNative.FlashAttention.Auto;
        _context = LlamaNative.ContextInit(model.Handle, parameters);
        if (_context == IntPtr.Zero)
            throw new HostRequestException(HostErrorKind.Runtime, $"llama.cpp could not make a context of {longest} tokens; see the host's log.");
        _memory = LlamaNative.ContextMemory(_context);
        try { _batch = new LlamaBatch(_context); }
        catch
        {
            LlamaNative.ContextFree(_context);
            throw;
        }
        Width = LlamaNative.ModelWidth(model.Handle);
        Longest = (int)LlamaNative.ContextSize(_context);
    }

    /// <summary>The values in each token's row.</summary>
    public int Width { get; }

    /// <summary>The most tokens a read takes.</summary>
    public int Longest { get; }

    /// <summary>The last hidden state over <paramref name="tokens"/>, [tokens, <see cref="Width"/>] row-major.</summary>
    public float[] Read(ReadOnlySpan<int> tokens)
    {
        if (tokens.Length == 0 || tokens.Length > Longest)
            throw new ArgumentOutOfRangeException(nameof(tokens), tokens.Length, $"1 to {Longest} tokens per read.");
        var rows = new float[tokens.Length * Width];
        lock (_gate)
        {
            var context = _context != IntPtr.Zero ? _context : throw new ObjectDisposedException(nameof(LlamaHiddenStates));
            LlamaNative.MemoryClear(_memory, data: true);
            for (int start = 0; start < tokens.Length; start += LlamaContext.DefaultBatch)
            {
                int count = Math.Min(LlamaContext.DefaultBatch, tokens.Length - start);
                _batch.Clear();
                for (int i = 0; i < count; i++)
                    _batch.Add(0, tokens[start + i], start + i, BatchOutput.HiddenState);
                LlamaContext.Check(_batch.Read());
                for (int i = 0; i < count; i++)
                {
                    float* row = LlamaNative.HiddenState(context, i);
                    if (row is null) throw new HostRequestException(HostErrorKind.Runtime, "llama.cpp kept no hidden state for a token it read.");
                    new ReadOnlySpan<float>(row, Width).CopyTo(rows.AsSpan((start + i) * Width, Width));
                }
            }
        }
        return rows;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_context == IntPtr.Zero) return;
            _batch.Dispose();
            LlamaNative.ContextFree(_context);
            _context = IntPtr.Zero;
        }
    }
}
