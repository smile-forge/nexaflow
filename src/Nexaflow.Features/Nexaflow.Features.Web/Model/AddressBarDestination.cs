namespace Nexaflow.Features.Web.Model;

/// <summary>Where what was typed in the address bar goes (<see cref="WebAddresses.FromAddressBar"/>): an address, or a search for it.</summary>
/// <param name="Address">The address the browser goes to.</param>
/// <param name="IsSearch">True when the text was taken as words, and <paramref name="Address"/> searches for them.</param>
public sealed record AddressBarDestination(Uri Address, bool IsSearch);
