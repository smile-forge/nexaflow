using Nexaflow.Features.Common;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// How a page is opened for the agent suites: its kind, and the parameters the app opens it with — a file of the shared sample corpus
/// for a viewer. A page reads what it shows on being shown, and says when it has (<see cref="IPageViewModel.IsContextReady"/>): the
/// agent is asked about what it has read.
/// </summary>
internal sealed record PageSample(string PageKind, IReadOnlyDictionary<string, string> Params);

/// <summary>
/// Every page the agent suites can open. A page kind that is not here has no tools to name yet: its <c>open:</c> key is on the
/// ratchet, and the day it is added its tools appear as keys of their own (<see cref="AgentCoverageKeys"/>).
/// </summary>
internal static class PageSamples
{
    /// <summary>The JSON page over a file of the <c>json</c> sample set.</summary>
    public static PageSample Json(string file = "object.json") => new(
        "Json",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("json", file) });

    /// <summary>The PDF reader over a file of the <c>pdf</c> sample set.</summary>
    public static PageSample Pdf(string file = "outline.pdf") => new(
        "Pdf",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("pdf", file) });

    /// <summary>The DICOM viewer over a file of the <c>dicom</c> sample set.</summary>
    public static PageSample Dicom(string file = "cine.dcm") => new(
        "Dicom",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("dicom", file) });

    /// <summary>The picture viewer over the first pictures of the <c>images</c> sample set.</summary>
    public static PageSample Images(int count = 3) => new(
        "Images",
        new Dictionary<string, string> { ["paths"] = string.Join('|', TestSampleData.Files("images").Order(StringComparer.Ordinal).Take(count)) });

    /// <summary>The Scratchpad, which opens on no file.</summary>
    public static PageSample Scratchpad() => new("Scratchpad", new Dictionary<string, string>());

    /// <summary>The file pane over a folder of the shared samples: the <c>json</c> set.</summary>
    public static PageSample FileSystem(string set = "json") => new(
        "FileSystem",
        new Dictionary<string, string> { ["mode"] = "path", ["path"] = TestSampleData.Path(set) });

    /// <summary>The text editor over a file of the <c>text</c> sample set.</summary>
    public static PageSample Text(string file = "long_lf.txt") => OverFile("Text", "text", file);

    /// <summary>The code editor over a file of the <c>code</c> sample set.</summary>
    public static PageSample Code(string file = "hello.cs") => OverFile("Code", "code", file);

    /// <summary>The hex viewer over a file of the <c>binary</c> sample set.</summary>
    public static PageSample Hex(string file = "png_header.bin") => OverFile("Hex", "binary", file);

    /// <summary>The web page over a file of the <c>code</c> sample set.</summary>
    public static PageSample Html(string file = "page.html") => OverFile("Html", "code", file);

    /// <summary>The SVG viewer over a file of the <c>svg</c> sample set.</summary>
    public static PageSample Svg(string file = "sample.svg") => OverFile("Svg", "svg", file);

    /// <summary>The table page over a file of the <c>tabular</c> sample set.</summary>
    public static PageSample Tabular(string file = "comma_header.csv") => OverFile("Tabular", "tabular", file);

    /// <summary>The notebook page over a file of the <c>notebook</c> sample set.</summary>
    public static PageSample Notebook(string file = "notebook.ipynb") => OverFile("Notebook", "notebook", file);

    /// <summary>The email viewer over a file of the <c>email</c> sample set.</summary>
    public static PageSample Email(string file = "simple.eml") => OverFile("Email", "email", file);

    /// <summary>The HDF5 viewer over a file of the <c>hdf5</c> sample set.</summary>
    public static PageSample Hdf5(string file = "experiment.h5") => OverFile("Hdf5", "hdf5", file);

    /// <summary>The font viewer over a face of the <c>font</c> sample set.</summary>
    public static PageSample Font(string file = "nexaflow-test.ttf") => new(
        "Font",
        new Dictionary<string, string> { ["paths"] = TestSampleData.Path("font", file) });

    /// <summary>The audio player on a queue of the <c>audio</c> sample set.</summary>
    public static PageSample Audio() => new(
        "Audio",
        new Dictionary<string, string> { ["paths"] = string.Join('|', TestSampleData.Path("audio", "tone_mono.wav"), TestSampleData.Path("audio", "tone_stereo.wav")) });

    /// <summary>The video player over a file of the <c>video-formats</c> sample set.</summary>
    public static PageSample Video(string file = "pattern.mkv") => OverFile("Video", "video-formats", file);

    /// <summary>The 3D viewer over a model of the <c>model3d</c> sample set.</summary>
    public static PageSample Model3D(string file = "cube.stl") => OverFile("Model3D", "model3d", file);

    /// <summary>The executable inspector over a program this build made: it is read, never run.</summary>
    public static PageSample Executable() => new(
        "Executable",
        new Dictionary<string, string> { ["path"] = typeof(TestSampleData).Assembly.Location });

    /// <summary>The archive page over a file of the <c>archive</c> sample set.</summary>
    public static PageSample Compressed(string file = "sample.zip") => OverFile("Compressed", "archive", file);

    /// <summary>The disk image page over an image of the <c>disk-formats</c> sample set: it is read, never mounted.</summary>
    public static PageSample VirtualDisk(string file = "floppy.vhd") => OverFile("VirtualDisk", "disk-formats", file);

    /// <summary>The picture editor over a picture of the <c>images</c> sample set, which it reads and leaves alone.</summary>
    public static PageSample Artist() => new(
        "Artist",
        new Dictionary<string, string> { ["path"] = TestSampleData.Files("images").Order(StringComparer.Ordinal).First() });

    /// <summary>The writing page over a Markdown document, written as it is typed.</summary>
    public static PageSample Writing(string file = "mermaid-journey.md") => OverFile("Writing", "markdown", file);

    /// <summary>The writing page over a rich-text document, written as formatting, whose units are paragraphs.</summary>
    public static PageSample RichText(string file = "sample.rtf") => OverFile("Writing", "rtf", file);

    /// <summary>The graph page over the graph of a product folder of its own (<see cref="ProductFixture"/>).</summary>
    public static PageSample GraphViewer() => new(
        "GraphViewer",
        new Dictionary<string, string> { ["path"] = ProductFixture.GraphFile(ProductFixture.Create()) });

    /// <summary>The Solver, which opens on no file.</summary>
    public static PageSample Solver() => new("Solver", new Dictionary<string, string>());

    /// <summary>A page opened on one file, named by its <c>path</c>.</summary>
    private static PageSample OverFile(string kind, string set, string file) =>
        new(kind, new Dictionary<string, string> { ["path"] = TestSampleData.Path(set, file) });

    /// <summary>The same page over its own copy of the file, in a folder of the test's own: for a tool that writes it.</summary>
    public static PageSample OnACopy(this PageSample sample)
    {
        var original = sample.Params["path"];
        var copy = System.IO.Path.Combine(TestTemp.CreateSubdirectory("agent-").FullName, System.IO.Path.GetFileName(original));
        File.Copy(original, copy);
        return sample with { Params = new Dictionary<string, string>(sample.Params) { ["path"] = copy } };
    }

    /// <summary>One sample for each page kind the suites can open, and both kinds of document the writing page's tools differ by. Made when
    /// first asked for: the graph page's is a product folder built for it.</summary>
    public static IReadOnlyList<PageSample> All => _all ??=
    [
        Json(), Pdf(), Dicom(), Images(), Scratchpad(), FileSystem(),
        Text(), Code(), Hex(), Html(), Svg(), Tabular(), Notebook(), Email(), Font(), Hdf5(),
        Audio(), Video(), Model3D(), Executable(), Compressed(), VirtualDisk(),
        Artist(), Writing(), RichText(), GraphViewer(), Solver(),
    ];

    private static IReadOnlyList<PageSample>? _all;
}
