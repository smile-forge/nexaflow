using System.Diagnostics;
using Nexaflow.AiHost.Catalog;
using Nexaflow.AiHost.Llama;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.AiHost;

/// <summary>
/// Guessed tokens checked in one read (<see cref="MtpDrafter"/>): each guess kept only where the reply's own choice there is the guess,
/// every guess not kept let go without a trace — and, where the model has a drafting head and a card to hold it, a reply written in fewer
/// reads.
/// </summary>
[TestClass]
[CoversNode("ai-host")]
public class MtpDraftingTests
{
    private static Func<int, int> Choosing(params int[] choices) => i => choices[i];

    [TestMethod]
    public void EveryGuessTheChoiceMatches_IsKept_AndTheChoiceAfterThemIsTheTokenChosen()
    {
        Assert.AreEqual(3, LlamaContext.Checked([7, 8, 9], Choosing(7, 8, 9, 4), out int chosen));
        Assert.AreEqual(4, chosen, "past the last guess, the choice there");
    }

    [TestMethod]
    public void AtTheFirstGuessTheChoiceDoesNotMatch_TheChoiceIsTheTokenChosen_AndNoGuessAfterIsLookedAt()
    {
        var asked = new List<int>();
        Assert.AreEqual(1, LlamaContext.Checked([7, 8, 9], i => { asked.Add(i); return new[] { 7, 5 }[i]; }, out int chosen));
        Assert.AreEqual(5, chosen);
        CollectionAssert.AreEqual(new[] { 0, 1 }, asked, "each token handed on is chosen once, and nothing past the miss");
    }

    [TestMethod]
    public void NoGuesses_IsOneChoice()
    {
        Assert.AreEqual(0, LlamaContext.Checked([], Choosing(3), out int chosen));
        Assert.AreEqual(3, chosen);
    }

    private const string Prompt = "<|im_start|>user\nExplain, in a few short paragraphs, how a hash map handles collisions.<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n";

    /// <summary>Qwen 4 35B-A3B — the test store's, wholly on the first card — or inconclusive where the store does not hold it.</summary>
    private static (LlamaModel Model, ModelSpec Spec)? QwenFour()
    {
        if (PackRuntime.Bind() is null || !TestStore.HoldsAll(HostCatalog.Find("qwen-4-35b-a3b")!.Files))
        {
            Assert.Inconclusive($"{TestStore.Missing()} Or it does not hold Qwen 4 35B A3B.");
            return null;
        }
        var spec = TestStore.InProcessSpec("qwen-4-35b-a3b", "chat", 0);
        return (LlamaModel.Load(LlamaFiles.Of(spec), LlamaBackends.Gpus[0].Device), spec);
    }

    /// <summary>
    /// Qwen 4 down one path of tokens twice, each read with three guesses none of which is kept — different ones each time: every guess let
    /// go is let go whole, its recurrent state with it, so the scores at every token are the same to the last bit, whatever was guessed.
    /// (Against the same tokens read one at a time they differ by the rounding of reading four at once, as llama.cpp's own drafting does.)
    /// </summary>
    [TestMethod]
    [TestCategory("OwnedModel")]
    [DoNotParallelize]
    public void GuessesNotKept_LeaveNoTrace_TheScoresAfterThemTheSameWhateverWasGuessed()
    {
        if (QwenFour() is not var (model, _)) return;
        using var _ = model;
        var prompt = model.Tokenize(Prompt);
        var path = new List<int>();
        using (var alone = new LlamaContext(model, 8192, 1))
        {
            var chosen = new int[1];
            alone.Read([new SequenceRead(0, 0, prompt, Sample: true, Sampler: null)], chosen);
            for (int position = prompt.Length; path.Count < 48; position++)
            {
                path.Add(chosen[0]);
                alone.Read([new SequenceRead(0, position, (int[])[chosen[0]], Sample: true, Sampler: null)], chosen);
            }
        }

        List<float[]> Guessing(int guess)
        {
            using var context = new LlamaContext(model, 8192, 1, drafts: MtpDrafter.Drafts);
            context.Read([new SequenceRead(0, 0, prompt, Sample: true, Sampler: null)], new int[1]);
            var scores = new List<float[]>();
            var kept = new int[1];
            for (int k = 0; k < path.Count; k++)
            {
                context.Read([new SequenceRead(0, prompt.Length + k, (int[])[path[k], guess, guess + 1, guess + 2], Sample: true, Sampler: null, Checks: 3)],
                             new int[1], kept);
                Assert.AreEqual(0, kept[0], "no reply would choose these");
                scores.Add(context.ScoresAt(0));
            }
            return scores;
        }

        var one = Guessing(0);
        var other = Guessing(5000);
        for (int k = 0; k < path.Count; k++) CollectionAssert.AreEqual(one[k], other[k], $"the scores at token {k}");
    }

    private const int Written = 200;

    /// <summary>Qwen 4 writing a greedy reply a token a read, and with its head guessing: the guessed reply takes far fewer reads.</summary>
    [TestMethod]
    [TestCategory("OwnedModel")]
    [DoNotParallelize]
    public void AReplyGuessedAhead_IsWrittenInFewerReads()
    {
        if (QwenFour() is not var (model, spec)) return;
        using var _ = model;
        using var head = LlamaModel.Load(LlamaFiles.DrafterOf(spec)!, LlamaBackends.Gpus[0].Device);
        var prompt = model.Tokenize(Prompt);

        var (plainReads, plainTime) = Write(model, null, prompt);
        var (guessedReads, guessedTime) = Write(model, head, prompt);

        Assert.AreEqual(Written, plainReads);
        Assert.IsTrue(guessedReads * 4 < plainReads * 3, $"{Written} tokens in {guessedReads} reads guessed, against {plainReads}");
        Console.WriteLine($"{Written} tokens: {plainTime.TotalSeconds:F2} s a token a read, {guessedTime.TotalSeconds:F2} s guessed ({guessedReads} reads)");
    }

    private static (int Reads, TimeSpan Time) Write(LlamaModel model, LlamaModel? head, int[] prompt)
    {
        using var context = new LlamaContext(model, 8192, 1, drafts: head is null ? 0 : MtpDrafter.Drafts);
        if (head is not null) context.Drafter = new MtpDrafter(head, model, context);
        var chosen = new int[1];
        var kept = new int[1];
        context.Read([new SequenceRead(0, 0, prompt, Sample: true, Sampler: null)], chosen);
        int position = prompt.Length, reads = 0, written = 0;
        var clock = Stopwatch.StartNew();
        while (written < Written)
        {
            int token = chosen[0];
            int[] guesses = context.Drafter?.Draft([(0, token, position)])[0] ?? [];
            context.Read([new SequenceRead(0, position, (int[])[token, .. guesses], Sample: true, Sampler: null, Checks: guesses.Length)], chosen, kept);
            reads++;
            written += 1 + kept[0];
            position += 1 + kept[0];
        }
        return (reads, clock.Elapsed);
    }
}
