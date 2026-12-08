namespace Nexaflow.Features.AIChat.Model;

/// <summary>
/// What a text is reckoned to cost a model: 1.1 tokens a word, a word being a run of characters that are not white space. A
/// reckoning, not a count — no model's tokenizer is asked — and the one every measure of a conversation uses: the footer's figure,
/// how much history is replayed, and when this session's older messages are condensed.
/// </summary>
public static class TokenEstimate
{
    /// <summary>The tokens <paramref name="text"/> is reckoned at.</summary>
    public static long Of(string? text) => OfWords(Words(text));

    /// <summary>The tokens <paramref name="words"/> words are reckoned at.</summary>
    public static long OfWords(long words) => words * 11L / 10L;

    /// <summary>How many runs of non-white-space characters <paramref name="text"/> holds.</summary>
    public static int Words(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;

        var words  = 0;
        var inWord = false;
        foreach (var c in text)
        {
            var space = char.IsWhiteSpace(c);
            if (!space && !inWord) words++;
            inWord = !space;
        }
        return words;
    }
}
