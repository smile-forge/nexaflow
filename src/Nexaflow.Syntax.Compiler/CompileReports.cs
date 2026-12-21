

namespace Nexaflow.Syntax.Compiler;

/// <summary>A source file as an edit found it and as it leaves it — null for a file that is not there.</summary>
public sealed record SourceChange(string FullPath, string? Before, string? After);

/// <summary>One compiler error, where it is.</summary>
public sealed record CompileProblem(string FullPath, int Line, int Column, string Id, string Message);

/// <summary>One thing the compiler or an analyzer reported, where it is — a project-wide one at its project file.</summary>
public sealed record CompileDiagnostic(string FullPath, int Line, int Column, string Id, string Severity, string Message);

/// <summary>
/// What a project's compiler and analyzers report. <c>Checked</c> names each project answered for and what answered — so a
/// clean report says what it is clean by — and <c>NotChecked</c> each that could not be, and why.
/// </summary>
public sealed record DiagnosticReport(IReadOnlyList<CompileDiagnostic> Found, IReadOnlyList<string> Checked,
                                      IReadOnlyList<string> NotChecked, TimeSpan Elapsed);

/// <summary>What an edit did to the build.</summary>
/// <param name="Checked">The projects compiled for the answer.</param>
/// <param name="Introduced">Errors after the edit that were not there before it.</param>
/// <param name="Fixed">Errors before the edit that are gone after it.</param>
/// <param name="NotChecked">What could not be checked, and why — so a clean answer is never mistaken for a
/// complete one.</param>
/// <param name="Files">The files whose errors were compared: what a clean answer covered.</param>
/// <param name="Standing">Errors in those files both before and after — there already, so a clean answer does not read as
/// clean code.</param>
/// <param name="Loaded">The projects this check had to load rather than found warm — what a slow one was slow on.</param>
/// <param name="Views">What the analyzers said of the views the edit changed, when it changed any.</param>
public sealed record CompileReport(IReadOnlyList<string> Checked, IReadOnlyList<CompileProblem> Introduced,
                                   IReadOnlyList<CompileProblem> Fixed, IReadOnlyList<string> NotChecked, TimeSpan Elapsed,
                                   int Files = 0, int Standing = 0, IReadOnlyList<string>? Loaded = null,
                                   ViewReport? Views = null);

/// <summary>
/// A view's check: its markup is compiled only by a build, but the analyzers handed it can be asked about it before and after
/// an edit, the way C# is compiled before and after.
/// </summary>
/// <param name="Checked">The views asked about, by full path.</param>
/// <param name="Standing">Findings there both before and after.</param>
public sealed record ViewReport(IReadOnlyList<string> Checked, IReadOnlyList<CompileProblem> Introduced,
                                IReadOnlyList<CompileProblem> Fixed, int Standing);

/// <summary>Where a symbol is declared and used, by file and character span.</summary>
public sealed record SymbolLocation(string FullPath, int Start, int Length);

/// <param name="Symbol">The symbol found at the position asked about, as the compiler names it — null when there
/// was none, with <paramref name="Error"/> saying why.</param>
/// <param name="Unsearched">Candidate files whose project could not be searched, so a caller that must not miss a use
/// can fall back to something coarser for those.</param>
public sealed record ReferenceReport(string? Symbol, IReadOnlyList<SymbolLocation> Locations, IReadOnlyList<string> NotChecked,
                                     string? Error, IReadOnlyList<string>? Unsearched = null);

/// <summary>One declaration to find the uses of: the file it is in, the position of its name, and the files outside its
/// own project that could use it — those that spell its name.</summary>
public sealed record ReferenceQuery(string DeclarationFile, int Position, IReadOnlyCollection<string> CandidateFiles);
