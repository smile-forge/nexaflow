namespace Nexaflow.Features.Web.Model;

/// <summary>A page in the workspace's <see cref="WebHistory"/>: its address, its title as last seen, when it was last visited and how often.</summary>
public sealed record WebVisit(Uri Address, string Title, DateTimeOffset LastVisited, int Visits);
