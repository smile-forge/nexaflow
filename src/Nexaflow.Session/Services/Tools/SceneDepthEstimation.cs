using Nexaflow.AiHost.Provisioning;
using Nexaflow.Features.Common;
using Nexaflow.Providers.AiHost;
using Nexaflow.Providers.Common;
using Nexaflow.Localization;

namespace Nexaflow.Session.Services.Tools;

/// <summary>
/// Scene depth as features and the assistant use it (<see cref="ISceneDepth"/>): Depth Anything V2 Small in the AI host
/// (<see cref="OwnedSceneDepth"/>).
/// </summary>
public sealed class SceneDepthEstimation : LocalToolModels, ISceneDepth
{
    public SceneDepthEstimation(Func<OwnedSceneDepth> depth, IModelAssetStore store, IBackgroundActivityManager? activities) : base(depth, store, activities) { }

    private OwnedSceneDepth Depth => (OwnedSceneDepth)Front;

    public override string Name => Str.Get("Shell.Tools.SceneDepth.Name");

    public override string About => Str.Get("Shell.Tools.SceneDepth.About");

    public async Task<SceneDepthEstimate> EstimateAsync(SceneDepthRequest request, CancellationToken ct)
    {
        if (request.Width <= 0 || request.Height <= 0)
            throw new InvalidOperationException("A picture to estimate the depth of has a size.");
        var estimated = await AskedAsync(() => Depth.EstimateAsync(request.Pixels, request.Width, request.Height, ct), ct);
        return new SceneDepthEstimate(estimated.Width, estimated.Height, estimated.Disparity);
    }
}
