using Nexaflow.AiHost.Catalog;
using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Provisioning;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Media.Png;
using Nexaflow.Providers.AiHost;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Providers.Support;

namespace Nexaflow.Tests.Providers;

/// <summary>
/// Picture checking in the AI host: OwenElliott's image safety classifier, M, on the CPU however large the GPU,
/// catalogued as a tool pinned to its author's published graph, and never downloaded by the front itself.
/// </summary>
[TestClass]
public class OwnedPictureCheckingTests
{
    private static MachineCards Nvidia() => new([new MachineCard("gpu", 16L << 30)], CudaRuntimePack.MinimumDriver);

    private static MachineCards NoGpu() => new([], null);

    private static OwnedPictureChecking Checking(FakeModelStore store, FakeAiHost host, MachineCards? hardware = null)
        => new(new FakeActivityManager(), store, host, new HostHolds(host), hardware ?? Nvidia(), MachineCodecs.Pictures);

    private static IReadOnlyList<ModelAsset> Files => Checking(new FakeModelStore(), new FakeAiHost()).Catalog!.Files;

    private static FakeModelStore Here() => new([.. Files, .. CudaRuntimePack.Files]);

    [TestMethod]
    public void TheShippedTool_IsTheMClassifier_OnTheCpu_PinnedToItsAuthorsGraph()
    {
        var tool = OwnedModels.Tools.Single(t => t.Kind == HostedToolKind.PictureChecking);
        var classifier = tool.Part(CheckingParts.SafetyClassifier, OwnedModels.Cuda);

        Assert.AreEqual(("image-safety-classifier-m", "picture-safety-classifier"), (tool.Id, classifier.Runner));
        Assert.AreEqual(0, classifier.MemoryBytes, "it holds no GPU memory");
        var file = Files.Single();
        StringAssert.Contains(file.Source.AbsoluteUri, "/OwenElliott/image-safety-classifier-m/resolve/a5ce9eec");
        Assert.IsTrue(Checking(new FakeModelStore(), new FakeAiHost(), NoGpu()).RunsHere, "a machine with no GPU checks pictures too");
        Assert.IsFalse(Checking(new FakeModelStore(), new FakeAiHost()).IsReady, "not until its file is here");
    }

    [TestMethod]
    public async Task APicture_IsCheckedByTheToolItsCatalogNames_AsItsPixels_AndItsVerdictGivenBack()
    {
        var host = new FakeAiHost
        {
            Reply = (r, _) => r is CheckPicture check ? [new PictureChecked(check.RequestId, 0.05f, 0.6f, 0.35f), new Completed(check.RequestId)] : [],
        };
        byte[] rgb = [1, 2, 3, 4, 5, 6];

        var verdict = await Checking(Here(), host).CheckAsync(PngEncoder.EncodeRgb(rgb, 2, 1), CancellationToken.None);

        var request = (CheckPicture)host.Requests.Single();
        Assert.AreEqual((2, 1), (request.Width, request.Height));
        CollectionAssert.AreEqual(rgb, request.Rgb.ToArray(), "the picture goes as its pixels, decoded here");
        Assert.AreEqual("image-safety-classifier-m", request.Tool, "the tool by the catalog's id: its classifier, and where it runs, are the host's to take from it");
        Assert.AreEqual(new PictureVerdict(0.05f, 0.6f, 0.35f), verdict);
    }

    [TestMethod]
    public async Task ACheckBeforeTheToolIsHere_IsRefused_NotDownloadedByTheFront()
    {
        var store = new FakeModelStore();

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Checking(store, new FakeAiHost()).CheckAsync([1], CancellationToken.None));
        Assert.AreEqual(0, store.Fetched.Count);
    }
}
