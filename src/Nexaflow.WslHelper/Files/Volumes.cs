using System.Runtime.InteropServices;
using System.Text;
using Nexaflow.WslHelper.Native;

namespace Nexaflow.WslHelper.Files;

/// <summary>
/// The volume a path is on, as <c>df</c> reads it: its size and free room from <c>statvfs</c>, and its file system's name from the
/// mount table — the mount deepest above the path, and of mounts stacked on one folder the last, which is the one seen there.
/// </summary>
internal static unsafe class Volumes
{
    private const string MountTable = "/proc/self/mounts";

    public static (string FileSystem, long TotalBytes, long FreeBytes) Of(string path)
    {
        VolumeStatistics statistics;
        if (Libc.StatVfs(path, &statistics) != 0) throw HelperFailure.FromErrno(Marshal.GetLastPInvokeError(), path);
        long unit = (long)statistics.FragmentSize;
        return (FileSystemOf(path), (long)statistics.Blocks * unit, (long)statistics.FreeBlocks * unit);
    }

    /// <summary>The name the mount table gives the file system <paramref name="path"/> is on, or empty where it names none.</summary>
    private static string FileSystemOf(string path)
    {
        string fileSystem = string.Empty;
        int deepest = -1;
        foreach (string line in File.ReadLines(MountTable))
        {
            // Device, folder, type, options, dump, pass; a space, tab, newline or backslash in the folder is written \ooo.
            string[] fields = line.Split(' ');
            if (fields.Length < 3) continue;
            string folder = Unescaped(fields[1]);
            if (!Holds(folder, path) || folder.Length < deepest) continue;
            deepest    = folder.Length;
            fileSystem = fields[2];
        }
        return fileSystem;
    }

    private static bool Holds(string folder, string path)
        => folder == "/" || path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal);

    private static string Unescaped(string field)
    {
        if (!field.Contains('\\')) return field;
        var text = new StringBuilder(field.Length);
        for (int i = 0; i < field.Length; i++)
        {
            if (field[i] == '\\' && i + 3 < field.Length && IsOctal(field[i + 1]) && IsOctal(field[i + 2]) && IsOctal(field[i + 3]))
            {
                text.Append((char)(((field[i + 1] - '0') << 6) | ((field[i + 2] - '0') << 3) | (field[i + 3] - '0')));
                i += 3;
            }
            else text.Append(field[i]);
        }
        return text.ToString();
    }

    private static bool IsOctal(char c) => c is >= '0' and <= '7';
}
