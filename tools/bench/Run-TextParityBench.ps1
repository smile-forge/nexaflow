<#
.SYNOPSIS
  Times both text libraries - WPF's Nexaflow.Visuals.Text and its Avalonia twin, Nexaflow.Visuals.Avalonia.Text - laying out and painting
  every sample the editor shows. Run it by hand.

.DESCRIPTION
  Builds the comparison app (Nexaflow.Tests.TextParity) and runs its bench: every sample - markdown in all its languages,
  docs/MarkdownSupport.md, rich text, code, plain text, JSON and the first pages of each PDF - laid and painted by each side a number of
  times after one run to warm it, the median of each kept. Prints the JSON file the run wrote and its totals, overall and for each set.

  A timing is only worth comparing with another taken on the same machine in the same configuration. Release is the default because
  Debug checks every pipeline stage's output against its input, which is not what a user pays for.

.PARAMETER Label
  What this run is - "baseline", "fallback faces resolved once". Recorded in the run beside the commit.

.PARAMETER Out
  The folder runs are written to. Every run is a new file, so earlier runs stay to compare with.

.PARAMETER Configuration
  Release (default) or Debug.

.PARAMETER Repeats
  How many timings of each sample on each side the median is taken over. Five by default.

.PARAMETER Only
  Part of a sample's name - "latex", "mermaid,rtf" - to time only the samples whose names hold it.
#>
param(
    [string]$Label = "",
    [string]$Out = (Join-Path $env:LOCALAPPDATA 'Nexaflow\text-parity-bench'),
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [int]$Repeats = 5,
    [string]$Only = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$project = Join-Path $root 'src/Nexaflow.Tests/Nexaflow.Tests.TextParity/Nexaflow.Tests.TextParity.csproj'

dotnet build $project -c $Configuration -v q -nologo
if ($LASTEXITCODE -ne 0) { throw "the $Configuration build failed" }

$commit = (git -C $root rev-parse --short HEAD).Trim()
if (git -C $root status --porcelain) { $commit += '+changes' }

$exe = Join-Path $root "src/Nexaflow.Tests/Nexaflow.Tests.TextParity/bin/x64/$Configuration/net10.0-windows/Nexaflow.Tests.TextParity.exe"
$arguments = @('bench', '--out', $Out, '--label', $Label, '--commit', $commit, '--repeats', $Repeats)
if ($Only) { $arguments += @('--only', $Only) }

& $exe @arguments | Tee-Object -Variable printed | Out-Host
if ($LASTEXITCODE -ne 0) { throw "the bench stopped (exit $LASTEXITCODE)" }

$written = $printed[-1]
$run = Get-Content $written -Raw | ConvertFrom-Json

"{0}  ({1} samples, {2} {3})" -f $written, $run.totals.samples, $run.configuration, $run.commit
"all: WPF lay {0:N0} ms paint {1:N0} ms  |  Avalonia lay {2:N0} ms paint {3:N0} ms" -f `
    $run.totals.wpfLay, $run.totals.wpfPaint, $run.totals.avaloniaLay, $run.totals.avaloniaPaint
foreach ($set in $run.sets) {
    "{0}: WPF lay {1:N0} ms paint {2:N0} ms  |  Avalonia lay {3:N0} ms paint {4:N0} ms  ({5} samples)" -f `
        $set.set, $set.totals.wpfLay, $set.totals.wpfPaint, $set.totals.avaloniaLay, $set.totals.avaloniaPaint, $set.totals.samples
}
