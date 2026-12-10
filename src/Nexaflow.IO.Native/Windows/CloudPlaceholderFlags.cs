using System.IO;
using System.Runtime.InteropServices;

using Nexaflow.IO.Common.Cloud;

namespace Nexaflow.IO.Native.Windows;

/// <summary>The cloud-files placeholder states Windows reports (<c>CF_PLACEHOLDER_STATE</c>).</summary>
[Flags]
public enum CloudPlaceholderFlags : uint
{
    None                 = 0x00,
    Placeholder          = 0x01,
    SyncRoot             = 0x02,
    EssentialPropPresent = 0x04,
    InSync               = 0x08,
    Partial              = 0x10,
    PartiallyOnDisk      = 0x20,
}
