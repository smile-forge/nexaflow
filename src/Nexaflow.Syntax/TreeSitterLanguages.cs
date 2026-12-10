namespace Nexaflow.Syntax;

/// <summary>
/// Maps a file extension to the tree-sitter grammar that parses it.
/// </summary>
/// <remarks>
/// This lives with the syntax engine rather than the editor so headless callers — the Initiatives snaplink
/// validator and its CLI — can resolve a grammar (and therefore a class/method outline) without dragging in
/// WPF. The editor colours and folds a file by what <see cref="ForEdit"/> answers here, and shows plain text where it answers nothing.
/// </remarks>
public static class TreeSitterLanguages
{
    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase);

    static TreeSitterLanguages()
    {
        // Real code languages → tree-sitter (yields a parse tree for AI/graphify too).
        Register("c-sharp",    ".cs", ".csx");
        Register("javascript", ".js", ".mjs", ".cjs", ".jsx");
        Register("typescript", ".ts", ".cts", ".mts");
        Register("python",     ".py", ".pyw");
        Register("ruby",       ".rb", ".rbw", ".rake", ".gemspec", ".ru");
        Register("json",       ".json");
        Register("rust",       ".rs");
        Register("cpp",        ".cpp", ".cc", ".cxx", ".hpp", ".hh", ".hxx", ".ipp");
        Register("c",          ".c", ".h");
        Register("java",       ".java");

        // Markup / templating languages — also the hosts for embedded-language injection (a <script> in
        // HTML, the Ruby in an ERB/Razor block, the HTML around <?php …?>). See LanguageInjections.
        Register("html",              ".html", ".htm");
        Register("css",               ".css");
        Register("embedded-template", ".erb");
        Register("razor",             ".razor", ".cshtml");
        Register("php",               ".php", ".phtml");
        Register("jinja",             ".j2", ".jinja", ".jinja2");   // html + python {{ }}/{% %}
        // XML family. XAML *is* XML, so both ids resolve to the one native xml grammar we build from
        // external/tree-sitter-xml (see CodeHighlighter.NativeAlias). They stay separate ids so the
        // structure extractor can read view meaning - x:Class/x:Name/x:Key, event handlers - out of a view
        // while a plain .xml gets a generic element outline. WPF's .xaml and Avalonia's .axaml are the one
        // language: the same XAML namespace, the same directives, the same code-behind pairing.
        Register("xaml", ".xaml", ".axaml");
        // The build and the installer are XML too, and were the last unread part of how this app ships:
        // .wxs/.wxl author the MSI, .props/.targets carry logic every project inherits. (.wixproj already
        // reads through the csproj path — it is a project file with PropertyGroups like any other.)
        Register("xml",  ".xml", ".xsl", ".xslt", ".wxs", ".wxl", ".props", ".targets", ".manifest");
        // The rest of the XML a Windows developer opens: configuration, schemas, packages, resources.
        Register("xml",  ".config", ".xsd", ".nuspec", ".wsdl", ".ps1xml", ".proj", ".resx", ".vsixmanifest");

        // Scripts, queries and patches - each its own submodule, as xml is.
        Register("powershell", ".ps1", ".psm1", ".psd1");
        Register("sql",        ".sql");
        Register("diff",       ".diff", ".patch");
        // A LaTeX document parses with the latex grammar under an id of its own: "latex" and "tex" already name the maths a
        // fence or a formula is written in, which the shared engine typesets rather than colours.
        Register("tex-file",   ".tex", ".sty", ".cls", ".ltx");
        // .ipynb is owned by the Notebook feature (its own viewer), not the code editor.
    }

    /// <summary>Registers a tree-sitter grammar for a set of extensions.</summary>
    public static void Register(string grammarId, params string[] extensions)
    {
        foreach (var ext in extensions) ByExtension[ext] = grammarId;
    }

    /// <summary>Every grammar a file can be read with, each once.</summary>
    public static IReadOnlyCollection<string> Grammars => [.. ByExtension.Values.Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The grammar id for this file, or <c>null</c> when no tree-sitter grammar covers its extension.</summary>
    public static string? ForFile(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return string.IsNullOrEmpty(ext) ? null : ByExtension.GetValueOrDefault(ext);
    }

    /// <summary>True when a tree-sitter grammar can parse this file (i.e. it has a class/method outline).</summary>
    public static bool IsCode(string fileName) => ForFile(fileName) is not null;

    /// <summary>
    /// The grammar that proves an edit to this file: <see cref="ForFile"/>, and XML for project and solution
    /// files, which are XML to an edit and to nothing else.
    /// <para>
    /// Not registered through <see cref="Register"/>, because <see cref="ForFile"/> also decides which files the
    /// graph walks as code, and the graph reads these through its structured layer instead — their project
    /// references and member projects. Registering them would walk them twice. An edit wants one thing from a
    /// grammar, proof that the file still parses, and that is all this lends them.
    /// </para>
    /// </summary>
    public static string? ForEdit(string fileName) =>
        ForFile(fileName) ?? (EditedAsXml.Contains(Path.GetExtension(fileName)) ? "xml" : null);

    /// <summary>Whether a grammar id parses XML — the plain grammar or XAML, which is the same grammar read for WPF
    /// meaning. One test, so every layer that treats XML differently asks the same question.</summary>
    public static bool IsXml(string? grammarId) => grammarId is "xml" or "xaml";

    /// <summary>Whether a file is a XAML view — a WPF <c>.xaml</c> or an Avalonia <c>.axaml</c>, whichever extension
    /// reads with the xaml grammar. The one test every layer that treats a view differently asks, so a view kind added
    /// here is a view everywhere.</summary>
    public static bool IsXamlView(string path) => ForFile(path) == "xaml";

    /// <summary>The view a code-behind file is the other half of — <c>Foo.axaml</c> for <c>Foo.axaml.cs</c> — or null
    /// when the file is not one.</summary>
    public static string? ViewOfCodeBehind(string path) =>
        path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && IsXamlView(path[..^".cs".Length]) ? path[..^".cs".Length] : null;

    /// <summary>Project and solution files: XML, read by the graph's structured layer rather than as code.</summary>
    private static readonly HashSet<string> EditedAsXml = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csproj", ".fsproj", ".vbproj", ".vcxproj", ".wixproj", ".slnx",
    };
}
