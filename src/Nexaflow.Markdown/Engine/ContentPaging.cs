using System;

using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// How a language's reading is pages (<see cref="ContentLanguage.Paging"/>), told from what the language keeps of the whole reading
/// (<see cref="ContentLanguage.Syntax"/>) without reading it: how many pages there are, and where each is written.
/// </summary>
/// <param name="Count">How many pages a reading holds, from what the language keeps of all of it — null where it keeps nothing.</param>
/// <param name="Stretch">
/// Where page <c>n</c>, counted from nought, is written: from its start, where a reading a stretch at a time reads it as one unit, to its end.
/// </param>
public sealed record ContentPaging(Func<IReadingSyntax?, int> Count, Func<IReadingSyntax?, int, (int Start, int End)> Stretch);
