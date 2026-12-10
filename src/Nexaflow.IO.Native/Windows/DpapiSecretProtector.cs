using System.Runtime.Versioning;
using System.Security.Cryptography;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.IO.Native.Windows;

/// <summary>Secrets sealed to the signed-in user with DPAPI (<see cref="ProtectedData"/>, the current user's scope).</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] sealedBytes) => ProtectedData.Unprotect(sealedBytes, null, DataProtectionScope.CurrentUser);
}
