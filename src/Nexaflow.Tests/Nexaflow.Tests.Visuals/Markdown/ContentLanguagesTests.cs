using System;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The one table of languages, asked from every thread that lays content out while languages are still being added to it.
/// </summary>
[TestClass]
[CoversNode("content-languages-lookup")]
public class ContentLanguagesTests
{
    /// <summary>
    /// A language's own test of whether it reads a word is code from wherever the language came from, and it can wait on
    /// anything: a type initialiser registering languages of its own is the case that hung whole runs. So a language can be
    /// added while another is still deciding about a word, rather than each waiting on the other for ever.
    /// </summary>
    [TestMethod]
    public void ALanguageCanBeAddedWhileAnotherIsStillDecidingWhetherItReadsAWord()
    {
        var asked = Guid.NewGuid().ToString("N");
        using var deciding = new ManualResetEventSlim();
        using var added = new ManualResetEventSlim();

        ContentLanguages.Register(Language(word =>
        {
            if (word != asked) return false;

            deciding.Set();
            return added.Wait(TimeSpan.FromSeconds(10));
        }));

        // Each side on a thread of its own: the pool is shared with every test running beside this one, and one saturated by them starts a
        // queued lookup only as fast as it grows — which is the pool's timing, not the table's.
        var lookup = OnItsOwn(() => ContentLanguages.For(asked));
        Assert.IsTrue(deciding.Wait(TimeSpan.FromSeconds(10)), "the table never asked the language about the word");

        var adding = OnItsOwn(() =>
        {
            ContentLanguages.Register(Language(static _ => false));
            return true;
        });
        Assert.IsTrue(adding.Wait(TimeSpan.FromSeconds(10)), "adding a language waited on one still deciding about a word");
        added.Set();

        Assert.IsNotNull(lookup.Result, "the word is read by the language that was asked about it");
    }

    /// <summary><paramref name="work"/>, started at once on a thread of its own rather than queued on the shared pool.</summary>
    private static Task<T> OnItsOwn<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static ContentLanguage Language(Func<string?, bool> reads) =>
        new(reads, static () => static source => ContentParse.Of(ContentNode.Shown(source)), static (_, _) => [], typeof(object));
}
