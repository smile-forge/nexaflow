using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Nexaflow.AiHost.Llama;

/// <summary>
/// The pages of a model's tensors read from disk on demand (<see cref="LlamaFiles.ReadsOnDemand"/>), kept out of the host's working
/// set. llama.cpp reads their rows through its mapping of the model's files; each page it touches is taken out of the working set
/// again — every second, and at once when Windows says memory is low — so it waits on the standby list. There it is read again from
/// memory while memory is spare, for the cost of a soft fault, and is among the first pages Windows hands to another program when it
/// is not: the table is never why another program pages. While any model keeps such pages the host's memory priority is below
/// normal, so what it has cached gives way before what the user's programs have.
/// </summary>
internal sealed unsafe partial class OnDemandPages : IDisposable
{
    private static readonly TimeSpan TrimEvery = TimeSpan.FromSeconds(1);
    private static readonly Lock Gate = new();
    private static readonly List<OnDemandPages> Kept = [];
    private static Timer? _trimming;
    private static LowMemorySignal? _lowMemory;
    private static RegisteredWaitHandle? _lowMemoryWait;
    private static uint? _priorityBefore;

    private readonly (IntPtr Start, nuint Length)[] _ranges;

    private OnDemandPages((IntPtr Start, nuint Length)[] ranges)
    {
        _ranges = ranges;
        Bytes = ranges.Sum(r => (long)r.Length);
    }

    /// <summary>What the kept tensors span in the mapping, cached or not.</summary>
    public long Bytes { get; }

    /// <summary>
    /// Keeps the pages of the tensors of <paramref name="files"/> whose names match <paramref name="pattern"/> out of the host's working
    /// set until disposed; null where llama.cpp read none of them through a mapping — they are then in memory, read whole, and the
    /// host's log says so.
    /// </summary>
    /// <exception cref="InvalidDataException">A file's GGUF header does not read.</exception>
    public static OnDemandPages? Keep(LlamaFiles files, string pattern)
    {
        var named = new Regex(pattern, RegexOptions.ECMAScript | RegexOptions.CultureInvariant);
        var ranges = new List<(IntPtr, nuint)>();
        foreach (var path in files.Paths)
        {
            var tensors = GgufTensorRanges.Read(path).Where(t => named.IsMatch(t.Name)).ToList();
            if (tensors.Count == 0) continue;
            if (MappedFileView.Find(path) is not { } view)
            {
                LlamaBackends.Note($"llama.cpp read {string.Join(", ", tensors.Select(t => t.Name))} of {Path.GetFileName(path)} whole, not from a mapping: they are in memory");
                continue;
            }
            foreach (var tensor in tensors)
                if (tensor.Offset + tensor.Length <= view.Length)
                    ranges.Add((view.Start + (nint)tensor.Offset, (nuint)tensor.Length));
        }
        if (ranges.Count == 0) return null;

        var pages = new OnDemandPages([.. ranges]);
        lock (Gate)
        {
            if (Kept.Count == 0) Start();
            Kept.Add(pages);
        }
        LlamaBackends.Note($"{pages.Bytes >> 20} MiB of {Path.GetFileName(files.First)} read from disk on demand, kept on the standby list");
        return pages;
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (!Kept.Remove(this) || Kept.Count > 0) return;
            Stop();
        }
    }

    /// <summary>Takes every kept page out of the working set: a page not locked leaves it, and waits on the standby list.</summary>
    private void Trim()
    {
        foreach (var (start, length) in _ranges) VirtualUnlock(start, length);
    }

    internal static void TrimAll()
    {
        OnDemandPages[] kept;
        lock (Gate) kept = [.. Kept];
        foreach (var pages in kept) pages.Trim();
    }

    /// <summary>The first model keeping such pages: trimming starts, the low-memory signal is listened for, and the host's memory priority
    /// drops below normal. Called under the gate.</summary>
    private static void Start()
    {
        var info = new MemoryPriorityInformation();
        if (GetProcessInformation(CurrentProcess, ProcessMemoryPriority, &info, (uint)sizeof(MemoryPriorityInformation)))
        {
            _priorityBefore = info.MemoryPriority;
            info.MemoryPriority = MemoryPriorityBelowNormal;
            SetProcessInformation(CurrentProcess, ProcessMemoryPriority, &info, (uint)sizeof(MemoryPriorityInformation));
        }
        IntPtr signal = CreateMemoryResourceNotification(LowMemoryResourceNotification);
        if (signal != IntPtr.Zero) _lowMemory = new LowMemorySignal(signal);
        _trimming = new Timer(_ => { TrimAll(); ListenForLowMemory(); }, null, TrimEvery, TrimEvery);
        ListenForLowMemory();
    }

    /// <summary>The last model keeping such pages gone: trimming stops and the host's memory priority is what it was. Called under the gate.</summary>
    private static void Stop()
    {
        _trimming?.Dispose();
        _trimming = null;
        _lowMemoryWait?.Unregister(null);
        _lowMemoryWait = null;
        _lowMemory?.Dispose();
        _lowMemory = null;
        if (_priorityBefore is { } before)
        {
            var info = new MemoryPriorityInformation { MemoryPriority = before };
            SetProcessInformation(CurrentProcess, ProcessMemoryPriority, &info, (uint)sizeof(MemoryPriorityInformation));
            _priorityBefore = null;
        }
    }

    /// <summary>Trims at once when Windows signals that memory is low. The signal stays set while it is, so each wait is for one
    /// signal, and the next is listened for at the next trim.</summary>
    private static void ListenForLowMemory()
    {
        lock (Gate)
        {
            if (_lowMemory is null || _lowMemoryWait is not null) return;
            _lowMemoryWait = ThreadPool.RegisterWaitForSingleObject(_lowMemory, (_, _) =>
            {
                TrimAll();
                lock (Gate)
                {
                    _lowMemoryWait?.Unregister(null);
                    _lowMemoryWait = null;
                }
            }, null, Timeout.Infinite, executeOnlyOnce: true);
        }
    }

    private sealed class LowMemorySignal : WaitHandle
    {
        public LowMemorySignal(IntPtr handle) => SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }

    private static readonly IntPtr CurrentProcess = -1;
    private const int ProcessMemoryPriority = 0;
    private const uint MemoryPriorityBelowNormal = 4;
    private const int LowMemoryResourceNotification = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryPriorityInformation
    {
        public uint MemoryPriority;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool VirtualUnlock(IntPtr address, nuint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateMemoryResourceNotification(int type);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessInformation(IntPtr process, int informationClass, void* information, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessInformation(IntPtr process, int informationClass, void* information, uint size);
}

/// <summary>A view of a file mapped into the host's address space: where it starts, and how long it is.</summary>
internal readonly unsafe partial record struct MappedFileView(IntPtr Start, long Length)
{
    /// <summary>The view of <paramref name="path"/> llama.cpp mapped — the whole file, from its first byte — found by asking Windows which
    /// file each mapped region of the address space shows, and comparing that file with this one by what it is, not by a name: a file
    /// with several names (hard links) is shown under any of them. Null where no region shows it.</summary>
    public static MappedFileView? Find(string path)
    {
        var file = IdentityOf(path);
        var names = stackalloc char[1024];
        var region = new MemoryBasicInformation();
        IntPtr? start = null;
        long length = 0;
        for (IntPtr at = 0; VirtualQuery(at, &region, (nuint)sizeof(MemoryBasicInformation)) != 0; at = region.BaseAddress + (nint)region.RegionSize)
        {
            if (start is { } found)
            {
                if (region.AllocationBase != found) break;
                length += (long)region.RegionSize;
                continue;
            }
            if (region.Type != MemMapped || region.BaseAddress != region.AllocationBase) continue;
            uint written = GetMappedFileName(-1, region.BaseAddress, names, 1024);
            if (written > 0 && IdentityOf(@"\\?\GLOBALROOT" + new string(names, 0, (int)written), quiet: true) == file)
            {
                start = region.BaseAddress;
                length = (long)region.RegionSize;
            }
        }
        return start is { } view ? new MappedFileView(view, length) : null;
    }

    /// <summary>What a file is, whatever it is named: its volume's serial number and its index on that volume; null, where
    /// <paramref name="quiet"/>, for a file that cannot be opened.</summary>
    private static (uint Volume, ulong Index)? IdentityOf(string path, bool quiet = false)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var info = new FileInformation();
            return GetFileInformationByHandle(handle, &info)
                ? (info.VolumeSerialNumber, (ulong)info.FileIndexHigh << 32 | info.FileIndexLow)
                : throw new IOException($"Windows says nothing of {path}.", Marshal.GetLastPInvokeError());
        }
        catch (Exception ex) when (quiet && ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private const uint MemMapped = 0x40000;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    /// <summary><c>BY_HANDLE_FILE_INFORMATION</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nuint VirtualQuery(IntPtr address, MemoryBasicInformation* information, nuint length);

    [LibraryImport("kernel32.dll", EntryPoint = "K32GetMappedFileNameW")]
    private static partial uint GetMappedFileName(IntPtr process, IntPtr address, char* name, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, FileInformation* information);
}
