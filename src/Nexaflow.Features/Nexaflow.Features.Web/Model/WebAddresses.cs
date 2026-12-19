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
    /// The address the browser goes to for <paramref name="path"/>: a web address — or <c>about:blank</c>, which a page writes itself — as it is, the address an Internet Shortcut
    /// (<c>.url</c>) points at — <see cref="Blank"/> when it names none — or an HTML file's, copied out to this disk first when it
    /// is inside an archive or a disk image, which no browser can read.
    /// </summary>
    public static async Task<Uri> ResolveAsync(string path, IVirtualFileSystem files)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var given) && (IsWeb(given) || IsAbout(given))) return given;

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

    /// <summary>
    /// Where what was typed in a Web tab's address bar goes: an address as it is — <c>https://…</c>, <c>file:///…</c>, a path on this PC,
    /// <c>about:blank</c>; one that reads as a host and nothing more, with its scheme put in front — <c>https://</c> for <c>bbc.co.uk</c> or
    /// <c>example.com/news</c>, <c>http://</c> for <c>localhost</c> and an IP address, which seldom serve https; and anything else — words,
    /// and whatever starts with <c>?</c> — searched for with <paramref name="config"/>'s search. Null when nothing was typed.
    /// </summary>
    public static AddressBarDestination? FromAddressBar(string typed, WebConfig config)
    {
        var text = typed.Trim();
        if (text.Length == 0) return null;

        if (text[0] == '?')
        {
            var terms = text[1..].Trim();
            return terms.Length == 0 ? null : new AddressBarDestination(config.SearchAddressFor(terms), IsSearch: true);
        }

        if (Uri.TryCreate(text, UriKind.Absolute, out var given) && (IsWeb(given) || given.IsFile || IsAbout(given)))
            return new AddressBarDestination(given, IsSearch: false);

        return AsHost(text) is { } host
            ? new AddressBarDestination(host, IsSearch: false)
            : new AddressBarDestination(config.SearchAddressFor(text), IsSearch: true);
    }

    /// <summary>
    /// <paramref name="text"/> as an address with its scheme left off — a host, perhaps a port, then perhaps a path — or null when it reads
    /// as words: a space in it, a name with no dot, a last label that is not a top-level domain's shape, or someone's email address.
    /// </summary>
    private static Uri? AsHost(string text)
    {
        if (text.Any(char.IsWhiteSpace)) return null;

        var end       = text.IndexOfAny(['/', '?', '#']);
        var authority = end < 0 ? text : text[..end];
        if (authority.Length == 0 || authority.Contains('@')) return null;

        var host  = authority;
        var colon = host.LastIndexOf(':');
        if (colon >= 0 && !host.EndsWith(']'))
        {
            if (!int.TryParse(host[(colon + 1)..], System.Globalization.NumberStyles.None, null, out var port) || port is < 1 or > 65535)
                return null;
            host = host[..colon];
        }

        var local = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IsIpAddress(host);
        if (!local && !IsDomainName(host)) return null;

        return Uri.TryCreate((local ? "http://" : "https://") + text, UriKind.Absolute, out var address) && address.Host.Length > 0
            ? address
            : null;
    }

    /// <summary>An IPv4 address written in full, or an IPv6 one in brackets — not a bare number, which <see cref="System.Net.IPAddress"/> would also take.</summary>
    private static bool IsIpAddress(string host)
        => host.StartsWith('[') && host.EndsWith(']')
            ? System.Net.IPAddress.TryParse(host[1..^1], out var six) && six.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            : host.Count(c => c == '.') == 3 && System.Net.IPAddress.TryParse(host, out var four)
              && four.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;

    /// <summary>Two or more labels of letters, digits and inner hyphens, the last all letters (or punycode) — the shape of a domain name.</summary>
    private static bool IsDomainName(string host)
    {
        var labels = host.Split('.');
        if (labels.Length < 2) return false;

        var last = labels[^1];
        if (!(last.Length >= 2 && last.All(char.IsLetter)) && !last.StartsWith("xn--", StringComparison.OrdinalIgnoreCase)) return false;

        return labels.All(label => label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-'
                                   && label.All(c => char.IsLetterOrDigit(c) || c == '-'));
    }

    /// <summary>Only web and file addresses are handed to the default browser — never another scheme a shortcut may carry.</summary>
    public static bool CanHandOver(Uri address) => IsWeb(address) || address.IsFile;

    private static bool IsWeb(Uri address) => address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps;

    /// <summary><c>about:blank</c> and its kind: the browser's own empty page, which a page opening a window may write itself.</summary>
    private static bool IsAbout(Uri address) => address.Scheme == "about";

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
