# Remote locations and shells — v2.0 spec

v2.0 makes every machine you work on a location in Nexaflow: WSL, Linux disks, SMB shares, SFTP and FTP servers and NFS
exports browse, open, search and edit exactly like `C:\`, and PowerShell, SSH and WSL shells open in the terminal at the
folder you are looking at. The assistant works on them under the same rules it has on local files.

Phase 0 lands in 1.9.0; WSL, SMB and SFTP with SSH shells ship in 2.0; FTP, NFS and Linux disks follow in 2.1; cloud
object stores are targeted for 2.2 or 2.3. Where this names a type, check the graph for collisions before introducing
it — the names below were unused when this was written.

## Goals

- One location model: a remote folder is a first-class path in tabs, breadcrumbs, saved tabsets, `?` search, file
  actions, transfers and AI grants.
- Every existing viewer opens a remote file without knowing it is remote.
- A backend is a plug-in behind one contract, so adding the next protocol touches no feature.
- Remote is never slower to start than local: listings stream, nothing blocks the UI thread, everything is cancellable.
- Credentials never touch disk in clear and never reach the assistant.

**Non-goals for 2.0**

- Mounting remote locations as Windows drive letters for other apps.
- Two-way sync or offline copies of a remote folder.
- Cloud object stores (S3, Azure Blob, Google Drive). They are planned for 2.2 or 2.3, and the 2.0 contract is shaped
  to admit them ([Decisions](#decisions)).
- Hosting a server: Nexaflow is a client only.

## What exists, and what stops it carrying remote

The groundwork is real but synchronous and Windows-path shaped, so the first job is to lift it, not to add backends to it.

| Piece | Where | What it gives | What stops it carrying remote |
| --- | --- | --- | --- |
| `IVirtualFileSystem` | `IO.Common/IVirtualFileSystem.cs` | Transparent over archives, `::{id}` mounts and connected locations; async, cancellable members beside the sync ones; breadcrumbs, parent paths, display names and display forms | Features and the shared visuals open, save, list and probe through the async members, and what reads this disk directly is marked `[LocalDiskOnly]`; This PC's own probe of its rows is the one place still reported (`NXIO002`) |
| `VirtualBacking` | `IO.Common/VirtualMount.cs` | Actions ask how a path's bytes are obtained before handing it to a process; `Remote` marks a path on a location, and a location this machine also reaches as Windows folders (WSL) is `PassThrough` | A path on any other location has no materialised copy until the content cache lands, so an action needing a native path is suppressed there |
| `LocationEntry` | `IO.Common/Locations/LocationEntry.cs` | Name, size, modified, hidden and read-only, symlink target, POSIX mode, owner, group, content hash, archive extras | — |
| WindowsFileSystem feature | `Features.WindowsFileSystem` | The browser, This PC, file actions, transfers. Browsing, the tree, the address bar, create, rename and the assistant's file tools go through the runtime's async VFS; file actions are awaitable; copy, move and delete go through the engine, and what the Recycle Bin cannot hold is offered as a permanent delete. A location's rows show each name as it holds it (`FileSystemEntry.ShownName`) and a link's target after its name; Copy path, from a row or a breadcrumb, gives its address (`wsl://Ubuntu/etc`); a distro is a Linux row in This PC. What hands a file to Windows — dragging out, the clipboard, Open With, shell verbs, external programs — asks the runtime's file system for a path Windows opens (`ShellPath`), so a distro's file leaves by its `\\wsl.localhost` path, while a change keeps the location's path | A file on a location Windows cannot reach as a folder has nothing to hand over until the content cache lands |
| `FileTransferEngine` | `IO.Common` | Progress, throughput, ETA, cancel. An item whose ends are both real paths on this disk takes the disk's own path; one with an end only the file system reaches (an archive, a location) goes through `FileTransferRequest.FileSystem` with the same promises | Free-space parking only where the destination is on this disk. Within one location that declares `ServerSideCopy` an unverified copy asks the server (`CopyWithinAsync`) and moves no bytes |
| `IThisPcItemProvider` | `Features.Common/ThisPc` | Every row of This PC is a provider's: the volumes (the file browser's own provider), OneDrive's sync folders; each provider describes its own rows, and connections use the same seam | — |
| `PathScope` | `IO.Common/PathScope.cs` | Assistant reach equals what the user has open; a location's path (`::{id}\…`) is made full within its root and compared as the file system holding it says | The file browser's own tools work in location paths; every other tool gets the browser's grant on a distro as the Windows folder showing it, its names compared as the distro compares them (`GetNameComparison` knows that folder as the location's). A terminal's grant is the folder its shell's host says the shell is in |
| `PseudoConsoleHostService` + `TerminalScreen` | `IO.Terminal` | The ConPTY transport for cmd/pwsh, started by `PseudoConsoleLauncher`, and a VT100 screen buffer sized to the console the shell is shown in | The view is a scrolling list of finished lines, so full-screen programs (vim, htop, tmux) are not drawn |
| `ISecretProtector` | `Session/ConfigManager.cs`, sealed by `IO.Native/Windows/DpapiSecretProtector.cs` | DPAPI protects stored secrets | Per-file, not a credential store with per-host entries |

## Locations and addressing

A remote folder keeps the `::{id}\…` path form mounts already use, so tab state, breadcrumbs and every string-path caller
carry it unchanged; what changes is that a mount can be backed by a provider rather than a real directory.

- **Connection.** A saved, named endpoint: provider kind, host, port, user, root, options, and a credential reference.
  Its `Id` is stable and path-segment-safe and never changes on rename, exactly like `VirtualMount.Id`.
- **Internal path.** `::{connectionId}\home\adam\notes.md`. The `::` prefix guarantees no real Windows path can collide
  and that `File.Exists` answers false without touching the disk.
- **Segment escaping.** POSIX names may hold `\`, `:`, `*`, `?`, `"`, `<`, `>`, `|` or control characters, or end in a
  dot or space. `LocationPath` percent-encodes exactly those characters in a segment — and `%` itself, so decoding is
  never ambiguous — and decodes them at the provider boundary, so the round trip is lossless. A listing through the VFS
    names each entry by its segment, so it combines into a path with `\`; `GetDisplayName` gives the name back as people
    read it.
  - **Names that are no UTF-8.** A POSIX name is bytes: `caf` and a stray `0xE9` is a name Linux holds. `PosixNames` holds
    it in a .NET string with each stray byte as the lone surrogate U+DC80 + byte, as Python's `surrogateescape` does, so
    every byte comes back. The WSL helper's wire carries names this way, and every syscall the helper makes is given the
    exact bytes (`PosixPathMarshaller`): it reads folders with `getdents64` and copies through descriptors, never through
    .NET's file APIs, which decode as UTF-8 and lose them. A segment carries a stray byte as `%uDCE9`, so a path holding one
    is plain text that tab sets and JSON keep. People read it as `caf\xE9.txt`, as `ls -b` shows it, and the display form
    writes it so — with a backslash in a name as `\\` — and reads it back exactly. WSL's file server shows such a name with
    U+FFFD and cannot open it, so it has no native path: it is read and written through the helper (`WslOp.Read`,
    `WslOp.Write`). A program the helper runs gets its folder and arguments as `printf %b` escapes that an `sh` trampoline
    makes exact again, a shell starts in such a folder the same way, and a dropped file is typed as the shell's own
    `printf` of its name, since no keystroke types a stray byte.
- **Case.** Each provider declares whether its names are case-sensitive. Comparisons (selection, `PathScope`, dedup of
  open tabs) ask the location, never `StringComparison.OrdinalIgnoreCase` directly.
- **Display form.** People and the assistant see a URI: `sftp://adam@nas/home/adam/notes.md`, `wsl://Ubuntu/home/adam`,
  `smb://nas/share/docs`. `IVirtualFileSystem.GetDisplayPath` produces it, `TryParseDisplayPath` reads it back for the
  address bar, so typing or pasting one opens it, and `GetDisplayName` / `GetBreadcrumbs` label each segment by its name.
  A viewer is titled by `GetDisplayName`. A crumb says which place it stands for (`PlaceContent`), and the shell draws it
  through the runtime's display filters (`IBreadcrumbDisplayFilter`), each restating the places it knows: this computer's
  in `Features.WindowsFileSystem`, a distro's in `Features.Wsl` (`wsl://Ubuntu/etc`, each name as Linux has it, copied as
  that address). A backend with a display form of its own brings its filter with its feature.
- **A location Windows can already reach keeps its Windows path too.** A provider that implements
  `ILocationNativePaths` names the folders its root is reachable as — `\\wsl.localhost\Ubuntu` and `\\wsl$\Ubuntu` for
  `::wsl-ubuntu`. Typed or pasted, such a path opens the location (`TryToVirtual`); a file there is fully on disk
  (`PassThrough`), so a reader that needs a path of its own is handed the Windows one with no copy; and a name Windows
  cannot hold maps to the one the share shows. The provider adds what Windows lacks — POSIX metadata, a native shell,
  faster listing — not a second name.

## The provider contract

A backend implements one async contract in `Nexaflow.IO.Common.Locations`, and `IVirtualFileSystem`'s async members
route a `::{id}` path to it; features keep talking to the VFS only.

```csharp
public interface ILocationProvider            // one per protocol, discovered by reflection
{
    string Kind { get; }                       // "sftp", "smb", "wsl", …
    LocationCapabilities Capabilities { get; }
    ValueTask<ILocationSession> ConnectAsync(ConnectionProfile profile,
        ICredentialSource credentials, CancellationToken ct);
}

public interface ILocationSession : IAsyncDisposable          // paths are the provider's: /home/adam/notes.md
{
    IAsyncEnumerable<LocationEntry> EnumerateAsync(string path, CancellationToken ct);
    ValueTask<LocationEntry?> GetEntryAsync(string path, CancellationToken ct);
    ValueTask<Stream> OpenReadAsync(string path, ReadIntent intent, CancellationToken ct);
    ValueTask<ILocationWrite> BeginWriteAsync(string path, WriteMode mode,
        LocationEntry? expected, CancellationToken ct);       // expected: the version read, checked at commit
    ValueTask MoveAsync(string from, string to, bool replace, CancellationToken ct);
    ValueTask CopyWithinAsync(string from, string to, bool replace,
        CancellationToken ct);                                // ServerSideCopy only; the default says it cannot
    ValueTask DeleteAsync(string path, bool recursive, CancellationToken ct);
    ValueTask CreateDirectoryAsync(string path, CancellationToken ct);
    ValueTask<LocationSpace?> GetSpaceAsync(string path, CancellationToken ct);   // the volume's file system and room; null by default
    ILocationWatch? Watch(string path, bool recursive);          // null when Capabilities lacks Watch
    ILocationShell? Shell { get; }                               // a shell on the same host, if any
}

public interface ILocationSessionSource                          // the pool, per connection
{
    ValueTask<ILocationSession> GetSessionAsync(CancellationToken ct);
}
```

- **One file system per runtime.** Sessions belong to a `WorkspaceRuntime`, so each runtime has its own
  `LocationFileSystem` (`WorkspaceRuntime.Vfs`): the shared `VirtualFileSystem` for real, archive and mounted paths,
  plus a `LocationMount` per connected location that routes `::{connectionId}` to its `ILocationSessionSource`.
    `FeatureManager` injects it for an `IVirtualFileSystem` constructor parameter; `VirtualFileSystem.Instance` cannot
    see a runtime's locations, so a feature never reaches for it. `WorkspaceRuntime.Locations` mounts the workspace's
    connections there and follows them as they are saved or removed, or as the window switches workspace.
  - **Backends are found by their assembly.** The feature catalog sweeps `Nexaflow.IO.Location.*.dll` beside the features,
    and each backend registers in `LocationProviderRegistry` as its assembly activates, or when a runtime asks for them
    before it mounts its connections. A connection no backend reaches is mounted nowhere, and says why.

- **Some locations are found, not saved.** A backend that implements `ILocationDiscovery` lists the locations on this
  machine — WSL lists each installed distro from the `Lxss` registry key and watches it. `DiscoveredLocations` keeps
  what every such backend finds, and each runtime mounts it beside its workspace's saved connections; a saved one keeps
  its id, and nothing found is written to a workspace.
- **Pages see locations through `ILocationDirectory`**: the mounted locations — id, label, kind, root, capabilities,
  display form — and the connections that could not be mounted, with why, read without touching the network. This PC
  lists them through `LocationThisPcProvider`. What a location is doing (`ConditionAsync`) and the room on its root's volume
  (`SpaceAsync`) are asked off the UI thread and never start it: the room is asked of the live session, or of one opened to a
  location its backend says is running (`ILocationActivity`), and the last reading stands once that session idles out, so This
  PC never keeps a location running. A distro's row reads as a volume's — its root's file system and how full it is, which
  the helper reads with `statvfs` and the mount table (`WslOp.Space`).

- **Async first, all the way down.** Every member takes a `CancellationToken`. Listing is an `IAsyncEnumerable` so a
  50,000-entry folder paints its first rows at once, as Windows Search hits stream.
- **Sync members refuse a remote path.** `IVirtualFileSystem`'s sync IO members keep serving real, mounted and archive
  paths and throw a typed `LocationRequiresAsyncException`, naming the member, on a remote one. The pure path members
  (`GetParentPath`, `GetBreadcrumbs`, `GetBacking`, …) stay sync and serve every path. Each blocking member carries
  `[BlocksOnIo(nameof(…Async))]`, and `Nexaflow.Analyzers.Io` reports a call to one from a feature or the shared
  visuals (`NXIO001`, naming the member to await) and any `System.IO` that reaches the disk itself (`NXIO002`). Code
  that only ever touches this machine's own disk — settings, caches and stores under the app's data folders — is
    marked `[LocalDiskOnly("where its files are")]`, and a mark with no reason is an error (`NXIO003`). Every feature
    call site is on the async members or carries the mark. [testing.md](testing.md#how-a-feature-reaches-a-file-nxio001nxio003)
    has the detail.
  - **A reader that needs a path of its own asks for one.** `MaterializeFileAsync` hands a reader that can only open a file
    by path — video and audio playback, 3D models, fonts, the Executable inspector, Open with — a path on this disk holding
  the file's bytes: a real or mounted path as it is, an archive entry extracted to a temp copy, a file on a location
    this machine reaches as Windows folders by that path. A file on any other location has no copy on this disk until the
    content cache lands, and is refused with `NotSupportedException`. `ResolveOnDisk`
    answers without IO where on this disk a file wholly is, or null — what a sidecar, a content probe or a Windows API is
    given.
- **What is offered on a location is decided by name.** The action strip, a context menu and the folder viewlets are
  built synchronously, so the rules that read content — a magic-number file type, a folder's contents globs, a
  companion beside a file — read only what the file system resolves to this disk (`FileSubject.LocalFile`). On a
  location a file is matched by its extension and a folder by its name.
- **Reads say what they need.** `ReadIntent` is `Sequential`, `Random` or `Whole`. A provider with ranged reads (SFTP,
  SMB, FTP `REST`) returns a seekable stream that fetches blocks on demand, so a 4 GB log or a PDF opens at its first
  page. One without spools to the cache and returns the cached file.
- **Writes are atomic where the protocol allows.** `BeginWriteAsync` writes to a sibling temp name and renames on
  commit, so a dropped connection never leaves half a file; without a rename it commits as one whole upload. `WriteMode`
  distinguishes create, replace and append. A write given the entry it read refuses to commit with `Conflict` when the
    target is no longer that version — the check behind conflict-checked saves. Inside an archive the bytes are gathered
    and the archive rewritten in one piece at commit.
  - **A write carries permission bits to a file it makes.** `BeginWriteAsync` takes the bits a new file is given, and a
    transfer fills them from the source's `LocationEntry.Mode`, so a file copied between locations keeps its own — a
    private key stays private, a script runnable. They are on the hidden temp before its first byte, with only the
    owner's write added while it is written, and exact before the rename, so the file is never readable wider than asked.
    A file the write replaces keeps its own bits, as a save over it does, and so does a server-side copy over one. Only
    the bits travel: owner and group are the copier's, since users differ from one machine to the next. This disk and an
    archive keep none, so a file from them takes the location's defaults.
- **`LocationEntry` carries more than `VirtualEntry`:** POSIX mode, owner and group, symlink target, hidden and read-only
  flags, and an optional content hash when the server offers one. `VirtualEntry` stays the archive model; an archive
  entry listed through the async VFS carries its archive facts in `LocationEntry.Archive`.
- **Capabilities are flags the UI reads, not errors it discovers:** `RandomRead`, `AtomicRename`, `Watch`, `Symlinks`,
  `Permissions`, `ServerSideCopy`, `CaseSensitive`, `Shell`. A file action whose need is missing is hidden, as
  `VirtualBacking` hides actions for archive entries.
- **`VirtualBacking.Remote`.** An action that would hand the path to an external process gets a materialised copy
  or is suppressed — the rule that protects archive entries, read through `IsFullyOnDisk`. Until the content cache
    lands such an action is suppressed, and a remote file is not browsed as an archive: archive work runs over local
    bytes, so the archive members refuse a remote path.
  - **An archive on a location Windows reaches as a folder** is browsed, read and described through that folder. Every
    change to one — an entry written, files added, the archive made or remade — is made on a local copy and put in place
    through the location, so it keeps its permissions. What is extracted into a location is written through it entry by
    entry (`ArchiveEntryPlacement`), each under the archive's own name, and an archive made of a location's files names each
    as the location does, though Windows shows a name it cannot hold mapped. An entry is not removed, moved or made a folder
    inside an archive, there as on this PC.
  - **A change made with Windows' own tools is not offered on a location.** `PassThrough` says where a file's bytes can be
    read, not that Windows may change them there. A file action, folder action or viewlet that changes files with Windows'
    own calls or tools — mounting a disk image, removing an image's edits, the AI summary — declares
    `RequiresLocalFolder` and is not offered on a location, named by its path or by its Windows folder's. A viewlet whose
    tools can run on the location's own host — Git, .NET — declares `RunsOnLocationHost` instead, and is offered on a
    location whose host runs programs ([Folder viewlets work remotely](#viewers-search-and-the-assistant)). A page that writes
    with a Windows library shows what it reads and offers no change there: an audio file's tags are read-only in a distro.
    An image edited in a distro keeps its edits while it is open, with no sidecar to hold them, and Save writes them into
    the file.
- **Errors are one typed family** (`LocationException` with `NotFound`, `AccessDenied`, `Disconnected`, `AuthFailed`,
  `HostKeyChanged`, `Conflict`), so every page reports a dropped share the same way.

## Connections and credentials

Connections are saved per `Workspace`, sessions live per `WorkspaceRuntime`, and secrets live only in Windows Credential
Manager; none of this needs admin rights.

| Thing | Scope | Stored |
| --- | --- | --- |
| `ConnectionProfile` (kind, host, port, user, root, options) | per `Workspace`, beside provider configs | `Contexts\<name>\connections\config_<version>.json`, through `ConfigManager` like every per-workspace config, so it migrates the same way |
| Secret (password, key passphrase) | per user | Credential Manager (`ISecretStore`, on Windows `CredentialManagerStore` in IO.Native): target `nexaflow:{connectionId}` for the password, `nexaflow:{connectionId}:keypassphrase` for a key's passphrase, via `CredWrite` / `CredRead` / `CredDelete`; removing the connection deletes them |
| SSH host keys | per user | `%USERPROFILE%\.ssh\known_hosts`, read and appended, so OpenSSH and Nexaflow agree |
| Live `ILocationSession` | per `WorkspaceRuntime` | memory only, in the runtime's `LocationSessionPool`, counted by the sets that hold it like provider instances |

- **One session per connection, shared.** The browser, a viewer, a transfer and a terminal on the same host share one
  session through the runtime's `LocationSessionPool`, modelled on `ProviderManager.AcquireProviderSet`. An entry is keyed
  by everything that decides the endpoint — the connection less its label, so a rename keeps the session — and held by
  the `LocationSet` the runtime has mounted, the fresh set acquired before the old one is released. A session connects on
  first use, closes once it has been idle for ten minutes with no operation, stream, write, watch or terminal still open,
  and is let go when its link drops, so the next use reconnects.
- **Asking the person.** `ICredentialSource` is the stored secrets plus `ICredentialPrompt`, the questions only the person
  can answer: a password not stored, a 2FA code, a host key never seen. The prompt dialog ships with the first backend
  that asks one; until then `StoredCredentialSource` has nobody to ask, and a sign-in that must ask fails with
  `AuthFailed` saying so.
- **SSH auth order:** the Windows OpenSSH agent, then Pageant, then key files named in the profile or `~/.ssh/config`,
  then keyboard-interactive (passwords and 2FA prompts). `~/.ssh/config` host aliases are read, so `ssh nas` and the
  connection named `nas` are the same thing.
- **Host keys:** an unknown key asks once and shows the fingerprint; a changed key is refused with `HostKeyChanged` and no
  button to accept it in the same dialog.
- **SMB** authenticates through Windows (`WNetAddConnection2`), so a share reachable in Explorer needs no Nexaflow
  credential.
- **The assistant never sees a secret and never creates a connection.** It lists connections by label and opens paths on
  ones the user has connected, held by `PathScope` like any other path.

## Backends

Each backend is its own assembly, `Nexaflow.IO.Location.<Kind>`, referencing `IO.Common` — and `IO.Terminal` where its
shell runs in this computer's ConPTY, as WSL's does — and its own packages, as the Compressed codec backends do.

| Backend | Phase | Built on | Ranged read | Watch | Shell | Main risk |
| --- | --- | --- | --- | --- | --- | --- |
| WSL | 1 | `\\wsl.localhost` for bytes; `Nexaflow.WslHelper`, run with `wsl.exe -d <distro> --exec`, for listings, POSIX metadata, renames, inotify and programs | yes | inotify via the helper | `wsl.exe` in ConPTY, bash and zsh through a shim that marks prompts (OSC 133), links the shell's `/proc/<pid>/cwd` for the helper to read and writes its variables at each prompt | 9P listing is slow on big folders, so the helper lists |
| SMB | 1 | Windows' SMB client through UNC paths | yes | `ReadDirectoryChangesW` over SMB | none | Credentials, This PC rows and the async path |
| SFTP | 2 | SSH.NET (MIT) | yes | polling, adaptive | SSH shell on the same session | Polling cost on busy folders |
| FTP / FTPS | 3 | FluentFTP (MIT) | yes, `REST` | polling | none | Servers that lie about listings; `MLSD` first, `LIST` parsing as fallback |
| NFS | 4 | Windows' NFS client | yes | polling | none | The client is an optional Windows feature that needs admin to add; Nexaflow uses it where present and explains how to add it where not |
| Linux disks (ext4, btrfs) | 4 | `wsl --mount` through `PrivilegeBridge`, then the WSL provider | yes | via WSL | via WSL | Elevation once per mount, which the bridge handles |

WSL and SMB go first because Windows already reaches their bytes, so they prove the async VFS, POSIX metadata and This PC
rows without a new protocol. SFTP is the headline and lands second.

## Shells

The terminal opens a shell on whatever host the current folder lives on, through one transport contract, and draws
full-screen programs, because over SSH that is half of what people run.

- **The console is the console; the AI bar is judged.** A line typed in a terminal is always the shell's. A line typed in
  the AI bar over one is a command (runs, no model), a request (the assistant's) or unclear (the Disambiguation model is
  asked, and it runs only on its yes) — `CommandClassifier.JudgeLine`. What a shell runs by name is its launcher's to
  say (`ITerminalLauncher.ListCommandsAsync`): WSL reads the distro's login PATH, and a wrapping launcher passes it on.
- **`ITerminalTransport`** (`IO.Common/Terminal`, beside the location contracts that hand one out) sits under the
  terminal view-model: bytes in, bytes out, resize, interrupt, end the foreground program, exit. What a transport
  raises before anyone listens is held for the first listener, so the shell's first words are never lost. An
  `ITerminalLauncher` hands a transport over running: `PseudoConsoleLauncher` starts `PseudoConsoleHostService`, the
  ConPTY transport, and `ILocationSession.Shell` is the launcher for a location's host, where an SSH channel with a
  `pty-req` is the second transport. The view-model decodes output with one stateful UTF-8 decoder, since chunks split
  code points, holds what is typed before the shell is there, and tells the shell the size the console has room for.
- **Shell profiles are discovered, not configured.** cmd, Windows PowerShell, `pwsh` if installed, each WSL distro from
  `wsl.exe --list`, each saved SSH connection and each `Host` in `~/.ssh/config`. A profile can set its starting folder,
  environment and colours.
- **Each host's shell is its own feature.** They share the terminal — the engine (`Nexaflow.Terminal`), the surface
  (`Visuals.Avalonia.Terminal`) and a shell's life in `IO.Terminal` (`TerminalSession`, the dialects, `TerminalShellRoute`,
  `ShellVariables`, the assistant's runs and their words) — never a page: the Console is cmd on this computer
  (`TerminalShellRoute.ForThisComputer`, Cmd Here, offered on no location), the WSL shell (`Features.Wsl`) a distro's
  own (`ForLocationShell`, Shell Here, offered on a mounted distro), and an SSH shell will be a feature of its own. Each
  feature's AI-bar handlers serve only its own terminal (`TerminalQueryHandler`, `TerminalKeyHandler`).
- **Shell integration keeps browser and terminal in step.** OSC 133 marks prompts and command output, so the assistant
  can be given one command's output rather than the scrollback. Where the shell is, is asked of its host
  (`ITerminalTransport.GetWorkingDirectoryAsync`): cmd's own current folder, read from its process, and a distro shell's
  `/proc/<pid>/cwd`, read by the helper. Output is only the cue to ask, with a heartbeat for output that swallows the
    prompt, so `cd` can move a linked browser and sets what the assistant may reach. OSC 7 and the folder in a prompt are
    never believed: any file printed can carry them.
  - **A shell's page describes the machine the shell runs on.** The path bar shows the folder as the shell names it
    (`TerminalShellDialect.ShowPath` — `/home/adam` in a distro), the Files tab lists it through the runtime's file system,
    and a file dropped on the terminal or its AI bar is given as the shell's own path (`FormatPathWord`). Its variables are
    its host's (`ITerminalTransport.ShellEnvironment`): in a distro the shim writes `env -0` to a file beside its folder link
    at each prompt (Live), and the user's login shell is started on its own to print a new shell's (Startup). An edit is an
    `export` in the running shell, or a line kept for new shells in the startup file that login shell reads, between
    Nexaflow's own marks and written through the location. cmd's are this computer's, kept for the session, the Windows user
    or the machine.
- **Full-screen programs get a grid view (2.0, phase 2).** `TerminalScreen` keeps a correct VT100 grid; when a program
  switches to the alternate screen buffer (vim, htop, less, tmux), the view draws that grid with cursor, colours and mouse
  reporting, and returns to the line view when it leaves. This is the largest single piece of new UI in 2.0.
- **PowerShell remoting rides SSH.** `pwsh` over SSH is an SSH profile whose command is `pwsh`; WinRM is out of scope.
- **A shell's host runs programs too, with no terminal.** `ILocationShell.RunProgramAsync` runs one program to its end —
  found on the host's login `PATH`, its arguments handed over whole with no shell reading them, nothing on its stdin — and
  streams what it writes, stdout and stderr apart, through `ProgramOutput`, so every backend reports the same lines;
  cancelling ends it and what it started. A feature reaches it through `IVirtualFileSystem.GetProgramHost(folder)`, read
  without the network, which takes the file system's paths — the location's or the Windows folder's — and maps them with
  `HostPathOf` and `PathOnLocation`; a folder of this PC gets none, and runs its own. WSL runs programs in its helper
  (`WslOp.Run`), in the environment a login `sh` sets, skipping the Windows folders WSL appends under `/mnt`, so `git`
  is always the distro's.

## Viewers, search and the assistant

Viewers never learn a file is remote: they get a stream from the VFS and a save that goes back through it, and the cache
and grants do the rest.

- **One content cache** under `%LOCALAPPDATA%\Smile\nexaflow\cache\locations\{connectionId}`, keyed by path plus modified
  time, size and server hash when offered. Ranged reads fill it block by block; a whole-file read fills it once.
  Size-capped with least-recently-used eviction, cleared per connection from Options.
- **Save is conflict-checked.** Before a write commits, the provider re-reads the entry; if it changed since the viewer
  opened it, the save stops with `Conflict` and offers compare, overwrite or save as. The same check protects edits the
  assistant makes.
- **Anything that needs a native path** (video playback, Open with, anything run as a process) receives a materialised
  cache path through `VirtualBacking.Remote`, as archive entries do.
- **`?` search on a remote folder** runs on the server where it can — `grep -rn` or `find` over the SSH or WSL shell,
  streamed back as hits. Where it cannot (FTP, SMB without an index), Nexaflow walks and reads files itself, the fallback
  used for unindexed local folders, with the same offer-first prompt.
- **Folder viewlets work remotely.** Git and .NET are found by a folder's name and contents, read through the Windows
  folder a location is shown as, and are offered by either name of the folder on a location whose host runs programs
  (`LocationCapabilities.Shell`) — `IFolderViewlet.RunsOnLocationHost` says so, and the registry asks the location, so the
  next backend with a shell gets them unchanged. There the viewlet takes the folder's `IProgramHost` and runs the host's
  own `git` and `dotnet` on the host's paths: status is git's answer there, so a script committed runnable reads clean;
  pull, switching branch, restore, build, run, test and clean write as the host writes; removing a worktree moves its folder
  aside and deletes its registration through the location, and the host's git deletes its branch. `IGitWorkingCopy` is the
  seam — `LocalGitWorkingCopy` on this PC, `HostGitWorkingCopy` on a location. The assistant there gets what the host's git
  answers — status, diffs and worktrees — and not the history tools, which read a repository in process: LibGit2Sharp
  refuses one another account owns, as a distro's is to Windows. A pull on a location uses the host's own credentials, and
  is never offered a token for Windows' store.
- **Assistant grants are location-aware.** `PathScope` compares through the location, so case sensitivity and escaping are
  the provider's, and a grant on `::{nas}\srv\app` never reaches `::{nas}\srv`. Pages holding a remote path add the host
  to the high-risk check that asks before context leaves the PC, so a folder on a work server is not sent to a cloud
  model by surprise.
- **Transfers are VFS to VFS.** `FileTransferEngine` copies between any two locations, server-side when both ends share a
  session and the capability allows, keeping its progress, throughput, ETA and cancel.

## Performance and failure

A remote location feels local because nothing waits on the network in front of the user, and a dropped link costs a
reconnect, never lost work.

- **Nothing on the UI thread touches the network.** Listings stream in pages of a few hundred rows into the virtualised
  file list; metadata not yet shown (icons by content, Git status) is fetched for visible rows only.
- **Listings are cached and revalidated.** Re-opening a folder shows the cached listing at once and replaces it when the
  fresh one arrives; a watch or the poll keeps it current.
- **Polling adapts.** Without notifications, a visible folder polls every few seconds, a hidden one stops, and an unchanged
  one slows down. Intervals are set from measurement in phase 2.
- **Reconnect is automatic and visible.** A dropped session shows a bar on the affected tabs, retries with backoff, and
  re-opens streams at their offset where ranged reads allow. Unsaved edits stay in the editor and save when the link is
  back.
- **Every operation is cancellable** and reports through the progress shown above the tree for long copies, moves and
  deletes.
- **Latency is a test input.** Test servers run behind an injected delay (for example 80 ms and 250 ms round trip), so
  regressions in perceived speed show in CI rather than on a user's VPN.

## Release slicing and testing

| Release | Phase | Scope |
| --- | --- | --- |
| 1.9.0 | 0 · Foundation | Async VFS, analyzer, location registry, connections, terminal transport — no user-visible feature |
| 2.0 | 1 · WSL and SMB | Async listing, POSIX metadata and This PC rows on paths Windows can reach |
| 2.0 | 2 · SFTP and SSH | SSH.NET sessions, SSH shells, full-screen terminal grid, remote `?` search |
| 2.1 | 3 · FTP and FTPS | FluentFTP, `MLSD` listings with `LIST` as fallback, polling watch |
| 2.1 | 4 · NFS and Linux disks | Windows' NFS client; ext4 and btrfs through `wsl --mount` and the privilege bridge |

Each phase is usable on its own, so the 2.0 date can slip phase 2 without stranding phase 1.

**Testing**

- **Contract suite.** One set of tests every `ILocationProvider` passes (listing, ranged reads, atomic write, rename,
  delete, conflict, cancel, reconnect), run against each backend, so a new protocol is proven by the same bar.
- **Real servers in containers** — OpenSSH, vsftpd, Samba and an NFS server, with latency injected — in a
  `Tests.IO.Locations` suite. They are the fixtures; WSL is the dogfood location. WSL tests run on Windows runners only.
- **`ArchitectureRulesTests.Location_backends_reference_only_IO_Common_and_IO_Terminal`** holds every
  `Nexaflow.IO.Location.*` assembly to `IO.Common`, `IO.Terminal` and its own packages. A backend in the tree that the architecture suite does not reference
  fails the rule, and with no backend at all it reports that nothing was checked.
- **Journeys** for connect, browse, open, edit and save, open terminal here, and a dropped connection, so every new
  AutomationId is named by one.

**Product tree.** The capability lives under Common / Shared: `io-vfs-async` and `io-locations` (the provider contract,
location paths, the runtime file system, the backends registry, connections and credentials, and the session pool)
beneath `iocommon-vfs`, with a node per backend and the grid view added as each lands; the terminal transport is
`ioterm-transport` under `io-terminal`. The use cases — connect, browse, open terminal here — get a
`locations` node under `features` with the first backend a person can reach. Each is snaplinked to its code as it lands
and committed in the branch's pending file.

## Changes go through the location

A native path is for readers: a save, copy, move or delete of a location's file goes through the location, whether it is
named by the location's path or by the Windows folder showing it (a paste from Explorer, a cut from here, an editor that
opened it by that folder) — Windows replaces no file there, and a file it moves over another takes none of its
permissions. The Recycle Bin is never offered for one, and a name Windows would trim, or one that is no UTF-8, has no
native path.

## Decisions

| Question | Decision |
| --- | --- |
| When phase 0 lands | In 1.9.0, alongside the polish work |
| Where connections live | Per `Workspace`, beside provider configs |
| Full-screen terminal grid | In 2.0, as part of phase 2 |
| NFS client | Windows' NFS client where installed, and say so when it is not; a managed client only if users ask |
| Cloud storage (S3, Azure Blob, others) | Targeted for 2.2 or 2.3, so the 2.0 contract admits it |
| Test fixtures | Containerised OpenSSH, Samba, vsftpd and NFS servers; WSL is the dogfood location |

**What the cloud decision asks of the 2.0 contract.** Object stores have no real folders, no atomic rename, no ranged
writes, and listings that can lag a write. So `AtomicRename` and `Watch` are optional capabilities, a provider may report
folders it synthesises from key prefixes, and `BeginWriteAsync` commits as a whole-object upload when there is no rename.
Nothing else in 2.0 changes for it.
