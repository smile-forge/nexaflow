# File systems and the file pane

Everywhere the app lists files — the file browser, an archive's or a disk image's entries, search results, the file and
folder pickers, the console's files panel — it lists them in one **file pane**, over one **router** that hands each path
to the **provider** that owns it. What a place *means* — what "open", "copy path", a hand-over to Windows or a copy to and
from it are there — is its provider's; what a page *does* with what it lists is the page's. Neither knows the other.

```
 page / picker / panel ──► FilePaneModel ──► IFilePaneSource ──► IFileSystems (RuntimeFileSystems, per runtime)
   (IFilePaneCommands)     (Nexaflow.FilePane)                       │  ProviderFor(path), highest Order first
                                                                     ├── this-pc   ThisPcFileSystemProvider      (WindowsFileSystem)
                                                                     ├── phone     PortableDeviceFileSystemProvider (PortableDevices)
                                                                     ├── wsl       WslFileSystemProvider          (Wsl)
                                                                     └── windows   WindowsFileSystemProvider      (WindowsFileSystem, owns the rest)
                                                                              each reads through IFilePlaces (VfsPlaces, Session)
```

## The pane — `Nexaflow.FilePane` and `Nexaflow.Visuals.Avalonia.FilePane`

`FilePaneModel` is toolkit-free: where it stands (`Location`, `Navigation` — back, forward, up, the crumbs), what it lists
(`Listing` — layouts Details, List and Outline; sorting with folders first, files first or as listed; the outline's levels
opened, shut and revealed; and an arrangement the page hands it, `IFilePaneArrangement`, whose headings and stacks are
shown in `Shown` over the place's own `Entries` until the reader chooses a column),
and what narrows it (`RowFilter`, `Narrowing`, folders or files only, `ShowFoundAsync` for a
search's hits). `FilePaneView` draws it — the list, the tree, the breadcrumb, the columns a place adds — and every pane in
the app is that view.

A row is a `FilePaneItem`: its path, name, size, times and POSIX facts, a `Mark` beside its name (`FilePaneMark` — a glyph,
a tip and a `FilePaneTone`), a `Standing` (tentative, withdrawn) and `Facets`, the values of the columns its place adds
(`FilePaneField`, placed `Leading`, `AfterName` or `Trailing`; a sortable value is a `FilePaneMeasure`).

What a pane's host does with the rows is an `IFilePaneCommands` it sets on the model: the menus, what a drag out carries,
rename in place, and an open the host claims — a picker choosing, an archive page extracting. Whatever the host leaves, the
pane opens as the row's place opens it.

## The router — `IFileSystems`

Each runtime has one (`IShellServices.FileSystems`, built by Session as `RuntimeFileSystems`). It finds its providers in the
feature catalog (`FeatureManager.GetFileSystemProviders`) and asks, for every path, the highest-`Order` provider that
`Owns` it. It makes panes:

| Call | What it is |
|---|---|
| `CreatePane()` | A pane over every place the runtime reaches — the default. |
| `CreatePane(FileReach.ThisComputer)` | A pane over what `IsOnThisComputer` says Windows reaches by a path — a picker whose answer goes to another program. |
| `CreateRowSet(label, fields)` + `CreatePane(rows)` | A place made of rows the host gathers (`FilePaneRowSet`, scheme `rows:`) — search results; each row opens as its own place opens it. |

and answers what the rest of the app asks of a path: `AddressOf` (shown, copied, or for a shell), `HandOverAsync` (a path
Windows can open, or a copy fetched to this computer), `TransferTerms` (both ends of every item of a copy or move asked:
a refusal, or that each file be read back and checked), `CanRecycle`, `NameRefusal`.

## Providers — `IFileSystemProvider`

A provider lives in the feature its places belong to, and owns them by their path:

| Provider | Feature | Owns | Says |
|---|---|---|---|
| `this-pc` | WindowsFileSystem | This PC itself | The places every `IThisPcItemProvider` lists; the pane's home. |
| `phone` | PortableDevices | `::wpd-…` | Not on this computer; named as the device names it (`Galaxy S21\Internal storage\DCIM`); handed over as a copy; every copy checked; deleted for good. |
| `wsl` | Wsl | a mounted distro's places | On this computer, handed to Windows by the distro's `\\wsl.localhost` share; named as Linux names them (`wsl://Ubuntu/home/adam`), a shell given the Linux path (`/home/adam`); deleted for good. |
| `windows` | WindowsFileSystem | everything else | Drives, shares, archives and images browsed as folders, mounts, and any location no feature answers for; a removable drive's copies checked; the Recycle Bin where the disk has one. |

A provider reads through `IFilePlaces` (`shell.FileSystems.Places`, Session's `VfsPlaces`): the runtime's file system read
as places — a folder opened, its rows listed with what the listing knew (cloud state, an archive entry's packed size), the
child folders, parent, crumbs and watch — and adds only what is its own: a column, a mark, a meaning. A file opens one way wherever it
is: a provider hands its opens to `IFileOpener`, which WindowsFileSystem serves (`MappedFileOpener`) — an archive browsed in place, anything
else as the file map says. A feature with a provider of its own also lists its places in This PC (`IThisPcItemProvider`: a distro's
Linux row, a phone's); This PC's generic location rows are only for the places the `windows` provider answers for. Those rows come
once the page has drawn, when their feature has loaded, and a thin line across the top of the list says so until then; a tab
restored inside a place such a feature publishes waits for it (`FileSystemFeatureRegistry.WaitsForPlaces`). A provider for a new
kind of place — a Linux file system on a Linux build, another device — is a class implementing `IFileSystemProvider` in its
feature, owning its paths, with an `Order` above `windows`; nothing else changes.

## Places and locations

A place that is not a Windows path is a **location** (`ILocationProvider` in an `Nexaflow.IO.Location.<Kind>` backend,
mounted on the runtime's file system as `::{id}`): a WSL distro, a phone or camera (`Nexaflow.IO.Location.Wpd`, found as
Windows lists portable devices — `PortableDevices` in IO.Native's `Windows/` names the location a devnode's device is), a server. A
backend says how to reach it; the feature owning its provider says what it means.

## Tests

`RuntimeFileSystemsTests` (routing, row sets, transfer terms); each provider's own (`WindowsFileSystemProviderTests`,
`PortableDeviceFileSystemProviderTests`); the pane's model (`FilePaneListingTests`, `FilePaneNavigationTests`,
`FilePaneItemTests`, in `Tests.Features.WindowsOS`); and the pane drawn (`PickerWindowTests` and the pages' view tests in
`Tests.Shell`).
