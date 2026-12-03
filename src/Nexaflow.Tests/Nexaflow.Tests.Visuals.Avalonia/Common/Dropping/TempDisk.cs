using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// Files and folders on disk made for one test and gone after it, handed out as the platform's storage hands them — the only
/// way there is to come by one, since Avalonia's storage items are not for code outside it to make.
/// </summary>
internal sealed class TempDisk : IDisposable
{
    public string Root { get; } = TestTemp.CreateSubdirectory("drop-").FullName;

    /// <summary>A file named <paramref name="name"/>, holding <paramref name="content"/>; its full path.</summary>
    public string File(string name, string content = "x")
    {
        var path = Path.Combine(Root, name);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    /// <summary>A folder named <paramref name="name"/>; its full path.</summary>
    public string Folder(string name) => Directory.CreateDirectory(Path.Combine(Root, name)).FullName;

    /// <summary>What is at <paramref name="path"/>, as <paramref name="top"/>'s storage — on the headless platform, the disk — gives it.</summary>
    public static IStorageItem Item(TopLevel top, string path)
        => (IStorageItem?)top.StorageProvider.TryGetFolderFromPathAsync(path).GetAwaiter().GetResult()
           ?? top.StorageProvider.TryGetFileFromPathAsync(path).GetAwaiter().GetResult()
           ?? throw new FileNotFoundException("nothing on disk to hand out", path);

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
