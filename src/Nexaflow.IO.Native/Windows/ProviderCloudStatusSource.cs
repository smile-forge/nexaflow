using Nexaflow.IO.Common.Shell;
using Nexaflow.Icons;

using Nexaflow.IO.Common.Cloud;

namespace Nexaflow.IO.Native.Windows;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class ProviderCloudStatusSource : ICloudStatusSource
{
    public CloudFileStatus? Read(string path) => CloudProviderStatus.Read(path);
}
