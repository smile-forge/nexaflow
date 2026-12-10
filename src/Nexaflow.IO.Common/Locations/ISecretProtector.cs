namespace Nexaflow.IO.Common.Locations;

/// <summary>
/// Seals a secret so only the signed-in user, on this machine, can open it again — how the configuration keeps a key it writes
/// to disk. What it seals with is the OS's (<c>Nexaflow.IO.Native</c>).
/// </summary>
public interface ISecretProtector
{
    /// <summary><paramref name="plain"/> sealed to this user.</summary>
    byte[] Protect(byte[] plain);

    /// <summary>
    /// What <paramref name="sealedBytes"/> was sealed from. Throws <see cref="System.Security.Cryptography.CryptographicException"/>
    /// when it was sealed for another user or machine, or is not a sealed secret at all.
    /// </summary>
    byte[] Unprotect(byte[] sealedBytes);
}
