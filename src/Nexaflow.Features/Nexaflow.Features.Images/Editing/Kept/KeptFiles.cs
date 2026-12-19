using System.IO;
using System.Security.Cryptography;
using System.Text;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Images.Editing.Kept;

/// <summary>
/// What a picture tool made for a photo, kept on disk so it is made once: each file found again by the photo's content
/// and a line saying what was made of it and by which models — after a restart too — and, past the budget, the least
/// recently used let go first.
/// </summary>
[LocalDiskOnly("what the picture tools made, kept in the app's cache; a photo is known by its content where it is a file on this disk, by where it is otherwise")]
public sealed class KeptFiles(string folder, long budgetBytes, string extension)
{
    public string Folder => folder;

    /// <summary>The app's cache folder for what is kept under <paramref name="name"/>.</summary>
    public static string CacheFolder(string name)
        => CacheLocation.Folder(name);

    /// <summary>
    /// Where what <paramref name="made"/> describes, made of <paramref name="photo"/>, is kept: by the photo's picture, so the same
    /// photo moved, or rated, titled or tagged in its metadata, keeps it, and a photo whose picture changed has it made afresh.
    /// </summary>
    public string PathOf(string photo, string made) => PathFor(Content(photo).Picture, made);

    /// <summary>
    /// What a photo is known by: its picture, where it is a file on this disk, by where it is otherwise; and, for what was kept
    /// before photos were known by their picture alone, its whole file as it was.
    /// </summary>
    private static (string Picture, string? File) Content(string photo)
    {
        if (!File.Exists(photo)) return ($"vfs:{photo}", null);   // a photo inside an archive: by where it is
        var print = SourceFingerprint.Of(photo);
        return ($"picture:{print.PictureHash}", $"{print.Length}:{print.ContentHash}");
    }

    private string PathFor(string content, string made)
    {
        var key = Encoding.UTF8.GetBytes($"{content}|{made}");
        return Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(key))[..32] + extension);
    }

    /// <summary>What is kept, if it is here — marked as just used. One kept when the photo was known by its whole file is found too,
    /// and moved to where it is known by its picture.</summary>
    public string? Find(string photo, string made)
    {
        var (picture, file) = Content(photo);
        var path = PathFor(picture, made);
        if (!File.Exists(path) && file is not null && PathFor(file, made) is var older && File.Exists(older))
        {
            try { File.Move(older, path, overwrite: false); }
            catch (IOException) { return Touched(older); }   // in use: found where it is, moved another time
        }
        return File.Exists(path) ? Touched(path) : null;
    }

    private static string Touched(string path)
    {
        Touch(path);
        return path;
    }

    /// <summary>Takes <paramref name="written"/> as what is kept at <paramref name="path"/>, letting the oldest go past the budget.</summary>
    public void Keep(string written, string path)
    {
        try { File.Move(written, path, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
        {
            // Another maker of the same file put it in place first, and it is being read: theirs is kept, the same file.
            try { File.Delete(written); } catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { /* swept by Prune */ }
        }
        Prune(path);
    }

    /// <summary>Where a file to be kept at <paramref name="path"/> is written first: its own to each writer, so two making the same file
    /// at once — two tabs on one picture — never write into each other's; <see cref="Keep"/> then puts it in place.</summary>
    public static string StagingFor(string path) => $"{path}.{Guid.NewGuid():N}.tmp";

    /// <summary>How long a staged file is left before it is taken for one a maker never finished — the app closed as it wrote.</summary>
    private static readonly TimeSpan Unfinished = TimeSpan.FromHours(1);

    /// <summary>Marks what is kept at <paramref name="path"/> as just used.</summary>
    public static void Touch(string path)
    {
        try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (IOException) { /* read-only or in use: it is still found */ }
    }

    /// <summary>Lets the least recently used go while they pass the budget, never <paramref name="keep"/>.</summary>
    private void Prune(string keep)
    {
        var kept = new DirectoryInfo(folder).GetFiles("*" + extension).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        long total = 0;
        foreach (var file in kept)
        {
            total += file.Length;
            if (total <= budgetBytes || string.Equals(file.FullName, Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
            try { file.Delete(); } catch (IOException) { /* in use by a viewer: next time */ }
        }
        foreach (var left in new DirectoryInfo(folder).GetFiles("*.tmp").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow - Unfinished))
            try { left.Delete(); } catch (IOException) { /* still being written after all: next time */ }
    }
}
