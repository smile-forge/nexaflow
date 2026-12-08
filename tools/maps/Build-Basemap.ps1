<#
.SYNOPSIS
    Writes the image viewer's offline basemap from Natural Earth's country outlines.

.DESCRIPTION
    The map view draws the land and the borders between countries from a compact file shipped with the Images feature,
    so no map server is ever asked where a reader's photos were taken. This turns Natural Earth's public-domain
    "Admin 0 - Countries" at 1:50m (ne_50m_admin_0_countries.geojson, from the natural-earth-vector repository's geojson
    folder) into that file:

        "NXWM", version (uint16), reserved (uint16), polygon count (int32)
        per polygon:  ring count (int32)
        per ring:     point count (int32), then each point's longitude and latitude in thousandths of a degree,
                      the first as two int32s and each next one as zigzag varint differences from the one before

    A ring's first and last points are the same in GeoJSON; the last is left out, as the map closes every ring.

.PARAMETER GeoJson
    The downloaded ne_50m_admin_0_countries.geojson.

.PARAMETER Out
    Where the basemap goes; the Images feature's Map\world.basemap by default.
#>
param(
    [Parameter(Mandatory)] [string] $GeoJson,
    [string] $Out = (Join-Path $PSScriptRoot '..\..\src\Nexaflow.Features\Nexaflow.Features.Images\Map\world.basemap')
)

$ErrorActionPreference = 'Stop'
$features = ([IO.File]::ReadAllText((Resolve-Path $GeoJson)) | ConvertFrom-Json).features

# Every polygon of every country: a Polygon is one, a MultiPolygon several; each is its outer ring and its holes.
$polygons = [Collections.Generic.List[object]]::new()
foreach ($feature in $features) {
    $geometry = $feature.geometry
    if ($null -eq $geometry) { continue }
    switch ($geometry.type) {
        'Polygon'      { $polygons.Add($geometry.coordinates) }
        'MultiPolygon' { foreach ($polygon in $geometry.coordinates) { $polygons.Add($polygon) } }
    }
}

$stream = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($stream)

function Write-Varint([long] $value) {
    $zigzag = [ulong](($value -shl 1) -bxor ($value -shr 63))
    while ($zigzag -ge 0x80) {
        $writer.Write([byte](($zigzag -band 0x7F) -bor 0x80))
        $zigzag = $zigzag -shr 7
    }
    $writer.Write([byte]$zigzag)
}

$writer.Write([byte[]][char[]]'NXWM')
$writer.Write([uint16]1)
$writer.Write([uint16]0)
$writer.Write([int]$polygons.Count)
$points = 0
foreach ($polygon in $polygons) {
    $writer.Write([int]$polygon.Count)
    foreach ($ring in $polygon) {
        $count = $ring.Count - 1   # GeoJSON closes a ring by repeating its first point
        $writer.Write([int]$count)
        $lastLon = 0; $lastLat = 0
        for ($i = 0; $i -lt $count; $i++) {
            $lon = [long][Math]::Round([double]$ring[$i][0] * 1000)
            $lat = [long][Math]::Round([double]$ring[$i][1] * 1000)
            if ($i -eq 0) { $writer.Write([int]$lon); $writer.Write([int]$lat) }
            else { Write-Varint ($lon - $lastLon); Write-Varint ($lat - $lastLat) }
            $lastLon = $lon; $lastLat = $lat
        }
        $points += $count
    }
}
$writer.Flush()

New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
[IO.File]::WriteAllBytes($Out, $stream.ToArray())
"Wrote $($polygons.Count) polygons, $points points, $($stream.Length) bytes to $Out"
