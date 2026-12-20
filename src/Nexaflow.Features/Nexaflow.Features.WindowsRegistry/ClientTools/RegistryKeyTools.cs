using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.WindowsRegistry.Model;
using Nexaflow.Features.WindowsRegistry.ViewModels;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.WindowsRegistry.ClientTools;

/// <summary>What the registry page's key buttons do, for the assistant: make, rename, delete and export a key, delete a value, and
/// import a .reg file. Each is approved first; those on a key go only downward from the key the page is at (as the reading tools do)
/// and take the page to the key they worked on, as the buttons do. An import can write anywhere its file says, so the approval is
/// what holds it.</summary>
internal static class RegistryKeyTarget
{
    /// <summary>Moves the page to the key at <paramref name="relative"/> below the current one (the current one when none is given),
    /// or says why it cannot.</summary>
    public static ToolResult? GoTo(RegistryViewModel vm, string? relative)
    {
        if (!vm.TryResolveDown(relative, out var subPath, out var error)) return ToolResult.Error(error);
        var label = new RegistryKeyPath(vm.CurrentRoot, subPath).FullPath;
        if (!vm.CanReadKey(subPath)) return ToolResult.Error($"There is no readable key at '{label}'.");
        if (!string.Equals(label, vm.CurrentKeyPath, StringComparison.OrdinalIgnoreCase)) vm.NavigateTo(label);
        return null;
    }
}

/// <summary>Mutating: makes a key under the current one (requires approval).</summary>
internal sealed class RegistryCreateKeyTool(RegistryViewModel vm) : IClientTool
{
    public string Name => "registry_create_key";
    public string Description => "Create a subkey under the current registry key and move the view into it.";
    public IReadOnlyList<ClientToolParameter> Parameters => [new("name", "Name for the new key: one name, no backslash.")];
    public ToolSafety Safety => ToolSafety.RequiresApproval;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var name = ToolArgs.Str(arguments, "name") ?? "";
        if (!RegistryKeyPath.IsValidName(name.Trim())) return ToolResult.Error($"'{name}' is not a name a key can have.");
        if (vm.CanReadKey(vm.Current.Child(name.Trim()).SubPath)) return ToolResult.Error($"A key '{name.Trim()}' is already there.");
        return await vm.CreateKeyNamedAsync(name)
            ? ToolResult.Ok($"Created {vm.CurrentKeyPath}", $"Created '{vm.CurrentKeyPath}'.")
            : ToolResult.Error($"Could not create '{name.Trim()}' (declined or access denied).");
    }
}

/// <summary>Mutating: renames a key (requires approval).</summary>
internal sealed class RegistryRenameKeyTool(RegistryViewModel vm) : IClientTool
{
    public string Name => "registry_rename_key";
    public string Description => "Rename a registry key — the current one, or one below it — and move the view to it under its new name. A hive cannot be renamed.";
    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("new_name", "The key's new name: one name, no backslash."),
        new("path", "Optional relative key path below the current key. Omit for the current key.", Required: false),
    ];
    public ToolSafety Safety => ToolSafety.RequiresApproval;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var name = ToolArgs.Str(arguments, "new_name", "name") ?? "";
        if (!RegistryKeyPath.IsValidName(name.Trim())) return ToolResult.Error($"'{name}' is not a name a key can have.");
        if (RegistryKeyTarget.GoTo(vm, ToolArgs.Str(arguments, "path")) is { } refused) return refused;
        if (vm.Current.IsHive) return ToolResult.Error("A hive cannot be renamed.");

        var was = vm.CurrentKeyPath;
        return await vm.RenameCurrentKeyAsync(name)
            ? ToolResult.Ok($"Renamed {was}", $"Renamed '{was}' to '{vm.CurrentKeyPath}'.")
            : ToolResult.Error($"Could not rename '{was}' (declined, access denied, or that is its name already).");
    }
}

/// <summary>Mutating: deletes a key and everything under it (requires approval).</summary>
internal sealed class RegistryDeleteKeyTool(RegistryViewModel vm) : IClientTool
{
    public string Name => "registry_delete_key";
    public string Description => "Delete a registry key below the current one, with every value and subkey under it, and move the view to its parent. A hive cannot be deleted, and the current key cannot be named: name the one to delete below it.";
    public IReadOnlyList<ClientToolParameter> Parameters => [new("path", "Relative key path below the current key.")];
    public ToolSafety Safety => ToolSafety.RequiresApproval;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var path = ToolArgs.Str(arguments, "path");
        if (string.IsNullOrWhiteSpace(path)) return ToolResult.Error("No 'path' provided: name the key below the current one to delete.");
        if (RegistryKeyTarget.GoTo(vm, path) is { } refused) return refused;

        var was = vm.CurrentKeyPath;
        return await vm.DeleteCurrentKeyAsync()
            ? ToolResult.Ok($"Deleted {was}", $"Deleted '{was}'.")
            : ToolResult.Error($"Could not delete '{was}' (declined or access denied).");
    }
}

/// <summary>Mutating: deletes one value of the current key (requires approval).</summary>
internal sealed class RegistryDeleteValueTool(RegistryViewModel vm) : IClientTool
{
    public string Name => "registry_delete_value";
    public string Description => "Delete one value of the current registry key. The key's default value cannot be deleted, only set to nothing.";
    public IReadOnlyList<ClientToolParameter> Parameters => [new("name", "The value's name.")];
    public ToolSafety Safety => ToolSafety.RequiresApproval;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var name = ToolArgs.Str(arguments, "name") ?? "";
        if (name.Length == 0) return ToolResult.Error("The default value cannot be deleted; use registry_set_value to empty it.");
        if (vm.GetValueKind(name) is null) return ToolResult.Error($"Value '{name}' does not exist.");
        return await vm.DeleteValueNamedAsync(name)
            ? ToolResult.Ok($"Deleted {name}", $"Deleted '{name}' from {vm.CurrentKeyPath}.")
            : ToolResult.Error($"Could not delete '{name}' (declined or access denied).");
    }
}

/// <summary>Mutating: writes a key and everything under it to a .reg file (requires approval).</summary>
internal sealed class RegistryExportKeyTool(RegistryViewModel vm) : IClientTool
{
    public string Name => "registry_export_key";
    public string Description => "Export a registry key — the current one, or one below it — with everything under it, to a .reg file. An existing file of that name is replaced.";
    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("file", "The .reg file to write, as a full path."),
        new("path", "Optional relative key path below the current key. Omit for the current key.", Required: false),
    ];
    public ToolSafety Safety => ToolSafety.RequiresApproval;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var file = ToolArgs.Str(arguments, "file", "path_to_file") ?? "";
        if (!Path.IsPathFullyQualified(file) || !file.EndsWith(".reg", StringComparison.OrdinalIgnoreCase))
            return ToolResult.Error("'file' must be the full path of a .reg file.");
        if (RegistryKeyTarget.GoTo(vm, ToolArgs.Str(arguments, "path")) is { } refused) return refused;

        return await vm.ExportCurrentKeyToAsync(file)
            ? ToolResult.Ok($"Exported {vm.CurrentKeyPath}", $"Exported '{vm.CurrentKeyPath}' to {file}.")
            : ToolResult.Error($"Could not export '{vm.CurrentKeyPath}'.");
    }
}

/// <summary>Mutating: merges a .reg file into the registry (requires approval).</summary>
[LocalDiskOnly("a .reg file on this computer, which reg.exe reads")]
internal sealed class RegistryImportFileTool(RegistryViewModel vm) : IClientTool
{
    public string Name => "registry_import_file";
    public string Description => "Import a .reg file into the registry, as the page's Import button does: its keys and values are merged in wherever the file says, and the page shows its key again. Needs the person's approval.";
    public IReadOnlyList<ClientToolParameter> Parameters => [new("file", "The .reg file to import, as a full path.")];
    public ToolSafety Safety => ToolSafety.RequiresApproval;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var file = ToolArgs.Str(arguments, "file", "path_to_file") ?? "";
        if (!Path.IsPathFullyQualified(file) || !file.EndsWith(".reg", StringComparison.OrdinalIgnoreCase))
            return ToolResult.Error("'file' must be the full path of a .reg file.");
        if (!File.Exists(file)) return ToolResult.Error($"There is no file at '{file}'.");

        return await vm.ImportFileAsync(file)
            ? ToolResult.Ok($"Imported {Path.GetFileName(file)}", $"Imported '{file}' into the registry.")
            : ToolResult.Error($"Could not import '{file}' (declined, access denied, or not a valid .reg file).");
    }
}
