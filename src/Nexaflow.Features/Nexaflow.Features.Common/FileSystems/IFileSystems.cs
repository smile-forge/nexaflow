using Nexaflow.FilePane;

namespace Nexaflow.Features.Common.FileSystems;

/// <summary>
/// The workspace runtime's file-system providers, as one: each path answered by the provider that owns it. What a feature
/// lists, opens, addresses, hands to Windows or copies goes through here, so it means what the place it is on says it means.
/// </summary>
public interface IFileSystems
{
    /// <summary>Every provider, highest <see cref="IFileSystemProvider.Order"/> first.</summary>
    IReadOnlyList<IFileSystemProvider> Providers { get; }

    /// <summary>The provider that owns <paramref name="path"/>.</summary>
    IFileSystemProvider ProviderFor(string path);

    /// <summary>What every pane reads through: each request handed to the provider owning its path.</summary>
    IFilePaneSource Source { get; }

    /// <summary>A new pane over <see cref="Source"/>, living on the shell's thread; where it goes first is its host's to say.</summary>
    FilePaneModel CreatePane();

    /// <inheritdoc cref="IFileSystemProvider.AddressOf"/>
    string AddressOf(string path, FileAddress use);

    /// <inheritdoc cref="IFileSystemProvider.HandOverAsync"/>
    ValueTask<string?> HandOverAsync(string path, CancellationToken ct = default);

    /// <summary>What copying or moving <paramref name="sources"/> into <paramref name="destinationFolder"/> takes, both ends of
    /// every item asked.</summary>
    FileTransferTerms TransferTerms(IReadOnlyList<string> sources, string destinationFolder);

    /// <inheritdoc cref="IFileSystemProvider.CanRecycle"/>
    bool CanRecycle(string path);

    /// <inheritdoc cref="IFileSystemProvider.NameRefusal"/>
    string? NameRefusal(string folder, string name);
}
