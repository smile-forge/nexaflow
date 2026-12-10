using Nexaflow.AiHost.Catalog;
using Nexaflow.AiHost.Llama;
using Nexaflow.AiHost.Models;

namespace Nexaflow.AiHost.Generation;

/// <summary>
/// One context of a language model, and what reads and writes in it: its conversations (<see cref="ConversationLog"/>), the
/// prompts being read (<see cref="PromptReads"/>) and the replies being written (<see cref="TokenRounds"/>). The model's own lane
/// holds one cache its conversations share, one as long as the model may be given. The lane for work nobody is watching
/// (<see cref="ChatModel.Enter"/>) gives each conversation a slice of its own: each step then reads every reply's token against that
/// reply's cells alone, rather than against every cell in use, so many replies are written at once as fast as few, each as long as
/// its slice.
/// </summary>
internal sealed class ChatLane : IDisposable
{
    /// <param name="replies">How many replies it writes at once: the sequences it has, and — where its conversations share one cache —
    /// one more for each opening it may hold (<see cref="ModelSpec.OpeningSequences"/>).</param>
    public ChatLane(ChatModel model, int contextTokens, int replies, int batch, bool perConversation)
    {
        Replies = replies;
        // Its own lane holds the expert cache its spec gives; the lane for work nobody is watching is made only beside a model wholly on
        // its GPU, which keeps none.
        // Its own lane guesses where the model has a drafting head; the lane for work nobody is watching writes a token a step.
        bool guesses = !perConversation && model.Drafter is not null;
        Context = new LlamaContext(model.Model, contextTokens, perConversation ? replies : replies + ModelSpec.OpeningSequences, batch,
                                   model.Spec.ContextCache, perConversation, perConversation ? 0 : model.Spec.ExpertCacheBytes,
                                   guesses ? MtpDrafter.Drafts : 0);
        Checkpoints = perConversation || !Context.HoldsPartialState ? 0 : model.Spec.Checkpoints;
        try
        {
            if (guesses) Context.Drafter = new MtpDrafter(model.Drafter!, model.Model, Context);
            Prompts = new PromptReads(Context);
            Rounds = new TokenRounds(Context, Prompts, writing => Conversations.Gather(writing), (conversation, more) => MayGuess(model, conversation, more));
            Conversations = new ConversationLog(this, model.Spec.Id);
        }
        catch
        {
            Context.Dispose();
            throw;
        }
    }

    /// <summary>How many replies it writes at once: the turns to answer it gives.</summary>
    public int Replies { get; }

    public LlamaContext Context { get; }

    /// <summary>The prompts being read in its conversations, read together.</summary>
    public PromptReads Prompts { get; }

    /// <summary>The replies being written in its conversations, each token of every one read together.</summary>
    public TokenRounds Rounds { get; }

    public ConversationLog Conversations { get; }

    /// <summary>How many sequences its cache has: one for each reply written at once — a conversation kept while fewer are — and one for
    /// each opening it may hold.</summary>
    public int Sequences => Context.Sequences;

    /// <summary>Whether each conversation has a slice of the cache of its own.</summary>
    public bool PerConversation => Context.PerConversation;

    /// <summary>How many saves of its conversations' partial state it keeps, all of them together: none where its model holds no
    /// such state, and cuts a conversation back anywhere, or where each conversation has a slice of its own, and none is kept.</summary>
    public int Checkpoints { get; }

    /// <summary>The longest a conversation in it may grow: the whole cache where its conversations share it, each one's slice where
    /// they do not.</summary>
    public int Longest => PerConversation ? Context.Tokens / Sequences : Context.Tokens;

    /// <summary>Whether a reply in <paramref name="conversation"/> may have its next tokens guessed: it forgets nothing it writes, the guesses
    /// fit in what it may grow to and in what the model was trained to read, and the cache holds <paramref name="more"/> cells for them beside
    /// what is held.</summary>
    private bool MayGuess(ChatModel model, LiveConversation conversation, int more)
        => !conversation.Forgets && conversation.Length + 1 + MtpDrafter.Drafts < Longest
           && conversation.Positions + 1 + MtpDrafter.Drafts < model.Model.TrainedContext && Conversations.HasRoomFor(more);

    public void Dispose()
    {
        Conversations.Dispose();
        Context.Dispose();
    }
}
