<#
.SYNOPSIS
  Times laying documents out and writing in them - markdown, code, rich text (RTF), OpenDocument text (ODT) and Word - and, given
  -Against, times the same at another commit and prints what changed. Run it by hand.

.DESCRIPTION
  Builds the Visuals test suite and runs MarkdownLayoutBench, printing the JSON files each part wrote.

  Layout: per document of the markdown corpus, docs/MarkdownSupport.md, the rich text and OpenDocument samples and one long generated
  document of each, what opening it and typing one character into it cost, and each step on its own - reading it, every stage the document is
  read by, the builder and painting - with totals for every nested language, every stage and every kind of block; and what reading a long
  document costs once it is open, on a surface in a window.

  Writing: what writing costs as a reader pays for it (markdown-writing-bench-*.json). Keys go in as the window's do, to a surface in a window,
  each timed until the window is idle - a keystroke at the top, middle and end of generated prose, code, rich text, OpenDocument text and Word at
  30 KB, 50 KB, 1 MB and 50 MB, and in and after a 1 MB and a 5 MB code fence; taking back one step and fifty; pasting a megabyte; carrying a
  word down the screen; and what fifty steps of history hold. A size too slow to open, a step too slow to repeat and a history too large to
  hold are recorded as skipped with why, and a .log beside the run names each step as it starts. A single call that does not come back for
  two minutes stops the run, written as far as it got with the step it stopped in.

  Word: real Word documents beside the generated one - a letter, Enter and Backspace at the top, middle and end of each of -WordDocuments, opened as the Writing page opens them, with the
  formatting bar beside the surface (docx-writing-bench-*.json).

  With -Against, the commit named is checked out once into a worktree of its own and built in the same configuration, and every part asked
  for is run there and here in turn, so both are timed on the machine as it stands. Each side runs its own bench, since a bench compiles
  against the code it measures: where the bench's own files differ between the two, that is said first, because then the two runs measure
  what two different benches measure.

  A timing is only worth comparing with another taken on the same machine in the same configuration. Release is the default because Debug
  checks every pipeline stage's output against its input, which is not what a user pays for.

.PARAMETER Label
  What this run is - "baseline", "typefaces on the style". Recorded in the run beside the commit.

.PARAMETER Out
  The folder runs are written to. Every run is a new file, so earlier runs stay to compare with.

.PARAMETER Configuration
  Release (default) or Debug.

.PARAMETER Part
  All (default) - Layout and Writing, and Word where -WordDocuments names any; Layout; Writing; or Word.

.PARAMETER Only
  Writing only: part of a document's name - "fence", "code-1024", "rtf-" - to measure only the documents whose names hold it.

.PARAMETER WordDocuments
  The Word documents the Word part writes in - documents of the reader's own, read where they are and kept nowhere else.

.PARAMETER Against
  A commit, branch or tag to time the same parts at, and to compare this checkout with.
#>
param(
    [string]$Label = "",
    [string]$Out = (Join-Path $env:LOCALAPPDATA 'Nexaflow\markdown-bench'),
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [ValidateSet('All', 'Layout', 'Writing', 'Word')][string]$Part = 'All',
    [string]$Only = "",
    [string[]]$WordDocuments = @(),
    [string]$Against = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$suite = 'src/Nexaflow.Tests/Nexaflow.Tests.Visuals'
$benchFiles = "$suite/Markdown/MarkdownLayoutBench*.cs"

# What each part runs, the files it writes, and how a run of it is summed up in a line.
$parts = [ordered]@{
    Layout  = @{ Test = 'WhereLayingADocumentSpendsItsTime'; Pattern = 'markdown-bench-*.json' }
    Writing = @{ Test = 'WhatWritingInADocumentCosts'; Pattern = 'markdown-writing-bench-*.json' }
    Word    = @{ Test = 'WhatWritingInAWordDocumentCosts'; Pattern = 'docx-writing-bench-*.json' }
}

$asked = switch ($Part) {
    'All'   { @('Layout', 'Writing') + @(if ($WordDocuments.Count -gt 0) { 'Word' }) }
    default { @($Part) }
}
if ($asked -contains 'Word' -and $WordDocuments.Count -eq 0) { throw "-Part Word needs -WordDocuments" }

function Built($checkout) {
    # Shown rather than returned: what the build prints is not the path this hands back.
    dotnet build (Join-Path $checkout "$suite/Nexaflow.Tests.Visuals.csproj") -c $Configuration -v q -nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "the $Configuration build in $checkout failed" }
    Join-Path $checkout "$suite/bin/x64/$Configuration/net10.0-windows/Nexaflow.Tests.Visuals.exe"
}

function Commit($checkout) {
    $commit = (git -C $checkout rev-parse --short HEAD).Trim()
    if (git -C $checkout status --porcelain --untracked-files=no) { $commit += '+changes' }
    $commit
}

# One part run once by one side's suite, into $Out: the file it wrote.
function Ran($exe, $name, $label, $commit) {
    $env:NEXAFLOW_MARKDOWN_BENCH = $Out
    $env:NEXAFLOW_BENCH_LABEL = $label
    $env:NEXAFLOW_BENCH_COMMIT = $commit
    $env:NEXAFLOW_WRITING_BENCH_ONLY = $Only
    $env:NEXAFLOW_DOCX_TYPING_BENCH = $WordDocuments -join ';'

    $started = Get-Date
    & $exe --filter "FullyQualifiedName~MarkdownLayoutBench.$($parts[$name].Test)" | Out-Null
    $ended = $LASTEXITCODE

    $written = Get-ChildItem $Out -Filter $parts[$name].Pattern | Where-Object LastWriteTime -ge $started | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $written) { throw "the $name run of $commit wrote nothing to $Out (the suite ended with $ended)" }
    if ($ended -ne 0) { Write-Warning "the $name run of $commit ended with $ended - what it measured is in $($written.Name), and why it ended beside it in the .log" }
    $written
}

function Said($name, $written) {
    $run = Get-Content $written.FullName -Raw | ConvertFrom-Json
    "{0}  ({1} {2})" -f $written.FullName, $run.configuration, $run.commit

    switch ($name) {
        'Layout' {
            "markdown: open {0:N0} ms  opened as a page {1:N0} ms  edit {2:N0} ms  paint {3:N0} ms  ({4} documents)" -f `
                $run.totals.open, $run.totals.opened, $run.totals.edit, $run.totals.paint, $run.documents.Count
            foreach ($read in $run.reading) {
                "reading {0} ({1:N0} KB): page down p90 {2:N0} ms  jump {3:N0} ms  wheel p90 {4:N1} ms  hover {5:N1} ms  drag {6:N1} ms  select all {7:N0} ms" -f `
                    $read.name, $read.kb, $read.pageDown.p90, $read.jump.median, $read.wheel.'90%'.p90, $read.hover.median, $read.drag.median, $read.selectAll
            }
            foreach ($kind in @(@('rich text', $run.rtfTotals), @('opendocument', $run.odtTotals))) {
                if ($kind[1]) {
                    "{0}: open {1:N0} ms  opened as a page {2:N0} ms  edit {3:N0} ms  paint {4:N0} ms  a screen {5:N0} ms  held open {6:N0} KB" -f `
                        $kind[0], $kind[1].open, $kind[1].opened, $kind[1].edit, $kind[1].paint, $kind[1].paintShown, $kind[1].retainedOpenedKb
                }
            }
        }
        'Writing' {
            foreach ($doc in $run.documents) {
                $keys = ($doc.keystroke.PSObject.Properties | ForEach-Object {
                    if ($_.Value -is [string]) { "{0} skipped" -f $_.Name } else { "{0} {1:N1} ms {2:N0} KB" -f $_.Name, $_.Value.median, $_.Value.kb }
                }) -join '  '
                $drag = if ($doc.drag -is [string]) { $doc.drag } else { "{0:N1} ms" -f $doc.drag.median }
                "writing {0} ({1:N0} KB): open {2:N0} ms  {3}  undo {4:N1} ms  paste {5:N0} ms  carry {6}" -f `
                    $doc.name, $doc.kb, $doc.opened, $keys, $doc.undoLatest.median, $doc.paste.median, $drag
            }
            foreach ($skip in $run.skipped) { "skipped {0}: {1}" -f $skip.name, $skip.why }
            if ($run.stopped) { "stopped: {0} did not come back in {1:N0} s, so the run ends there" -f $run.stopped.step, $run.stopped.seconds }
        }
        'Word' {
            foreach ($doc in $run.documents) {
                $places = ($doc.keystroke.PSObject.Properties | ForEach-Object {
                    "{0}: letter {1:N1} ms {2:N0} KB, enter {3:N1} ms, backspace {4:N1} ms" -f $_.Name, $_.Value.letter.median, $_.Value.letter.kb, $_.Value.enter.median, $_.Value.backspace.median
                }) -join '  '
                "word {0} ({1:N0} KB): open {2:N0} ms  {3}" -f $doc.name, $doc.kb, $doc.opened, $places
            }
        }
    }
}

# Every step two runs of a part both measured, side by side: the median, what it allocated, and the one over the other.
function Compared($name, $before, $after) {
    $was = Get-Content $before.FullName -Raw | ConvertFrom-Json
    $now = Get-Content $after.FullName -Raw | ConvertFrom-Json

    $rows = switch ($name) {
        'Layout' {
            foreach ($set in 'totals', 'rtfTotals', 'odtTotals') {
                if (-not $was.$set -or -not $now.$set) { continue }
                foreach ($step in 'open', 'opened', 'edit', 'paint', 'repaint', 'editPaint') {
                    [pscustomobject]@{ What = "$set $step"; Before = $was.$set.$step; After = $now.$set.$step; KbBefore = $was.$set."${step}Kb"; KbAfter = $now.$set."${step}Kb" }
                }
            }
        }
        'Writing' {
            foreach ($doc in $now.documents) {
                $then = $was.documents | Where-Object name -eq $doc.name
                if (-not $then) { continue }
                $steps = @($doc.keystroke.PSObject.Properties | ForEach-Object { , @("key $($_.Name)", $_.Value, $then.keystroke.($_.Name)) }) +
                         @('undoLatest', 'paste', 'drag' | ForEach-Object { , @($_, $doc.$_, $then.$_) })
                foreach ($step in $steps) {
                    if ($step[1] -is [string] -or $step[2] -is [string] -or -not $step[1] -or -not $step[2]) { continue }
                    [pscustomobject]@{ What = "$($doc.name) $($step[0])"; Before = $step[2].median; After = $step[1].median; KbBefore = $step[2].kb; KbAfter = $step[1].kb }
                }
            }
        }
        'Word' {
            foreach ($doc in $now.documents) {
                $then = $was.documents | Where-Object name -eq $doc.name
                if (-not $then) { continue }
                foreach ($place in $doc.keystroke.PSObject.Properties.Name) {
                    foreach ($key in 'letter', 'enter', 'backspace') {
                        [pscustomobject]@{ What = "$($doc.name) $place $key"; Before = $then.keystroke.$place.$key.median; After = $doc.keystroke.$place.$key.median
                                           KbBefore = $then.keystroke.$place.$key.kb; KbAfter = $doc.keystroke.$place.$key.kb }
                    }
                }
            }
        }
    }

    $rows | ForEach-Object {
        [pscustomobject]@{
            Step        = $_.What
            'ms before' = [math]::Round([double]$_.Before, 2)
            'ms after'  = [math]::Round([double]$_.After, 2)
            'x'         = if ($_.Before) { [math]::Round([double]$_.After / [double]$_.Before, 2) } else { $null }
            'KB before' = if ($null -ne $_.KbBefore) { [math]::Round([double]$_.KbBefore) } else { $null }
            'KB after'  = if ($null -ne $_.KbAfter) { [math]::Round([double]$_.KbAfter) } else { $null }
        }
    } | Format-Table -AutoSize | Out-String -Width 200
}

New-Item -ItemType Directory -Force $Out | Out-Null
$here = Built $root
$hereCommit = Commit $root

if (-not $Against) {
    foreach ($name in $asked) { Said $name (Ran $here $name $Label $hereCommit) }
    return
}

# The commit compared with, checked out once and kept: a second run against it builds only what changed since.
$sha = (git -C $root rev-parse --verify "$Against^{commit}").Trim()
$base = Join-Path $env:LOCALAPPDATA "Nexaflow\bench-against\$($sha.Substring(0, 10))"
if (-not (Test-Path $base)) {
    git -C $root worktree add --detach $base $sha | Out-Null
    git -C $base submodule update --init --recursive | Out-Null
}

if (git -C $root diff --name-only $sha -- $benchFiles) {
    "the bench itself differs between $Against and this checkout, in:"
    git -C $root diff --name-only $sha -- $benchFiles | ForEach-Object { "  $_" }
    "each side runs its own, so the two runs measure what two different benches measure"
}

$there = Built $base
$thereCommit = Commit $base

foreach ($name in $asked) {
    $before = Ran $there $name "against $Against" $thereCommit
    $after = Ran $here $name $Label $hereCommit

    "── $name"
    Said $name $before
    Said $name $after
    Compared $name $before $after
}
