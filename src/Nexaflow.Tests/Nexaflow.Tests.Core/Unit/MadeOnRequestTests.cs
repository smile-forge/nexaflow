using Nexaflow.AiHost.Catalog;
using Nexaflow.Session;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>A service the models on this machine need — its graphics cards probed — is made the first time something asks for
/// it, never with the session, so a session whose models all run elsewhere never makes it.</summary>
[TestClass]
[CoversNode("ai-local-models")]
public class MadeOnRequestTests
{
    [TestMethod]
    public void AServiceMadeOnRequest_IsMadeWhenFirstAskedFor_AndOnlyOnce()
    {
        var made  = 0;
        var cards = new MadeOnRequest<MachineCards>(() => { made++; return MachineCards.None; });
        var pool  = new ProviderManager(TestRuntimes.Config, activityManager: null, assets: null, residency: null, services: [cards],
                                        TestRuntimes.LoggerFor<ProviderManager>());

        Assert.AreEqual(0, made, "nothing is made with the pool");
        Assert.AreSame(MachineCards.None, pool.Service<MachineCards>());
        Assert.AreSame(MachineCards.None, pool.Services<MachineCards>().Single());
        Assert.AreEqual(1, made);
    }
}
