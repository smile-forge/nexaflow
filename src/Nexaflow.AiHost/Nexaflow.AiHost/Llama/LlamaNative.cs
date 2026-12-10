using System.Runtime.InteropServices;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// The part of llama.cpp's C API the host calls — <c>llama.h</c>, and from <c>ggml-backend.h</c> the backends' registry
/// (<c>ggml.dll</c>: loading, the devices found) and a device's own answers (<c>ggml-base.dll</c>) — at the build named
/// in <c>llama-cpp.build</c>. The structs mirror that build's headers field for field: moving to
/// another build means comparing its headers with these first (the model tests load a real model through them).
/// </summary>
internal static unsafe partial class LlamaNative
{
    private const string Llama = "llama";
    private const string Ggml = "ggml";
    private const string GgmlBase = "ggml-base";

    [StructLayout(LayoutKind.Sequential)]
    public struct ModelParams
    {
        public IntPtr Devices;
        public IntPtr TensorBufferTypeOverrides;
        public int GpuLayers;
        public SplitMode Split;
        public LoadMode LoadMode;
        public LazyMode LazyMode;
        public int MainGpu;
        public float* TensorSplit;
        public IntPtr ProgressCallback;
        public IntPtr ProgressCallbackUserData;
        public IntPtr KvOverrides;
        public byte VocabOnly;
        public byte CheckTensors;
        public byte UseExtraBufferTypes;
        public byte NoHost;
        public byte NoAlloc;
        public byte LoadMtp;
    }

    public enum SplitMode
    {
        None = 0,
        Layer = 1,
        Row = 2,
        Tensor = 3,
    }

    /// <summary>How llama.cpp reads a model's file (llama_load_mode).</summary>
    public enum LoadMode
    {
        /// <summary>Mapped, where every device the model runs on can read a mapping.</summary>
        Auto = -1,
        /// <summary>Read through the page cache into each tensor's buffer; no mapping outlives the load.</summary>
        None = 0,
        Mmap = 1,
        Mlock = 2,
        MmapMlock = 3,
        /// <summary>Read past the page cache, where the drive allows it.</summary>
        DirectIo = 4,
    }

    /// <summary>How llama.cpp reads the tensors a model's architecture marks to be read a row at a time (llama_lazy_mode) — a table each
    /// token reads a few rows of.</summary>
    public enum LazyMode
    {
        /// <summary>Read whole when the model loads, as every other tensor.</summary>
        Off = 0,
        /// <summary>Read from the file's mapping as tokens ask for its rows, where the tensor is over 4 GiB.</summary>
        Auto = 1,
        /// <summary>Read from the file's mapping as tokens ask for its rows.</summary>
        On = 2,
    }

    public enum FlashAttention
    {
        Auto = -1,
        Disabled = 0,
        Enabled = 1,
    }

    /// <summary>The <c>ggml_type</c>s a context's cache is held as.</summary>
    public enum GgmlType
    {
        F16 = 1,
        Q8_0 = 8,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ContextParams
    {
        public uint Context;
        public uint Batch;
        public uint MicroBatch;
        public uint MaxSequences;
        public uint RecurrentSnapshots;
        public uint MaxOutputs;
        public uint MaxOutputsPerSequence;
        public int Threads;
        public int BatchThreads;
        public int ContextType;
        public int RopeScalingType;
        public int PoolingType;
        public int AttentionType;
        public FlashAttention FlashAttention;
        public float RopeFrequencyBase;
        public float RopeFrequencyScale;
        public float YarnExtensionFactor;
        public float YarnAttentionFactor;
        public float YarnBetaFast;
        public float YarnBetaSlow;
        public uint YarnOriginalContext;
        public IntPtr EvalCallback;
        public IntPtr EvalCallbackUserData;
        public int KeyType;
        public int ValueType;
        public nuint MoeCacheSize;
        public float MoeCacheCpuShare;
        public IntPtr AbortCallback;
        public IntPtr AbortCallbackData;
        public byte Embeddings;
        public byte OffloadKqv;
        public byte NoPerf;
        public byte OpOffload;
        public byte SwaFull;
        public byte KvUnified;
        public IntPtr Samplers;
        public nuint SamplerCount;
        public IntPtr ContextOther;
    }

    public enum LogLevel
    {
        None = 0,
        Debug = 1,
        Info = 2,
        Warn = 3,
        Error = 4,
        Continue = 5,
    }

    [LibraryImport(Ggml, EntryPoint = "ggml_backend_load_all_from_path", StringMarshalling = StringMarshalling.Utf8)]
    public static partial void LoadBackendsFrom(string directory);

    [LibraryImport(Ggml, EntryPoint = "ggml_backend_load", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr LoadBackend(string path);

    [LibraryImport(Ggml, EntryPoint = "ggml_backend_dev_count")]
    public static partial nuint DeviceCount();

    [LibraryImport(Ggml, EntryPoint = "ggml_backend_dev_get")]
    public static partial IntPtr Device(nuint index);

    [LibraryImport(GgmlBase, EntryPoint = "ggml_backend_dev_get_props")]
    public static partial void DeviceProperties(IntPtr device, DeviceProps* properties);

    [LibraryImport(GgmlBase, EntryPoint = "ggml_backend_dev_memory")]
    public static partial void DeviceMemory(IntPtr device, nuint* free, nuint* total);

    /// <summary>The first device of <paramref name="kind"/> the loaded backends offer; zero where none does.</summary>
    [LibraryImport(Ggml, EntryPoint = "ggml_backend_dev_by_type")]
    public static partial IntPtr DeviceByType(DeviceKind kind);

    /// <summary>The buffer type a device keeps tensors in.</summary>
    [LibraryImport(GgmlBase, EntryPoint = "ggml_backend_dev_buffer_type")]
    public static partial IntPtr DeviceBufferType(IntPtr device);

    /// <summary><c>llama_model_tensor_buft_override</c>: the tensors whose names match <see cref="Pattern"/>, a regular expression, kept in
    /// <see cref="BufferType"/> wherever their layer runs. An array of them ends with one whose pattern is null.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TensorBufferTypeOverride
    {
        public IntPtr Pattern;
        public IntPtr BufferType;
    }

    /// <summary><c>ggml_backend_dev_props</c>: what a device is, and its memory as it stands.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceProps
    {
        public IntPtr Name;
        public IntPtr Description;
        public nuint MemoryFree;
        public nuint MemoryTotal;
        public DeviceKind Kind;
        /// <summary>The PCI bus id, lower case <c>domain:bus:device.function</c>; null when unknown.</summary>
        public IntPtr BusId;
        public byte Async;
        public byte HostBuffer;
        public byte BufferFromHostPointer;
        public byte Events;
        public byte MmapSupport;
    }

    /// <summary><c>ggml_backend_dev_type</c>.</summary>
    public enum DeviceKind
    {
        Cpu = 0,
        Gpu = 1,
        IntegratedGpu = 2,
        Accelerator = 3,
        Meta = 4,
    }

    [LibraryImport(Llama, EntryPoint = "llama_backend_init")]
    public static partial void BackendInit();

    [LibraryImport(Llama, EntryPoint = "llama_backend_free")]
    public static partial void BackendFree();

    [LibraryImport(Llama, EntryPoint = "llama_log_set")]
    public static partial void LogSet(delegate* unmanaged[Cdecl]<LogLevel, byte*, void*, void> callback, void* userData);

    /// <summary>Sets what ggml calls with its message when it aborts — a CUDA error, a failed assertion — before
    /// <c>abort()</c> ends the process; set, it replaces ggml's own write of the message to the error output. Returns the
    /// callback it replaces.</summary>
    [LibraryImport(GgmlBase, EntryPoint = "ggml_set_abort_callback")]
    public static partial delegate* unmanaged[Cdecl]<byte*, void> SetAbortCallback(delegate* unmanaged[Cdecl]<byte*, void> callback);

    [LibraryImport(Llama, EntryPoint = "llama_model_default_params")]
    public static partial ModelParams ModelDefaults();

    [LibraryImport(Llama, EntryPoint = "llama_context_default_params")]
    public static partial ContextParams ContextDefaults();

    [LibraryImport(Llama, EntryPoint = "llama_model_load_from_file", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr ModelLoad(string path, ModelParams parameters);

    /// <summary>Loads a model from its files in the order given: its GGUF's shards, then any part loaded with it — a drafting head.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_model_load_from_splits", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr ModelLoadFiles(string[] paths, nuint count, ModelParams parameters);

    [LibraryImport(Llama, EntryPoint = "llama_model_free")]
    public static partial void ModelFree(IntPtr model);

    [LibraryImport(Llama, EntryPoint = "llama_model_chat_template")]
    public static partial byte* ModelChatTemplate(IntPtr model, byte* name);

    [LibraryImport(Llama, EntryPoint = "llama_model_get_vocab")]
    public static partial IntPtr ModelVocab(IntPtr model);

    [LibraryImport(Llama, EntryPoint = "llama_model_n_ctx_train")]
    public static partial int ModelTrainedContext(IntPtr model);

    /// <summary>The width of the model's hidden state: what each token's row of it holds.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_model_n_embd")]
    public static partial int ModelWidth(IntPtr model);

    [LibraryImport(Llama, EntryPoint = "llama_init_from_model")]
    public static partial IntPtr ContextInit(IntPtr model, ContextParams parameters);

    [LibraryImport(Llama, EntryPoint = "llama_free")]
    public static partial void ContextFree(IntPtr context);

    [LibraryImport(Llama, EntryPoint = "llama_n_ctx")]
    public static partial uint ContextSize(IntPtr context);

    [LibraryImport(Llama, EntryPoint = "llama_get_memory")]
    public static partial IntPtr ContextMemory(IntPtr context);

    [LibraryImport(Llama, EntryPoint = "llama_memory_seq_rm")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool MemoryRemove(IntPtr memory, int sequence, int from, int to);

    [LibraryImport(Llama, EntryPoint = "llama_memory_seq_pos_max")]
    public static partial int MemoryLastPosition(IntPtr memory, int sequence);

    /// <summary>Has sequence <paramref name="to"/> hold what <paramref name="from"/> holds at positions from <paramref name="first"/>
    /// up to <paramref name="past"/> — the same cells, where the cache is unified, not a copy of them.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_memory_seq_cp")]
    public static partial void MemoryShare(IntPtr memory, int from, int to, int first, int past);

    /// <summary>Forgets everything the context has read, every sequence — a recurrent model's state with it.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_memory_clear")]
    public static partial void MemoryClear(IntPtr memory, [MarshalAs(UnmanagedType.U1)] bool data);

    [LibraryImport(Llama, EntryPoint = "llama_model_is_recurrent")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool ModelIsRecurrent(IntPtr model);

    [LibraryImport(Llama, EntryPoint = "llama_model_is_hybrid")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool ModelIsHybrid(IntPtr model);

    /// <summary>How many tokens back the model's sliding-window layers read; 0 where it has none.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_model_n_swa")]
    public static partial int ModelSlidingWindow(IntPtr model);

    /// <summary><c>LLAMA_STATE_SEQ_FLAGS_PARTIAL_ONLY</c>: a sequence's state but for what its cells' positions say — a recurrent
    /// layer's state, a sliding window's cells.</summary>
    public const uint StatePartialOnly = 1;

    [LibraryImport(Llama, EntryPoint = "llama_state_seq_get_size_ext")]
    public static partial nuint StateSize(IntPtr context, int sequence, uint flags);

    [LibraryImport(Llama, EntryPoint = "llama_state_seq_get_data_ext")]
    public static partial nuint StateGet(IntPtr context, byte* destination, nuint size, int sequence, uint flags);

    [LibraryImport(Llama, EntryPoint = "llama_state_seq_set_data_ext")]
    public static partial nuint StateSet(IntPtr context, byte* source, nuint size, int sequence, uint flags);

    [LibraryImport(Llama, EntryPoint = "llama_vocab_n_tokens")]
    public static partial int VocabSize(IntPtr vocab);

    [LibraryImport(Llama, EntryPoint = "llama_vocab_bos")]
    public static partial int VocabBos(IntPtr vocab);

    [LibraryImport(Llama, EntryPoint = "llama_vocab_eos")]
    public static partial int VocabEos(IntPtr vocab);

    [LibraryImport(Llama, EntryPoint = "llama_vocab_is_eog")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool VocabIsEndOfGeneration(IntPtr vocab, int token);

    [LibraryImport(Llama, EntryPoint = "llama_tokenize")]
    public static partial int Tokenize(IntPtr vocab, byte* text, int length, int* tokens, int maxTokens,
                                       [MarshalAs(UnmanagedType.U1)] bool addSpecial, [MarshalAs(UnmanagedType.U1)] bool parseSpecial);

    [LibraryImport(Llama, EntryPoint = "llama_token_to_piece")]
    public static partial int TokenToPiece(IntPtr vocab, int token, byte* buffer, int length, int leftStrip,
                                           [MarshalAs(UnmanagedType.U1)] bool special);

    /// <summary><c>llama_process_type</c>: what a read of a batch does with it.</summary>
    public enum ProcessType
    {
        Encode = 0,
        Decode = 1,
    }

    /// <summary><c>llama_batch_ext_init</c>: a batch for <paramref name="context"/>, holding as many tokens as it reads at once.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_init")]
    public static partial IntPtr BatchInit(IntPtr context);

    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_free")]
    public static partial void BatchFree(IntPtr batch);

    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_clear")]
    public static partial void BatchClear(IntPtr batch);

    /// <summary>Adds a token to <paramref name="sequence"/>, its position not yet set: its index in the batch; -1 where the batch is
    /// full, -2 where the token is not the vocabulary's, -3 where the sequence is not the context's.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_add_token")]
    public static partial int BatchAdd(IntPtr batch, int sequence, int token);

    /// <summary>Sets the position of the batch's <paramref name="index"/>-th token — one, for a token.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_set_pos")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool BatchSetPosition(IntPtr batch, int index, int* position);

    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_set_output_logits")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool BatchSetOutputScores(IntPtr batch, int index, [MarshalAs(UnmanagedType.U1)] bool value);

    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_set_output_embd")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool BatchSetOutputHiddenState(IntPtr batch, int index, [MarshalAs(UnmanagedType.U1)] bool value);

    /// <summary>Reads <paramref name="batch"/> into <paramref name="context"/>: 0 read, 1 no room left, 2 stopped, any other failed.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_process")]
    public static partial int Process(IntPtr context, ProcessType type, IntPtr batch);

    /// <summary><c>LLAMA_CONTEXT_TYPE_MTP</c>: a context that runs a model's multi-token prediction layers — a drafting head.</summary>
    public const int DraftingContext = 1;

    /// <summary><c>llama_embd</c>: rows of floats handed to a batch — here a token's state, the main model's hidden state before it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Embedding
    {
        public float* Data;
        public nuint Rows;
        public nuint Width;
    }

    /// <summary>The width of the hidden state a model's last layer hands a drafting head.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_model_n_embd_out")]
    public static partial int ModelOutputWidth(IntPtr model);

    /// <summary>Whether a context's reads keep each token's hidden state for a drafting head (h_nextn): every token's, or where
    /// <paramref name="masked"/>, only those whose scores are kept.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_set_embeddings_nextn")]
    public static partial void KeepDraftingStates(IntPtr context, [MarshalAs(UnmanagedType.U1)] bool value, [MarshalAs(UnmanagedType.U1)] bool masked);

    /// <summary>The hidden state the last read kept for a drafting head at its <paramref name="index"/>-th token, -1 the last; null for none.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_get_embeddings_nextn_ith")]
    public static partial float* DraftingState(IntPtr context, int index);

    /// <summary>Hands the batch's <paramref name="index"/>-th token <paramref name="state"/>, copied — what a drafting head reads with it.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_batch_ext_set_embd_state")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool BatchSetState(IntPtr batch, int index, Embedding state);

    [LibraryImport(Llama, EntryPoint = "llama_sampler_init_greedy")]
    public static partial IntPtr SamplerGreedy();

    [LibraryImport(Llama, EntryPoint = "llama_sampler_sample")]
    public static partial int SamplerSample(IntPtr sampler, IntPtr context, int index);

    /// <summary>The scores the last read left for its <paramref name="index"/>-th output, -1 the last: one per token of
    /// the vocabulary, written in place to steer the sample that follows.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_get_logits_ith")]
    public static partial float* Logits(IntPtr context, int index);

    /// <summary>The last hidden state the last read left for its <paramref name="index"/>-th output, in a context that
    /// keeps them (<see cref="ContextParams.Embeddings"/>, no pooling): <see cref="ModelWidth"/> values; null for no such
    /// output.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_get_embeddings_ith")]
    public static partial float* HiddenState(IntPtr context, int index);

    /// <summary><c>LLAMA_POOLING_TYPE_NONE</c>: a context that keeps hidden states keeps every token's.</summary>
    public const int NoPooling = 0;

    /// <summary>llama.cpp's <c>llama_sampler_chain_params</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SamplerChainParams
    {
        public byte NoPerf;
    }

    [LibraryImport(Llama, EntryPoint = "llama_sampler_chain_default_params")]
    public static partial SamplerChainParams SamplerChainDefaults();

    [LibraryImport(Llama, EntryPoint = "llama_sampler_chain_init")]
    public static partial IntPtr SamplerChain(SamplerChainParams parameters);

    /// <summary>Adds <paramref name="sampler"/> to the end of <paramref name="chain"/>, which owns it from then on.</summary>
    [LibraryImport(Llama, EntryPoint = "llama_sampler_chain_add")]
    public static partial void SamplerChainAdd(IntPtr chain, IntPtr sampler);

    [LibraryImport(Llama, EntryPoint = "llama_sampler_init_top_k")]
    public static partial IntPtr SamplerTopK(int k);

    [LibraryImport(Llama, EntryPoint = "llama_sampler_init_top_p")]
    public static partial IntPtr SamplerTopP(float p, nuint minKeep);

    [LibraryImport(Llama, EntryPoint = "llama_sampler_init_temp")]
    public static partial IntPtr SamplerTemperature(float temperature);

    [LibraryImport(Llama, EntryPoint = "llama_sampler_init_dist")]
    public static partial IntPtr SamplerDistribution(uint seed);

    [LibraryImport(Llama, EntryPoint = "llama_sampler_init_penalties")]
    public static partial IntPtr SamplerPenalties(int lastN, float repeat, float frequency, float presence);

    /// <summary>The seed llama.cpp takes to mean "a different one each time".</summary>
    public const uint DefaultSeed = 0xFFFFFFFF;

    [LibraryImport(Llama, EntryPoint = "llama_sampler_free")]
    public static partial void SamplerFree(IntPtr sampler);
}
