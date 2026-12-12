using System.Text;
using Nexaflow.Markdown.Hyphenation;

// Nexaflow.Markdown's build runs this once for each language it hyphenates, compiling tex-hyphen's text for it into the image the assembly
// embeds and reads in place:
//
//     Nexaflow.HyphenationCompiler <patterns.pat.txt> <exceptions.hyp.txt, or empty for none> <image>
//
// The image is written beside itself and moved over, so a build stopped half way never leaves half an image looking current.

if (args.Length != 3)
{
    Console.Error.WriteLine("usage: Nexaflow.HyphenationCompiler <patterns.pat.txt> <exceptions.hyp.txt, or empty> <image>");
    return 2;
}

var (patterns, exceptions, image) = (args[0], args[1], args[2]);

try
{
    var compiled = HyphenationImage.Written(File.ReadAllText(patterns, Encoding.UTF8), exceptions.Length > 0 ? File.ReadAllText(exceptions, Encoding.UTF8) : null);
    var layout = HyphenationImage.Read(compiled);

    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(image))!);
    File.WriteAllBytes(image + ".part", compiled);
    File.Move(image + ".part", image, overwrite: true);

    Console.WriteLine($"{Path.GetFileName(image)}: {layout.Patterns} patterns, {layout.Exceptions} words by hand, {layout.Nodes} nodes, {compiled.Length} bytes");
    return 0;
}
catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException)
{
    // The form MSBuild reads as an error of the file it names.
    Console.Error.WriteLine($"{patterns}: error HYPH001: {failure.Message}");
    return 1;
}
