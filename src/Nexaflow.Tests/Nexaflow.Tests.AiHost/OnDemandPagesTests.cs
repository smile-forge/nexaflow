using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Nexaflow.AiHost.Catalog;
using Nexaflow.AiHost.Llama;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.AiHost;

/// <summary>
/// A tensor read from disk on demand, found and kept out of the host's working set: its bytes found in its GGUF from the header alone,
/// the file's mapping found in the host's address space, and its pages, once touched, left on the standby list.
/// </summary>
[TestClass]
[CoversNode("ai-host")]
public class OnDemandPagesTests
{
    private const int Alignment = 64;

    /// <summary>A GGUF of three tensors — a table of <paramref name="tableBytes"/> between two small ones — with metadata a reader must
    /// step over: a string, an array of strings and its alignment.</summary>
    private static string Gguf(long tableBytes)
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("nexaflow-gguf-").FullName, "model.gguf");
        using var file = File.Create(path);
        using var w = new BinaryWriter(file, Encoding.UTF8);
        void Str(string s) { var b = Encoding.UTF8.GetBytes(s); w.Write((ulong)b.Length); w.Write(b); }
        w.Write(0x46554747u); w.Write(3u); w.Write(3ul); w.Write(3ul);
        Str("general.name"); w.Write(8u); Str("test");
        Str("tokenizer.ggml.tokens"); w.Write(9u); w.Write(8u); w.Write(3ul); Str("a"); Str("bb"); Str("ccc");
        Str("general.alignment"); w.Write(4u); w.Write((uint)Alignment);
        (string Name, ulong Offset)[] tensors = [("token_embd.weight", 0), ("per_layer_token_embd.weight", 128), ("output.weight", 128 + (ulong)tableBytes)];
        foreach (var (name, offset) in tensors)
        {
            Str(name); w.Write(2u); w.Write(4ul); w.Write(4ul); w.Write(0u); w.Write(offset);
        }
        w.Flush();
        long data = (file.Position + Alignment - 1) / Alignment * Alignment;
        file.SetLength(data + 128 + tableBytes + 256);
        return path;
    }

    [TestMethod]
    public void AGgufsTensors_AreFoundWhereTheirBytesLie_FromItsHeaderAlone()
    {
        var path = Gguf(tableBytes: 1 << 20);
        var ranges = GgufTensorRanges.Read(path);
        long data = new FileInfo(path).Length - (128 + (1 << 20) + 256);

        Assert.AreEqual(0, data % Alignment, "the data starts on the alignment the header gives");
        CollectionAssert.AreEqual(new[]
        {
            new TensorRange("token_embd.weight", data, 128),
            new TensorRange("per_layer_token_embd.weight", data + 128, 1 << 20),
            new TensorRange("output.weight", data + 128 + (1 << 20), 256),
        }, ranges.ToArray());
    }

    [TestMethod]
    public void AFileThatIsNotAGguf_IsRefused()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("nexaflow-gguf-").FullName, "not.gguf");
        File.WriteAllBytes(path, new byte[64]);
        Assert.ThrowsExactly<InvalidDataException>(() => GgufTensorRanges.Read(path));
    }

    [TestMethod]
    public void AFilesMappedView_IsFound_WhereItWasMapped_TheWholeFile()
    {
        var path = Gguf(tableBytes: 1 << 20);
        using var mapping = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        using var view = mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        IntPtr start = view.SafeMemoryMappedViewHandle.DangerousGetHandle();
        var found = MappedFileView.Find(path);
        Assert.IsNotNull(found, "the view is found by the file it shows");
        Assert.AreEqual(start, found.Value.Start);
        Assert.IsTrue(found.Value.Length >= new FileInfo(path).Length, "it spans the whole file");
        Assert.IsNull(MappedFileView.Find(Gguf(tableBytes: 4096)), "a file nothing mapped has no view");
    }

    /// <summary>The table's pages, read through the mapping as llama.cpp reads them, are in the working set until the next trim, and out of
    /// it after: the rest of the file, never kept, is left as it was.</summary>
    [TestMethod]
    public void ATablesPagesRead_LeaveTheWorkingSet_AtTheNextTrim()
    {
        const long table = 16L << 20;
        var path = Gguf(table);
        var range = GgufTensorRanges.Read(path).Single(t => t.Name == "per_layer_token_embd.weight");
        using var mapping = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        using var view = mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        IntPtr first = view.SafeMemoryMappedViewHandle.DangerousGetHandle() + (nint)range.Offset;
        long sum = 0;
        for (long at = 0; at < range.Length; at += Environment.SystemPageSize) sum += view.ReadByte(range.Offset + at);
        Assert.IsTrue(Resident(first, range.Length) > 0.9, "read, its pages are in the working set");

        using var pages = OnDemandPages.Keep(new LlamaFiles([path], LoadsDrafting: false, @"^per_layer_token_embd\.weight$"), @"^per_layer_token_embd\.weight$");
        Assert.IsNotNull(pages);
        Assert.AreEqual(range.Length, pages.Bytes);
        OnDemandPages.TrimAll();
        Assert.AreEqual(0, Resident(first, range.Length), $"trimmed, none is (read {sum})");
    }

    /// <summary>The share of the pages from <paramref name="start"/>, <paramref name="length"/> long, in the process's working set.</summary>
    private static double Resident(IntPtr start, long length)
    {
        int page = Environment.SystemPageSize;
        int count = (int)((length + page - 1) / page);
        var entries = new WorkingSetExEntry[count];
        for (int i = 0; i < count; i++) entries[i].Address = start + (nint)((long)i * page);
        Assert.IsTrue(QueryWorkingSetEx(-1, entries, (uint)(count * Marshal.SizeOf<WorkingSetExEntry>())));
        return entries.Count(e => (e.Attributes & 1) != 0) / (double)count;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WorkingSetExEntry
    {
        public IntPtr Address;
        public nuint Attributes;   // bit 0: valid — in the working set
    }

    [DllImport("kernel32.dll", EntryPoint = "K32QueryWorkingSetEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryWorkingSetEx(IntPtr process, [In, Out] WorkingSetExEntry[] entries, uint size);

    /// <summary>Qwen 4's n-gram table, loaded as the host loads it, is read through the mapping of its shard — never read whole into
    /// memory — and the rows a prompt reads wait on the standby list once trimmed.</summary>
    [TestMethod]
    [TestCategory("OwnedModel")]
    public void QwenFoursTable_IsReadThroughItsMapping_AndTheRowsAPromptReads_WaitOnTheStandbyList()
    {
        if (PackRuntime.Bind() is null || !TestStore.HoldsAll(HostCatalog.Find("qwen-4-35b-a3b")!.Files))
        {
            Assert.Inconclusive($"{TestStore.Missing()} Or it does not hold Qwen 4 35B A3B.");
            return;
        }
        var files = LlamaFiles.Of(TestStore.InProcessSpec("qwen-4-35b-a3b", "chat", 0));
        var (path, table) = files.Paths.SelectMany(p => GgufTensorRanges.Read(p).Where(t => t.Name == "per_layer_token_embd.weight").Select(t => (p, t))).Single();

        using var model = LlamaModel.Load(files, LlamaBackends.Gpus[0].Device);
        var view = MappedFileView.Find(path);
        Assert.IsNotNull(view, "the shard holding the table is mapped");
        IntPtr rows = view.Value.Start + (nint)table.Offset;
        double loaded = Resident(rows, table.Length);
        Assert.IsTrue(loaded < 0.01, $"the table, {table.Length >> 20} MiB, is not read in as it loads ({loaded:P1} of it resident)");

        using var context = new LlamaContext(model, 4096, 1);
        var tokens = model.Tokenize("The quick brown fox jumps over the lazy dog; le renard brun saute par-dessus le chien; der schnelle braune Fuchs.");
        context.Read([new SequenceRead(0, 0, tokens, Sample: true, Sampler: null)], new int[1]);
        OnDemandPages.TrimAll();

        Assert.AreEqual(0, Resident(rows, table.Length), "the rows it read are out of the working set");
    }
}
