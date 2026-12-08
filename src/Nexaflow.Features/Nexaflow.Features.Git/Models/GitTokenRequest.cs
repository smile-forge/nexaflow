using Nexaflow.Features.Git.Services;

namespace Nexaflow.Features.Git.Models;

/// <summary>
/// The one question that can rescue a pull git refused for want of a credential: an access token for the repository's remote —
/// origin when there is one, else the first — named to the person by its host. The token is stored against the remote's URL
/// so later pulls find it on their own.
/// </summary>
/// <param name="RemoteUrl">The remote the token is for, as the credential store keys it.</param>
/// <param name="Host">What the question names: the remote's host, or the URL itself when it is not an absolute URI (an scp-style
/// <c>git@host:path</c>).</param>
public sealed record GitTokenRequest(string RemoteUrl, string Host)
{
    /// <summary>The user name an access token signs in as. Bitbucket's repository, project and workspace access tokens
    /// authenticate as this fixed name, with the token as the password.</summary>
    public const string TokenUserName = "x-token-auth";

    /// <summary>The request for a repository with <paramref name="remotes"/>; null when it has none to pull from.</summary>
    public static GitTokenRequest? For(IReadOnlyList<GitRemoteInfo> remotes)
    {
        var url = (remotes.FirstOrDefault(r => r.Name == "origin") ?? remotes.FirstOrDefault())?.Url;
        if (string.IsNullOrWhiteSpace(url)) return null;

        var host = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
        return new GitTokenRequest(url, host);
    }

    /// <summary>The credential the store keeps for <paramref name="token"/>, as typed — surrounding whitespace dropped.</summary>
    public GitCredential CredentialFor(string token) => new(TokenUserName, token.Trim());
}
