using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Compressed.ViewModels;

namespace Nexaflow.Features.Compressed.ClientTools;

/// <summary>
/// What the archive page's buttons do, for the assistant: extract, add a file, convert, recompress, sign and check the signature. Each
/// runs through the page's own view-model, so the page shows what happened as it does when the button is pressed. Encrypting and
/// decrypting are not here: they take a password, and a password is the person's to type.
/// </summary>
internal static class CompressedActionTools
{
    private const string NotLoaded = "No recognised archive is loaded.";

    public static IReadOnlyList<IClientTool> For(CompressedViewModel page) =>
    [
        new DelegateClientTool(
            "extract_archive",
            "Extract every entry of the archive into a folder, keeping the folders as they are in the archive. Files already there with "
          + "the same names are replaced. The folder is made if it is not there.",
            [new ClientToolParameter("destination", "The folder to extract into, as a full path.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                var destination = ToolArgs.Str(args, "destination", "folder", "path");
                if (string.IsNullOrWhiteSpace(destination)) return ToolResult.Error("No 'destination' folder provided.");
                if (!Path.IsPathFullyQualified(destination)) return ToolResult.Error($"'{destination}' is not a full path.");
                return await page.ExtractToAsync(destination)
                    ? ToolResult.Ok("extracted", page.StatusText)
                    : ToolResult.Error(page.StatusText);
            }),

        new DelegateClientTool(
            "add_to_archive",
            "Add a file from disk to the archive, under its own name, and read the archive again. Only archive formats that can be "
          + "added to accept one.",
            [new ClientToolParameter("path", "The file to add, as a full path.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                var source = ToolArgs.Str(args, "path", "file", "source");
                if (string.IsNullOrWhiteSpace(source)) return ToolResult.Error("No 'path' provided.");
                return await page.AddSourcesAsync([source])
                    ? ToolResult.Ok("added", page.StatusText)
                    : ToolResult.Error($"Nothing was added: there is no file '{source}' to add, or the archive could not take it. {page.StatusText}".TrimEnd());
            }),

        new DelegateClientTool(
            "convert_archive",
            "Write a copy of the archive in another archive format, beside the archive. The archive itself is left as it is.",
            [new ClientToolParameter("format", "The format to convert to, as the page offers it (e.g. \"zip\", \"tar.gz\"); an unknown one lists those there are.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                var format = ToolArgs.Str(args, "format", "to");
                var formats = page.ConvertFormats;
                if (formats.Count == 0) return ToolResult.Error("This archive cannot be converted to another format.");
                var named = formats.FirstOrDefault(f => string.Equals(f, format, StringComparison.OrdinalIgnoreCase));
                if (named is null) return ToolResult.Error($"Cannot convert to '{format}'. The formats are: {string.Join(", ", formats)}.");
                return await page.ConvertToAsync(named)
                    ? ToolResult.Ok("converted", page.StatusText)
                    : ToolResult.Error(page.StatusText);
            }),

        new DelegateClientTool(
            "recompress_archive",
            "Rewrite the archive at another compression level, in place, and read it again. 0 stores the files uncompressed, 3 is fast, "
          + "6 is balanced, 9 is the smallest.",
            [new ClientToolParameter("level", "The compression level: 0, 3, 6 or 9.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                var level = ToolArgs.IntOrNull(args, "level");
                if (level is null || !CompressedViewModel.RecompressLevelNumbers.Contains(level.Value))
                    return ToolResult.Error($"'level' is one of {string.Join(", ", CompressedViewModel.RecompressLevelNumbers)}.");
                return await page.RecompressToAsync(level.Value)
                    ? ToolResult.Ok("recompressed", page.StatusText)
                    : ToolResult.Error(string.IsNullOrEmpty(page.StatusText) ? "This archive cannot be recompressed." : page.StatusText);
            }),

        new DelegateClientTool(
            "sign_archive",
            "Sign the archive with the person's signing key, writing the signature in a file beside it.",
            [],
            ToolSafety.RequiresApproval,
            async (_, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                return await page.SignArchiveAsync()
                    ? ToolResult.Ok("signed", page.SignatureText)
                    : ToolResult.Error(page.StatusText);
            }),

        new DelegateClientTool(
            "verify_archive_signature",
            "Check the archive against the signature beside it, and say whether it still matches and who signed it. Changes nothing.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                if (!page.IsRecognised) return ToolResult.Error(NotLoaded);
                var matches = await page.VerifySignatureAsync();
                return ToolResult.Ok(matches ? "signature matches" : "signature does not match", $"{page.StatusText} {page.SignatureText}");
            }),
    ];
}
