<#
.SYNOPSIS
    Regenerates the GitHub Pages site from the help pages the app ships.

.DESCRIPTION
    Run this once the release is tagged — Take Snapshot in the Product tab commits the snapshot and tags it —
    then commit site/ on top of the tag. The site reads the newest product snapshot, and leaves off the
    "ahead of the release" notice only when HEAD stands on the newest tag, so neither is right until the
    snapshot exists. site/ is not in the download, so it does not need to be in the tagged commit. The Pages
    workflow only uploads what is committed, so nothing is built on the runner. The version on the site is
    read from src/Nexaflow.Shell/Nexaflow.Shell.csproj, so bump that before taking the snapshot.

.EXAMPLE
    tools/site/Build-Site.ps1
    Rewrites site/ in place. Review `git status` before committing.
#>
[CmdletBinding()]
param(
    # Where to write the site. Defaults to site/ at the repo root, which is what the Pages workflow uploads.
    [string] $Output
)

$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot 'Nexaflow.SiteGenerator/Nexaflow.SiteGenerator.csproj'

Write-Host 'Building the site generator...' -ForegroundColor Cyan
dotnet build $project -c Release --nologo | Out-Host
if ($LASTEXITCODE -ne 0) { throw "the site generator did not build (exit $LASTEXITCODE)" }

# The help pages come from the working tree, so between releases the site describes a version nobody can download
# yet. The app's version only changes when the release is cut, so it cannot tell you that — whether HEAD is the
# tagged commit can. Ahead of the tag, every page says so; standing on it, the notice disappears by itself.
$released = (git tag --list 'v*' --sort=-v:refname | Select-Object -First 1)
$onRelease = $released -and (git tag --points-at HEAD) -contains $released

if ($released -and -not $onRelease) {
    Write-Host "this tree is ahead of $released - the site will say so on every page" -ForegroundColor Yellow
}

Write-Host 'Generating the site...' -ForegroundColor Cyan
$arguments = @('run', '--project', $project, '-c', 'Release', '--no-build', '--')
if ($Output) { $arguments += @('--output', $Output) }
if ($released -and -not $onRelease) { $arguments += @('--ahead-of', $released) }

dotnet @arguments | Out-Host
if ($LASTEXITCODE -ne 0) { throw "the site generator failed (exit $LASTEXITCODE)" }

Write-Host 'Done. Review `git status`, then commit site/ on top of the release tag.' -ForegroundColor Green
