using Nexaflow.IO.Common;

namespace Nexaflow.Features.Web.Model;

/// <summary>
/// The addresses a Web tab deals in: what a tab is opened on — a web address, an HTML file, or an Internet Shortcut pointing at
/// one — worked out to the address its browser goes to; an address typed on its own, told apart from words; and which addresses
/// may be handed to the default browser.
/// </summary>
public static class WebAddresses
{
    /// <summary>Where a tab goes that has nothing to show.</summary>
    public static readonly Uri Blank = new("about:blank");

    /// <summary>
    /// The address the browser goes to for <paramref name="path"/>: a web address as it is, the address an Internet Shortcut
    /// (<c>.url</c>) points at — <see cref="Blank"/> when it names none — or an HTML file's, copied out to this disk first when it
    /// is inside an archive or a disk image, which no browser can read.
    /// </summary>
    public static async Task<Uri> ResolveAsync(string path, IVirtualFileSystem files)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var given) && IsWeb(given)) return given;

        return Path.GetExtension(path).Equals(".url", StringComparison.OrdinalIgnoreCase)
            ? await ShortcutTargetAsync(path, files) ?? Blank
            : new Uri(await OnThisDiskAsync(path, files));
    }

    /// <summary>
    /// <paramref name="text"/> as the web address it is, when it is one and nothing more: <c>http://…</c> or <c>https://…</c> with a
    /// host, alone. Null for anything else — <c>www.example.com</c> and <c>example.com</c> included, which read as well as words do,
    /// and anything with a space in it.
    /// </summary>
    public static Uri? FromTyped(string text)
    {
        var typed = text.Trim();
        if (typed.Length == 0 || typed.Any(char.IsWhiteSpace)) return null;
        if (!typed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !typed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;

        return Uri.TryCreate(typed, UriKind.Absolute, out var address) && IsWeb(address) && address.Host.Length > 0 ? address : null;
    }

    /// <summary>Only web and file addresses are handed to the default browser — never another scheme a shortcut may carry.</summary>
    public static bool CanHandOver(Uri address) => IsWeb(address) || address.IsFile;

    private static bool IsWeb(Uri address) => address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps;

    private static async Task<Uri?> ShortcutTargetAsync(string path, IVirtualFileSystem files)
    {
        try
        {
            using var reader = new StringReader(await files.ReadAllTextAsync(path));
            for (var line = reader.ReadLine(); line is not null; line = reader.ReadLine())
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)
                    && Uri.TryCreate(line[4..].Trim(), UriKind.Absolute, out var target))
                    return target;
        }
        catch (Exception)
        {
            // A shortcut that cannot be read — gone, refused, on a location that went away — points nowhere.
        }
        return null;
    }

    /// <summary>A path a browser can open: a file inside an archive or a disk image copied out, any other file as it is.</summary>
    private static async Task<string> OnThisDiskAsync(string path, IVirtualFileSystem files)
    {
        try { return await files.MaterializeFileAsync(path); }
        catch (Exception) { return path; }
    }
}
