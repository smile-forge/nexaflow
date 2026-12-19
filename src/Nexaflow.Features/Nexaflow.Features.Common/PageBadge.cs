namespace Nexaflow.Features.Common;

/// <summary>
/// Something a page is doing that its tab says at a glance, after its title — sound playing, or held back: an icon, as
/// <c>IconRef</c> text, and the words it stands for, which are the badge's tooltip and what a screen reader hears.
/// </summary>
public sealed record PageBadge(string Icon, string Description);
