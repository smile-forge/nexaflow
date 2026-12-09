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

    /// <summary>The runtime's file system read as places — what a provider whose places it reaches lists with, adding only what is its
    /// own.</summary>
    IFilePlaces Places { get; }

    /// <summary>What every pane reads through: each request handed to the provider owning its path.</summary>
    IFilePaneSource Source { get; }

    /// <summary>A new pane over <see cref="Source"/> — or over this computer only, as <paramref name="reach"/> says — living on the
    /// shell's thread; where it goes first is its host's to say.</summary>
    FilePaneModel CreatePane(FileReach reach = FileReach.Anywhere);

    /// <summary>A place made of rows its host gathers — a search's hits — under <paramref name="label"/>, with the host's columns on
    /// its rows; a row opens as the place it is in opens it.</summary>
    FilePaneRowSet CreateRowSet(string label, IReadOnlyList<FilePaneField> fields);

    /// <summary>A pane over <paramref name="rows"/>, listing them in their host's order until the person sorts them; started at the
    /// set's root.</summary>
    FilePaneModel CreatePane(FilePaneRowSet rows);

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

/// <summary>
/// How far a pane or a picker goes. Everywhere by default: a path it answers with is the runtime's — on this computer, in an
/// archive, in a WSL distro, on a phone — and is read and written through <c>IVirtualFileSystem</c>. A caller that hands the path to
/// Windows' own file calls or to another program asks for <see cref="ThisComputer"/>, is offered only what is on this computer, and
/// is answered with the path Windows names it by.
/// </summary>
public enum FileReach
{
    /// <summary>Every place the runtime reaches.</summary>
    Anywhere,

    /// <summary>Only what is on this computer, named as Windows names it.</summary>
    ThisComputer,
}
