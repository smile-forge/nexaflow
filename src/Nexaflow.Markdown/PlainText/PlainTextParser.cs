using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Markdown.PlainText;

/// <summary>The root parser of plain text (<see cref="TextParser"/>): it holds the source, writes every change to it, and counts its words and lines.</summary>
public sealed class PlainTextParser(ContentDocument source, SourceReading reading) : SourceParser(source, reading)
{
/// <summary>How many words and lines the source holds, carried through each change written.</summary>
private readonly WordsAndLines _counts = new();

protected override void CountAlong(ContentDocument before, ContentChange change) => _counts.Carry(before, change, this.Source);

/// <summary>The words and lines the source holds.</summary>
public override SourceStats Stats(int caret) => _counts.Of(this.Source);
}
