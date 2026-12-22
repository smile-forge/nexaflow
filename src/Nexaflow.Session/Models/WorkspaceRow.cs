namespace Nexaflow.Session.Models;

/// <summary>A row of the workspace list as it was edited, for the saved list to become (<see cref="Services.WorkspaceManager.ApplyRows"/>).</summary>
/// <param name="Saved">The saved workspace the row stands for; null for one not saved yet.</param>
/// <param name="CloneOf">For one not saved yet, the workspace whose settings it starts with; null starts it with none.</param>
public sealed record WorkspaceRow(string Name, string Color, string Icon, Workspace? Saved, Workspace? CloneOf = null);
