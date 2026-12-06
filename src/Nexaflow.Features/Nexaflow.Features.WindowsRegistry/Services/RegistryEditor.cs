using System.Security;
using Microsoft.Win32;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsRegistry.Model;

namespace Nexaflow.Features.WindowsRegistry.Services;

/// <summary>What became of a change: made, declined at the elevation prompt (nothing to say), or failed with why.</summary>
public readonly record struct RegistryWriteResult(bool Succeeded, string? Error)
{
    public static readonly RegistryWriteResult Done     = new(true, null);
    public static readonly RegistryWriteResult Declined = new(false, null);

    public static RegistryWriteResult Failed(string error) => new(false, error);

    /// <summary>What an elevated run came to.</summary>
    public static RegistryWriteResult From(ElevatedResult result) =>
        result.Success ? Done : result.WasDeclined ? Declined : Failed(result.Message);
}

/// <summary>
/// Changes keys and values. Each change is made in this process first (<see cref="RegistryWriter"/>) — the fast path for
/// HKCU and any key already writable — and, when the key is protected, again through the shell's elevation bridge, whose
/// handlers write the same bytes. Nothing here asks the person anything: whether to make a change is the page's question.
/// </summary>
public sealed class RegistryEditor(IShellServices shell)
{
    public Task<RegistryWriteResult> SetValueAsync(
        RegistryKeyPath key, string name, RegistryValueKind kind, string wire, CancellationToken ct) =>
        ApplyAsync(ElevatedOps.RegSetValue, new()
        {
            [ElevatedArgs.RegHive]  = key.Root.Token,
            [ElevatedArgs.RegPath]  = key.SubPath,
            [ElevatedArgs.RegName]  = name,
            [ElevatedArgs.RegType]  = kind.ToString(),
            [ElevatedArgs.RegValue] = wire,
        }, () => RegistryWriter.SetValue(key.Root, key.SubPath, name, kind.ToString(), wire), ct);

    public Task<RegistryWriteResult> DeleteValueAsync(RegistryKeyPath key, string name, CancellationToken ct) =>
        ApplyAsync(ElevatedOps.RegDeleteValue, new()
        {
            [ElevatedArgs.RegHive] = key.Root.Token,
            [ElevatedArgs.RegPath] = key.SubPath,
            [ElevatedArgs.RegName] = name,
        }, () => RegistryWriter.DeleteValue(key.Root, key.SubPath, name), ct);

    public Task<RegistryWriteResult> CreateKeyAsync(RegistryKeyPath key, CancellationToken ct) =>
        ApplyAsync(ElevatedOps.RegCreateKey, new()
        {
            [ElevatedArgs.RegHive] = key.Root.Token,
            [ElevatedArgs.RegPath] = key.SubPath,
        }, () => RegistryWriter.CreateKey(key.Root, key.SubPath), ct);

    /// <summary>Renames <paramref name="key"/> to <paramref name="newName"/> beside it, subtree and all.</summary>
    public Task<RegistryWriteResult> RenameKeyAsync(RegistryKeyPath key, string newName, CancellationToken ct) =>
        ApplyAsync(ElevatedOps.RegRenameKey, new()
        {
            [ElevatedArgs.RegHive]    = key.Root.Token,
            [ElevatedArgs.RegPath]    = key.SubPath,
            [ElevatedArgs.RegNewName] = newName,
        }, () => RegistryWriter.RenameKey(key.Root, key.SubPath, newName), ct);

    /// <summary>Deletes <paramref name="key"/> and everything below it.</summary>
    public Task<RegistryWriteResult> DeleteKeyAsync(RegistryKeyPath key, CancellationToken ct) =>
        ApplyAsync(ElevatedOps.RegDeleteKey, new()
        {
            [ElevatedArgs.RegHive] = key.Root.Token,
            [ElevatedArgs.RegPath] = key.SubPath,
        }, () => RegistryWriter.DeleteKey(key.Root, key.SubPath), ct);

    private async Task<RegistryWriteResult> ApplyAsync(
        string opId, Dictionary<string, string> args, Action inProcess, CancellationToken ct)
    {
        try { inProcess(); return RegistryWriteResult.Done; }
        catch (UnauthorizedAccessException) { /* protected: elevate */ }
        catch (SecurityException)            { /* protected: elevate */ }
        catch (Exception ex)                 { return RegistryWriteResult.Failed(ex.Message); }

        return RegistryWriteResult.From(await shell.RunElevatedAsync(ElevatedRequest.Single(opId, args), ct));
    }
}
